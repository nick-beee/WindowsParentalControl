using System.Net.Http.Headers;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using ParentalControl.Core.Data;
using ParentalControl.Domain.PolicySync;

namespace ParentalControl.Core.ServerSync;

/// <summary>An answer of the Policy Server: the status, the body and the <c>Date</c> header.</summary>
public sealed record ServerResponse(int Status, byte[] Body, DateTimeOffset? Date);

/// <summary>
/// The HTTPS client of the device routes (central-policy-server, design D4, D5). It signs each request with the Device
/// Key and the request time of <see cref="DeviceRequestClock"/>, and it records the <c>Date</c> of each answer below
/// 500 in the clock before the caller reads the body. The TLS check accepts a certificate that the OS trusts
/// for the host name, or a certificate whose SubjectPublicKeyInfo has the SHA-256 of <c>server_link.tls_pin</c>; each
/// other certificate is a connection error (fail closed, design D9). Only outbound connections, no listener.
/// <para>
/// The sync worker owns one client per connection. The usage upload (task 9.1), the Parent Alerts, the Grace Requests
/// and the acks of the Request Decisions (server-telegram) use the same client through the sync worker of the service. The Admin app
/// uses it for the signed cancel of a Pairing and for the unpair (design D7, D12).
/// </para>
/// </summary>
public sealed class ServerDeviceClient : IDisposable
{
    /// <summary>The wait for one answer of a poll: longer than the hold of the server (50 s).</summary>
    public static readonly TimeSpan PollTimeout = DeviceRoutes.PollHold + TimeSpan.FromSeconds(20);

    /// <summary>The wait for an answer to each other request.</summary>
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);

    private readonly HttpClient _http;
    private readonly IDeviceKey _key;
    private readonly string _baseUrl;

    /// <param name="handler">The HTTP handler; null makes the real one with the TLS check. The tests give a fake server.</param>
    public ServerDeviceClient(ServerLink link, IDeviceKey key, DeviceRequestClock clock, HttpMessageHandler? handler = null)
    {
        ArgumentNullException.ThrowIfNull(link);
        Link = link;
        _key = key ?? throw new ArgumentNullException(nameof(key));
        Clock = clock ?? throw new ArgumentNullException(nameof(clock));
        if (!Uri.TryCreate(link.ServerUrl, UriKind.Absolute, out var baseUri) || baseUri.Scheme != Uri.UriSchemeHttps)
            throw new ArgumentException("The server address must be an absolute https:// address.", nameof(link));
        _baseUrl = link.ServerUrl.TrimEnd('/');
        _http = new HttpClient(handler ?? CreateHandler(link.TlsPin), disposeHandler: true) { Timeout = Timeout.InfiniteTimeSpan };
    }

    public ServerLink Link { get; }

    public DeviceRequestClock Clock { get; }

    /// <summary>The handler of the service: a fixed connection pool, no proxy from a user, the TLS check of design D4.</summary>
    public static SocketsHttpHandler CreateHandler(byte[]? tlsPin) => new()
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(10),
        ConnectTimeout = TimeSpan.FromSeconds(20),
        SslOptions = new SslClientAuthenticationOptions
        {
            RemoteCertificateValidationCallback = (_, certificate, _, errors) =>
                IsTrustedCertificate(certificate as X509Certificate2, errors, tlsPin),
        },
    };

    /// <summary>
    /// The TLS check (design D4): true if the OS trusts the certificate for the host name (no error), or if the SHA-256 of
    /// its SubjectPublicKeyInfo equals <paramref name="tlsPin"/>. False in each other case.
    /// </summary>
    public static bool IsTrustedCertificate(X509Certificate2? certificate, SslPolicyErrors errors, byte[]? tlsPin)
    {
        if (errors == SslPolicyErrors.None)
            return true;
        if (certificate is null || tlsPin is not { Length: 32 })
            return false;
        return CryptographicOperations.FixedTimeEquals(SpkiPin(certificate), tlsPin);
    }

    /// <summary>The pin of a certificate: SHA-256 of its DER SubjectPublicKeyInfo.</summary>
    public static byte[] SpkiPin(X509Certificate2 certificate) =>
        SHA256.HashData(certificate.PublicKey.ExportSubjectPublicKeyInfo());

    /// <summary><c>GET /api/device/poll?after=</c> with the long poll of the server.</summary>
    public Task<ServerResponse> PollAsync(long appliedRevision, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Get, DeviceRoutes.PollAfter(appliedRevision, PolicyFeatures.PollQueryValue), null, PollTimeout, cancellationToken);

    /// <summary><c>POST /api/device/commands/{id}/result</c> (design D18).</summary>
    public Task<ServerResponse> SendCommandResultAsync(string commandId, ServerCommandResult result, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, DeviceRoutes.CommandResult(commandId), PolicyJson.Serialize(result), RequestTimeout, cancellationToken);

    /// <summary><c>POST /api/device/alerts</c>: Parent Alerts (server-telegram, design D6).</summary>
    public Task<ServerResponse> SendAlertsAsync(ParentAlertBatch batch, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, TelegramRoutes.Alerts, PolicyJson.Serialize(batch), RequestTimeout, cancellationToken);

    /// <summary><c>POST /api/device/grace-requests</c>: a Grace Request of the child (server-telegram, design D7).</summary>
    public Task<ServerResponse> SendGraceRequestAsync(DeviceGraceRequest request, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, TelegramRoutes.GraceRequests, PolicyJson.Serialize(request), RequestTimeout, cancellationToken);

    /// <summary><c>POST /api/device/decisions/{id}/ack</c>: the PC applied a Request Decision (server-telegram, design D8).</summary>
    public Task<ServerResponse> AckDecisionAsync(string decisionId, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, TelegramRoutes.DecisionAck(decisionId), [], RequestTimeout, cancellationToken);

    /// <summary><c>POST /api/device/telegram-offer</c>: the local bot token for the server (server-telegram, design D11).</summary>
    public Task<ServerResponse> OfferBotAsync(TelegramBotOffer offer, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, TelegramRoutes.TelegramOffer, PolicyJson.Serialize(offer), RequestTimeout, cancellationToken);

    /// <summary><c>POST /api/device/usage</c>: the day summaries (design D14; task 9.1).</summary>
    public Task<ServerResponse> UploadUsageAsync(UsageUpload upload, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, DeviceRoutes.Usage, PolicyJson.Serialize(upload), RequestTimeout, cancellationToken);

    /// <summary>
    /// Sends one signed request. The signature covers the path and query exactly as sent (the request target of the
    /// URI), so a base path of the server address is part of it. Throws <see cref="HttpRequestException"/> for a
    /// network or TLS error and <see cref="TimeoutException"/> after <paramref name="timeout"/>.
    /// </summary>
    public async Task<ServerResponse> SendAsync(HttpMethod method, string pathAndQuery, byte[]? body, TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var uri = new Uri(_baseUrl + pathAndQuery, UriKind.Absolute);
        using var request = new HttpRequestMessage(method, uri);
        var content = body ?? [];
        // NCryptSignHash through ECDsaCng for the CNG Device Key.
        var authorization = DeviceRequestSignature.CreateAuthorization(_key, Link.DeviceId, method.Method, uri.PathAndQuery,
            Clock.RequestTime, content);
        request.Headers.TryAddWithoutValidation(DeviceRoutes.AuthorizationHeader, authorization);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (body is not null)
        {
            request.Content = new ByteArrayContent(body);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);
        try
        {
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseContentRead, timeoutCts.Token);
            var status = (int)response.StatusCode;
            var date = response.Headers.Date;
            // design D5, D18: the Date of the server, before the caller checks a Server Command of the body. Each answer
            // here passed the TLS check (the OS trust or the pin), so its Date comes from the server. Also a refusal (401
            // for a request time out of range) gives the Date: a PC that starts with a wrong system clock then signs the
            // next request with the server time and recovers. A 5xx can come from a proxy, so its Date is not used.
            if (date is { } serverDate && status < 500)
                Clock.RecordServerDate(serverDate);
            // server-telegram, design D7, D14: the features of the server on each answer (also 204), and the last contact.
            if (status < 500)
                ServerContact.RecordFeatures(response.Headers.TryGetValues(TelegramRoutes.FeaturesHeader, out var features)
                    ? string.Join(",", features) : null);
            if (status is >= 200 and < 300)
                ServerContact.RecordContact();
            var bytes = await response.Content.ReadAsByteArrayAsync(timeoutCts.Token);
            return new ServerResponse(status, bytes, date);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"The server did not answer within {timeout.TotalSeconds:0} seconds.");
        }
    }

    public void Dispose() => _http.Dispose();
}

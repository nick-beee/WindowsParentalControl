using System.Net.Http.Headers;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using ParentalControl.Core.Data;
using ParentalControl.Core.Platform;
using ParentalControl.Domain.PolicySync;

namespace ParentalControl.Core.ServerSync;

/// <summary>The certificate of a Policy Server, read before the Pairing Code goes to the server (design D7, step 2).</summary>
/// <param name="TrustedByOs">True if Windows trusts the certificate for the host name. Then the Pairing saves no pin.</param>
/// <param name="SpkiPin">The SHA-256 of the SubjectPublicKeyInfo: the value of <c>server_link.tls_pin</c> after a confirmation.</param>
/// <param name="Fingerprint">The fingerprint of the SubjectPublicKeyInfo in the format of <see cref="KeyFingerprint"/>.</param>
public sealed record ServerCertificateInfo(bool TrustedByOs, byte[] SpkiPin, string Fingerprint, string Subject, DateTime NotAfterUtc);

/// <summary>A step of the Pairing or of the unpair failed. The message is an English text for the parent in the Admin app.</summary>
public sealed class PairingException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// A Pairing after the answer of the server and before the parent confirms the fingerprint of the Server Signing Key
/// (design D7, step 4). It holds the new Device Key open. <see cref="ServerPairing.ConfirmAsync"/> or
/// <see cref="ServerPairing.CancelAsync"/> ends it.
/// </summary>
public sealed class PendingPairing : IDisposable
{
    internal PendingPairing(string serverUrl, byte[]? tlsPin, PairResponse response, DeviceKeyHandle key, DeviceRequestClock clock,
        PolicyContent sentPolicy)
    {
        ServerUrl = serverUrl;
        SentPolicy = sentPolicy;
        TlsPin = tlsPin;
        Response = response;
        Key = key;
        Clock = clock;
        ServerKeyFingerprint = KeyFingerprint.Of(response.ServerSigningKey);
    }

    public string ServerUrl { get; }

    public byte[]? TlsPin { get; }

    public PairResponse Response { get; }

    public string DeviceId => Response.DeviceId;

    /// <summary>The policy that the PC sent in <c>POST /api/pair</c>. The first revision must have the same policy.</summary>
    public PolicyContent SentPolicy { get; }

    /// <summary>The fingerprint of the Server Signing Key that the parent compares with the server web admin.</summary>
    public string ServerKeyFingerprint { get; }

    internal DeviceKeyHandle Key { get; }

    internal DeviceRequestClock Clock { get; }

    internal bool Ended { get; set; }

    /// <summary>A <see cref="ServerLink"/> in memory for the signed cancel. It is never saved.</summary>
    internal ServerLink TemporaryLink => new(ServerUrl, DeviceId, Response.ServerSigningKey, TlsPin);

    public void Dispose() => Key.Dispose();
}

/// <summary>The result of <see cref="ServerPairing.OfferBotAsync"/> (server-telegram, design D11).</summary>
public enum BotOfferOutcome
{
    /// <summary>The server took the offer; the PC deleted its local token. The parent confirms it in the server web admin.</summary>
    Moved,

    /// <summary>The PC has no local token.</summary>
    NoLocalToken,

    /// <summary>The PC is in Local Mode.</summary>
    NotPaired,

    /// <summary>The server has a bot or an open offer: the local token stays, unused.</summary>
    ServerHasBot,

    /// <summary>Telegram refused the token.</summary>
    TokenRefused,

    /// <summary>The server has no Telegram support (an older server).</summary>
    NoTelegramOnServer,

    /// <summary>No answer of the server, or another error; the local token stays.</summary>
    Failed,
}

/// <summary>The result of <see cref="ServerPairing.UnpairAsync"/>.</summary>
/// <param name="WasPaired">False if the PC was in Local Mode already.</param>
/// <param name="ServerConfirmed">True if the server confirmed the signed <c>DELETE /api/device</c>.</param>
/// <param name="ServerError">The reason if the server did not confirm, or null.</param>
/// <param name="KeyError">The reason if the delete of the Device Key failed, or null.</param>
public sealed record UnpairResult(bool WasPaired, bool ServerConfirmed, string? ServerError, string? KeyError);

/// <summary>
/// The Pairing and the unpair of the PC (central-policy-server, design D5, D7, D12). Only the elevated Admin app uses
/// it: the Pairing needs a parent at the screen to confirm the fingerprints, and the Device Key is a machine key that
/// only an administrator can make. No route of the service and no message of the Agent Channel starts it.
/// <list type="number">
/// <item><see cref="ProbeCertificateAsync"/>: the TLS handshake only, no request. The Admin app shows the fingerprint of a
/// certificate that Windows does not trust, and the parent confirms it (trust on first use).</item>
/// <item><see cref="StartAsync"/>: makes the Device Key and sends <c>POST /api/pair</c> with the policy of this PC.</item>
/// <item><see cref="ConfirmAsync"/> after the parent confirmed the fingerprint of the Server Signing Key: checks the
/// first revision, saves <c>server_link</c> and applies the revision. <see cref="CancelAsync"/> at "Cancel": sends the
/// signed cancel and deletes the key, and saves nothing.</item>
/// </list>
/// The handler, the probe, the key name, the date and the time zone are settable only for the tests.
/// </summary>
public sealed class ServerPairing
{
    /// <summary>The wait for one answer of the server.</summary>
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);

    /// <summary>The wait for the best-effort cancel and unpair requests.</summary>
    public static readonly TimeSpan CleanupTimeout = TimeSpan.FromSeconds(15);

    /// <summary>The name of the Device Key. The tests on the VM use another name.</summary>
    public string KeyName { get; init; } = DeviceKeyStore.KeyName;

    /// <summary>The HTTP handler for a pin (null: only a certificate that Windows trusts). Default: the TLS check of the service.</summary>
    public Func<byte[]?, HttpMessageHandler> CreateHandler { get; init; } = pin => ServerDeviceClient.CreateHandler(pin);

    /// <summary>"Today" in the Control Time Zone: the first day of the schedule exceptions in the sent policy.</summary>
    public Func<DateOnly> Today { get; init; } = () => ControlTime.Current.Today;

    /// <summary>The Windows ID of the Control Time Zone, or null if the PC has none.</summary>
    public Func<string?> ControlTimeZone { get; init; } = ReadControlTimeZone;

    /// <summary>Opens the Device Key for a signed request of the Admin app (the bot move). The tests give a software key.</summary>
    public Func<DeviceKeyHandle>? OpenKey { get; init; }

    /// <summary>The machine name that the server shows.</summary>
    public Func<string> MachineName { get; init; } = () => Environment.MachineName;

    /// <summary>
    /// Reads a typed server address: <c>https://</c> is added if the text has no scheme. Only <c>https://</c> is allowed
    /// (design D4). A base path stays; a query or a fragment is refused.
    /// </summary>
    public static bool TryNormalizeServerUrl(string? input, out string url, out string? error)
    {
        url = string.Empty;
        error = null;
        var text = (input ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            error = "Enter the address of the server.";
            return false;
        }
        if (!text.Contains("://", StringComparison.Ordinal))
            text = "https://" + text;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host))
        {
            error = "The address of the server is not valid.";
            return false;
        }
        if (uri.Scheme != Uri.UriSchemeHttps)
        {
            error = "The address must start with https://. The server accepts HTTPS only.";
            return false;
        }
        if (!string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment) || !string.IsNullOrEmpty(uri.UserInfo))
        {
            error = "The address must not have a part after ? or # or a user name.";
            return false;
        }
        url = uri.GetLeftPart(UriPartial.Path).TrimEnd('/');
        return true;
    }

    /// <summary>
    /// Reads the server certificate with a TLS handshake only. It sends no request and no Pairing Code, so a certificate
    /// that the parent does not confirm never sees a secret. The validation callback records the certificate and gives
    /// true only if Windows trusts it, so an untrusted handshake stops at once.
    /// </summary>
    public static async Task<ServerCertificateInfo> ProbeCertificateAsync(string serverUrl, CancellationToken cancellationToken)
    {
        var uri = new Uri(serverUrl, UriKind.Absolute);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(RequestTimeout);
        X509Certificate2? certificate = null;
        var errors = SslPolicyErrors.None;
        try
        {
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(uri.Host, uri.Port, timeout.Token);
            await using var ssl = new SslStream(tcp.GetStream(), leaveInnerStreamOpen: false, (_, remote, _, policyErrors) =>
            {
                if (remote is not null)
                    certificate = X509CertificateLoader.LoadCertificate(remote.GetRawCertData());
                errors = policyErrors;
                return policyErrors == SslPolicyErrors.None;
            });
            try
            {
                await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = uri.IdnHost }, timeout.Token);
            }
            catch (AuthenticationException) when (certificate is not null)
            {
                // The callback refused a certificate that Windows does not trust. The certificate is recorded.
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new PairingException($"The server {uri.Authority} does not answer.");
        }
        catch (Exception ex) when (ex is SocketException or IOException or AuthenticationException)
        {
            throw new PairingException($"No TLS connection to the server {uri.Authority}: {ex.Message}", ex);
        }

        if (certificate is null)
            throw new PairingException($"The server {uri.Authority} sent no certificate.");
        using (certificate)
        {
            var spki = certificate.PublicKey.ExportSubjectPublicKeyInfo();
            return new ServerCertificateInfo(errors == SslPolicyErrors.None, ServerDeviceClient.SpkiPin(certificate),
                KeyFingerprint.Of(spki), certificate.Subject, certificate.NotAfter.ToUniversalTime());
        }
    }

    /// <summary>
    /// Makes the Device Key and sends <c>POST /api/pair</c> (design D7, step 3). The body has the Pairing Code, the public
    /// key, the machine name, the Control Time Zone, the users of the PC and the current policy of the PC. Throws
    /// <see cref="PairingException"/>; after a failure no key and no <c>server_link</c> row stay.
    /// </summary>
    /// <param name="tlsPin">The pin of a certificate that the parent confirmed, or null if Windows trusts it.</param>
    public async Task<PendingPairing> StartAsync(string serverUrl, string pairingCode, byte[]? tlsPin, CancellationToken cancellationToken)
    {
        if (!TryNormalizeServerUrl(serverUrl, out var url, out var urlError))
            throw new PairingException(urlError!);
        if (!PairingCode.TryNormalize(pairingCode, out var code))
            throw new PairingException(PairingCodeNotValid);
        if (ServerMode.Refresh() is { } existing)
            throw new PairingException($"This PC is already connected to the server {existing.ServerUrl}. Disconnect it first.");

        // The first revision of the server is this policy (spec "The first policy comes from the PC"). A value that the
        // revision check refuses would come back in the first revision and break the Pairing, so check it before the send.
        var policy = PolicyContentReader.Read(Today());
        var valid = PolicyContentValidator.Validate(policy, CategoryRepository.LocalProtectedPrograms());
        if (!valid.IsValid)
            throw new PairingException("The policy of this PC has a value that is not valid. Correct it first: " + valid.Error);
        var users = policy.Users.Select(u => new DeviceUser(u.Sid, u.DisplayName, u.IsRestricted)).ToList();

        // A key of an earlier Pairing that did not end (the PC is in Local Mode, checked above).
        DeviceKeyStore.DeleteMachineKey(KeyName);
        DeviceKeyHandle key;
        try
        {
            key = DeviceKeyStore.CreateMachineKey(KeyName);
        }
        catch (Exception ex)
        {
            throw new PairingException("The Device Key could not be created. Start the Admin app as an administrator: " + ex.Message, ex);
        }

        var clock = DeviceRequestClock.CreateDefault();
        try
        {
            var request = new PairRequest(code, key.Key.PublicKey, MachineName(), ControlTimeZone(), users, policy);
            var (status, body) = await PostPairAsync(url, tlsPin, PolicyJson.Serialize(request), clock, cancellationToken);
            if (status != 200)
                throw new PairingException(PairStatusText(status) + (status >= 500 ? MaybeAcceptedHint : string.Empty));

            PairResponse response;
            try
            {
                response = PolicyJson.Deserialize<PairResponse>(body);
            }
            catch (JsonException ex)
            {
                throw new PairingException("The answer of the server is not valid: " + ex.Message + MaybeAcceptedHint, ex);
            }
            if (!DeviceIds.IsValid(response.DeviceId) || !P256Signature.IsValidPublicKey(response.ServerSigningKey)
                || response.FirstRevision is null)
                throw new PairingException("The answer of the server is not valid (Device ID, signing key or first revision)." + MaybeAcceptedHint);
            return new PendingPairing(url, tlsPin, response, key, clock, policy);
        }
        catch
        {
            key.Dispose();
            TryDeleteKey();
            throw;
        }
    }

    /// <summary>
    /// The parent confirmed the fingerprint (design D7, step 4): checks the first revision with the Server Signing Key,
    /// saves <c>server_link</c> and applies the revision in one transaction. Returns the applied revision number. After
    /// a failure it sends the signed cancel, deletes the key and the row, and throws <see cref="PairingException"/>.
    /// </summary>
    public async Task<long> ConfirmAsync(PendingPairing pending, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pending);
        if (pending.Ended)
            throw new InvalidOperationException("The Pairing has ended.");
        var response = pending.Response;
        var check = PolicyRevisionCheck.Check(response.FirstRevision.Document, response.FirstRevision.Signature,
            response.ServerSigningKey, response.DeviceId, appliedRevision: 0);
        if (!check.IsValid)
        {
            await CancelAsync(pending, cancellationToken);
            throw new PairingException($"The first revision of the server is not valid ({check.Refusal}): {check.Detail}");
        }

        // A server error must never change the enforcement at the Pairing: the first revision has the policy that the PC
        // sent (spec "The first policy comes from the PC").
        var revision = check.Document!;
        if (PolicyContentComparer.FirstDifference(pending.SentPolicy, revision.Policy) is { } difference)
        {
            await CancelAsync(pending, cancellationToken);
            throw new PairingException("The first revision of the server differs from the policy of this PC (" + difference + "). " +
                                       "The Pairing stopped. The PC stays in Local Mode with its policy.");
        }

        // The read of the mode, the save of the row and the apply have one cleanup: after a failure no row of this
        // Pairing stays, the server gets the signed cancel, and the key goes.
        var saved = false;
        try
        {
            if (ServerMode.Refresh() is not null)
                throw new PairingException("Meanwhile this PC was connected to a server. The Pairing stopped.");

            var now = DateTime.UtcNow;
            ServerLinkRepository.Save(new ServerLink(pending.ServerUrl, response.DeviceId, response.ServerSigningKey, pending.TlsPin,
                AppliedRevision: 0, LastContactUtc: now, PairedAtUtc: now));
            saved = true;
            try
            {
                PolicyRevisionStore.Apply(revision);
            }
            catch (PolicyApplyException ex) when (ex.Refusal == PolicyApplyRefusal.NotNewer)
            {
                // The sync worker of the service can have read the new row and applied the same revision first. Then the
                // Pairing is complete; else the refusal is a failure.
                if (ServerLinkRepository.Get() is not { } link || link.DeviceId != revision.DeviceId || link.AppliedRevision < revision.Revision)
                    throw;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            if (saved)
            {
                try { ServerLinkRepository.Delete(); }
                catch (Exception) { /* the parent sees the error; the status card shows a row that stayed */ }
            }
            await CancelAsync(pending, CancellationToken.None);
            if (ex is PairingException)
                throw;
            throw new PairingException("The first revision could not be applied. The PC stays in Local Mode: " + ex.Message, ex);
        }

        pending.Ended = true;
        pending.Dispose();
        return revision.Revision;
    }

    /// <summary>
    /// "Cancel" at the fingerprint (design D7, step 5): sends the signed <c>DELETE /api/pair/{deviceId}</c> (best effort)
    /// with the new key, then deletes the key. It saves nothing. Returns true if the server confirmed the cancel; if
    /// not, the parent removes the device in the server web admin.
    /// </summary>
    public async Task<bool> CancelAsync(PendingPairing pending, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pending);
        if (pending.Ended)
            return false;
        pending.Ended = true;
        var confirmed = false;
        try
        {
            // The request needs the key, so it goes before the delete of the key.
            confirmed = await SendSignedDeleteAsync(pending.TemporaryLink, pending.Key.Key, pending.Clock,
                DeviceRoutes.PairCancel(pending.DeviceId), cancellationToken) is null;
        }
        finally
        {
            pending.Dispose();
            TryDeleteKey();
        }
        return confirmed;
    }

    /// <summary>
    /// "Disconnect from server" (design D12): sends the signed <c>DELETE /api/device</c> (best effort), deletes the Device Key
    /// (<c>NCryptDeleteKey</c>) and deletes the <c>server_link</c> row. The policy tables keep the last revision, so the PC
    /// continues in Local Mode with the same limits.
    /// </summary>
    /// <summary>
    /// "Move bot to server" (server-telegram, design D11): sends the local bot token in a signed device request. The server
    /// takes it only while it has no bot, and uses it only after the parent confirms it in its web admin. After the
    /// acceptance the PC deletes its local token and keeps the chat id. Each other answer keeps the token, which the PC
    /// does not use while it is in Server Mode.
    /// </summary>
    /// <returns>The outcome and a short reason for <see cref="BotOfferOutcome.Failed"/>.</returns>
    public async Task<(BotOfferOutcome Outcome, string? Error)> OfferBotAsync(CancellationToken cancellationToken)
    {
        var link = ServerLinkRepository.Get();
        if (link is null)
            return (BotOfferOutcome.NotPaired, null);
        var token = SettingsRepository.Get(SettingsRepository.KeyTelegramBotToken)?.Trim();
        if (string.IsNullOrEmpty(token))
            return (BotOfferOutcome.NoLocalToken, null);

        ServerResponse answer;
        try
        {
            using var key = OpenKey?.Invoke() ?? DeviceKeyStore.OpenMachineKey(KeyName);
            using var client = new ServerDeviceClient(link, key.Key, DeviceRequestClock.CreateDefault(), CreateHandler(link.TlsPin));
            answer = await client.OfferBotAsync(new TelegramBotOffer(token), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // The message never contains the token: the request failed before or without an answer.
            return (BotOfferOutcome.Failed, ex.GetType().Name + ": " + ex.Message.Replace(token, "<token>", StringComparison.Ordinal));
        }

        if (answer.Status == 404)
            return (BotOfferOutcome.NoTelegramOnServer, null);
        if (answer.Status != 200)
            return (BotOfferOutcome.Failed, DeviceRefusal.Describe(answer.Status, answer.Body));
        TelegramBotOfferResult result;
        try { result = PolicyJson.Deserialize<TelegramBotOfferResult>(answer.Body); }
        catch (System.Text.Json.JsonException) { return (BotOfferOutcome.Failed, "The answer of the server is not valid."); }

        if (result.Accepted)
        {
            SettingsRepository.Set(SettingsRepository.KeyTelegramBotToken, "");
            return (BotOfferOutcome.Moved, null);
        }
        return result.Reason == TelegramBotOfferResult.ReasonTokenRefused
            ? (BotOfferOutcome.TokenRefused, null)
            : (BotOfferOutcome.ServerHasBot, null);
    }

    public async Task<UnpairResult> UnpairAsync(CancellationToken cancellationToken)
    {
        var link = ServerLinkRepository.Get();
        if (link is null)
            return new UnpairResult(false, false, null, null);

        string? serverError;
        try
        {
            using var key = DeviceKeyStore.OpenMachineKey(KeyName);
            serverError = await SendSignedDeleteAsync(link, key.Key, DeviceRequestClock.CreateDefault(), DeviceRoutes.Device, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            serverError = "The Device Key could not be opened: " + ex.Message;
        }

        string? keyError = null;
        try
        {
            DeviceKeyStore.DeleteMachineKey(KeyName);
        }
        catch (Exception ex)
        {
            keyError = ex.Message;
        }

        ServerLinkRepository.Delete();
        return new UnpairResult(true, serverError is null, serverError, keyError);
    }

    /// <summary>Sends a signed DELETE. Returns null if the server confirmed it (2xx, or 404/410 for a device that is gone), else the reason.</summary>
    private async Task<string?> SendSignedDeleteAsync(ServerLink link, IDeviceKey key, DeviceRequestClock clock, string path,
        CancellationToken cancellationToken)
    {
        try
        {
            using var client = new ServerDeviceClient(link, key, clock, CreateHandler(link.TlsPin));
            var answer = await client.SendAsync(HttpMethod.Delete, path, null, CleanupTimeout, cancellationToken);
            // A wrong system clock: the refusal gave the server time (design D5, notes of PR #89), so one more try signs
            // with it.
            if (answer.Status == 401 && clock.HasServerTime)
                answer = await client.SendAsync(HttpMethod.Delete, path, null, CleanupTimeout, cancellationToken);
            return answer.Status is >= 200 and < 300 or 404 or DeviceRoutes.RemovedStatus
                ? null
                : $"The server answers with the status {answer.Status}.";
        }
        catch (Exception ex) when (ex is HttpRequestException or TimeoutException or ArgumentException)
        {
            return "The server is not reachable: " + ex.Message;
        }
    }

    private async Task<(int Status, byte[] Body)> PostPairAsync(string url, byte[]? tlsPin, byte[] body, DeviceRequestClock clock,
        CancellationToken cancellationToken)
    {
        using var http = new HttpClient(CreateHandler(tlsPin), disposeHandler: true) { Timeout = Timeout.InfiniteTimeSpan };
        using var request = new HttpRequestMessage(HttpMethod.Post, url + DeviceRoutes.Pair)
        {
            Content = new ByteArrayContent(body),
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(RequestTimeout);
        try
        {
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseContentRead, timeout.Token);
            var status = (int)response.StatusCode;
            // The same rule as ServerDeviceClient: the Date of an answer below 500 is the server time. The cancel then
            // signs with it, also if the system clock of the PC is wrong.
            if (response.Headers.Date is { } date && status < 500)
                clock.RecordServerDate(date);
            return (status, await response.Content.ReadAsByteArrayAsync(timeout.Token));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // The request can have reached the server before the timeout.
            throw new PairingException("The server does not answer." + MaybeAcceptedHint);
        }
        catch (HttpRequestException ex)
        {
            throw new PairingException("The server is not reachable, or its certificate is not confirmed: " + ex.Message + MaybeAcceptedHint, ex);
        }
    }

    /// <summary>
    /// The hint after a failure where the server can have accepted the Pairing (a timeout, a broken connection, a 5xx or
    /// an answer that is not valid): the PC saved nothing, but the server can list the device.
    /// </summary>
    /// <summary>The text for a Pairing Code that does not have the form of a code. The connect dialog shows it too.</summary>
    public const string PairingCodeNotValid = "The Pairing Code is not valid. It has 10 characters, for example ABCDE-FGHJK.";

    internal const string MaybeAcceptedHint =
        " This PC saved nothing. If the server accepted the PC all the same, remove it in the web admin of the Policy Server.";

    private static string PairStatusText(int status) => status switch
    {
        400 => "The server refused the request (status 400).",
        401 or 403 or 404 or 409 or 410 => "The Pairing Code is wrong, expired or already used. Make a new Pairing Code in the web admin of the Policy Server.",
        429 => "Too many tries. Wait some minutes, then try again.",
        _ => $"The server answers with the status {status}.",
    };

    private void TryDeleteKey()
    {
        try { DeviceKeyStore.DeleteMachineKey(KeyName); }
        catch (Exception) { /* the next Pairing deletes a leftover key before it makes a new one */ }
    }

    /// <summary>The registry value <c>ControlTimeZone</c> if its key is trusted and Windows knows the ID, else null.</summary>
    public static string? ReadControlTimeZone()
    {
        var reading = DataFolderRegistry.Default.ReadControlTimeZone();
        return reading.KeyError is null && reading.StoredId is { } id && SystemTimeZone.Find(id) is not null ? id : null;
    }
}

using System.Globalization;
using System.Net;

namespace ParentalControl.Server.Hosting;

/// <summary>
/// The settings of the Policy Server. They come from the environment of the container (<c>PCS_*</c>), through
/// <see cref="IConfiguration"/>, so a test can give its own values. Read them only through this class.
/// </summary>
public sealed record ServerOptions
{
    public const string DataDirKey = "PCS_DATA_DIR";
    public const string HttpsPortKey = "PCS_HTTPS_PORT";
    public const string HttpPortKey = "PCS_HTTP_PORT";
    public const string TrustedProxyKey = "PCS_TRUSTED_PROXY";
    public const string TlsCertKey = "PCS_TLS_CERT";
    public const string TlsKeyKey = "PCS_TLS_KEY";
    public const string TlsNamesKey = "PCS_TLS_NAMES";
    public const string SpaDirKey = "PCS_SPA_DIR";
    public const string TelegramApiBaseKey = "PCS_TELEGRAM_API_BASE";
    public const string DefaultTelegramApiBase = "https://api.telegram.org/";

    public const string DefaultDataDir = "/data";
    public const int DefaultHttpsPort = 8443;
    public const int DefaultHttpPort = 8080;

    /// <summary>The folder with <c>server.db</c> and <c>keys/</c>: the volume of the container.</summary>
    public required string DataDir { get; init; }

    public int HttpsPort { get; init; } = DefaultHttpsPort;

    /// <summary>The plain HTTP port. The server opens it only if <see cref="TrustedProxy"/> is set (design D15).</summary>
    public int HttpPort { get; init; } = DefaultHttpPort;

    /// <summary>The TLS proxy that can send plain HTTP and <c>X-Forwarded-For</c>, or null for none.</summary>
    public IPNetwork? TrustedProxy { get; init; }

    /// <summary>A PEM certificate file of the parent, or null for the self-signed certificate.</summary>
    public string? TlsCertPath { get; init; }

    /// <summary>The PEM key file of <see cref="TlsCertPath"/>, or null if the certificate file has the key.</summary>
    public string? TlsKeyPath { get; init; }

    /// <summary>More DNS names or IP addresses for the self-signed certificate.</summary>
    public IReadOnlyList<string> TlsNames { get; init; } = [];

    /// <summary>The folder with the build of the web admin (<c>web/admin/dist</c>).</summary>
    public required string SpaDir { get; init; }

    /// <summary>
    /// The base URL of the Telegram Bot API, with a slash at the end (server-telegram, design D2). Tests set a fake Bot
    /// API, so no real token goes into CI.
    /// </summary>
    public Uri TelegramApiBase { get; init; } = new(DefaultTelegramApiBase);

    public string DatabasePath => Path.Combine(DataDir, "server.db");
    public string KeysDir => Path.Combine(DataDir, "keys");

    /// <summary>Reads the settings. A value that is not valid stops the start with a clear message.</summary>
    public static ServerOptions From(IConfiguration configuration)
    {
        var dataDir = NonEmpty(configuration[DataDirKey]) ?? DefaultDataDir;
        return new ServerOptions
        {
            DataDir = Path.GetFullPath(dataDir),
            HttpsPort = Port(configuration, HttpsPortKey, DefaultHttpsPort),
            HttpPort = Port(configuration, HttpPortKey, DefaultHttpPort),
            TrustedProxy = ProxyNetwork(NonEmpty(configuration[TrustedProxyKey])),
            TlsCertPath = NonEmpty(configuration[TlsCertKey]),
            TlsKeyPath = NonEmpty(configuration[TlsKeyKey]),
            TlsNames = (NonEmpty(configuration[TlsNamesKey]) ?? "")
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            SpaDir = Path.GetFullPath(NonEmpty(configuration[SpaDirKey]) ?? Path.Combine(AppContext.BaseDirectory, "admin")),
            TelegramApiBase = ApiBase(NonEmpty(configuration[TelegramApiBaseKey])),
        };
    }

    /// <summary>The shortest IPv4 prefix of the trusted proxy without a warning in the log.</summary>
    public const int NarrowIPv4Prefix = 16;

    /// <summary>
    /// True if the trusted proxy is an IPv4 network with a prefix shorter than <see cref="NarrowIPv4Prefix"/>. Each
    /// address in that network can send plain HTTP and set the client address, so the start writes a warning.
    /// </summary>
    public bool TrustedProxyIsWide =>
        TrustedProxy is { } network
        && network.BaseAddress.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork
        && network.PrefixLength < NarrowIPv4Prefix;

    /// <summary>
    /// Parses an IP address or a CIDR network. A single address is a network of one address. A network with the prefix
    /// /0 (each address) stops the start: then each client could send plain HTTP and set its own client address.
    /// </summary>
    public static IPNetwork? ProxyNetwork(string? value)
    {
        if (value is null)
            return null;
        IPNetwork network;
        if (IPNetwork.TryParse(value, out var parsed))
            network = parsed;
        else if (IPAddress.TryParse(value, out var address))
            network = new IPNetwork(address, address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork ? 32 : 128);
        else
            throw new InvalidOperationException($"{TrustedProxyKey} must be an IP address or a CIDR network, not '{value}'.");
        if (network.PrefixLength == 0)
            throw new InvalidOperationException($"{TrustedProxyKey} must not be a /0 network ('{value}'). Name the address of the TLS proxy.");
        return network;
    }

    /// <summary>An absolute http or https URL without a query; the result ends with a slash.</summary>
    public static Uri ApiBase(string? value)
    {
        if (value is null)
            return new Uri(DefaultTelegramApiBase);
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http") || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.UserInfo))
            throw new InvalidOperationException($"{TelegramApiBaseKey} must be an http or https URL without a query, not '{value}'.");
        return uri.AbsoluteUri.EndsWith('/') ? uri : new Uri(uri.AbsoluteUri + "/");
    }

    private static int Port(IConfiguration configuration, string key, int fallback)
    {
        var text = NonEmpty(configuration[key]);
        if (text is null)
            return fallback;
        // Port 0 lets the OS select a free port (tests only).
        if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var port) && port is >= 0 and <= 65535)
            return port;
        throw new InvalidOperationException($"{key} must be a port number, not '{text}'.");
    }

    private static string? NonEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

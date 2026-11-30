using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using ParentalControl.Domain.PolicySync;
using ParentalControl.Server.Hosting;

namespace ParentalControl.Server.Security;

/// <summary>
/// The TLS certificate of the server (design D15). With <c>PCS_TLS_CERT</c> (and <c>PCS_TLS_KEY</c>) the server uses
/// the certificate of the parent. Without them it makes a self-signed ECDSA P-256 certificate at the first start:
/// <c>keys/tls.pem</c> (the certificate) and <c>keys/tls-key.pem</c> (its key, mode 0600). The certificate is valid
/// for <see cref="Validity"/>. <see cref="RenewIfDue"/> makes a new one <see cref="RenewBefore"/> before the end with
/// the same key, so the pin of the PC (the SHA-256 of the SubjectPublicKeyInfo, design D4) stays valid.
/// Kestrel reads <see cref="Current"/> for each new connection, so a renewal needs no restart.
/// </summary>
public sealed class TlsCertificateProvider
{
    public const string CertificateFileName = "tls.pem";
    public const string KeyFileName = "tls-key.pem";
    public static readonly TimeSpan Validity = TimeSpan.FromDays(825);
    public static readonly TimeSpan RenewBefore = TimeSpan.FromDays(30);

    private readonly ServerOptions _options;
    private readonly TimeProvider _time;
    private readonly ILogger<TlsCertificateProvider> _logger;
    private readonly Lock _gate = new();
    private X509Certificate2? _current;

    public TlsCertificateProvider(ServerOptions options, TimeProvider time, ILogger<TlsCertificateProvider> logger)
    {
        _options = options;
        _time = time;
        _logger = logger;
    }

    /// <summary>True if the certificate comes from <c>PCS_TLS_CERT</c>; then the server never renews it.</summary>
    public bool IsGiven => _options.TlsCertPath is not null;

    public X509Certificate2 Current => _current ?? throw new InvalidOperationException("The TLS certificate is not loaded.");

    /// <summary>The fingerprint of the public key of <see cref="Current"/>, for the log and the trust-on-first-use check.</summary>
    public string Fingerprint => KeyFingerprint.Of(Current.PublicKey.ExportSubjectPublicKeyInfo());

    public string CertificatePath => Path.Combine(_options.KeysDir, CertificateFileName);
    public string KeyPath => Path.Combine(_options.KeysDir, KeyFileName);

    /// <summary>Loads or makes the certificate. The server calls it one time at its start.</summary>
    public void Initialize()
    {
        lock (_gate)
        {
            if (_options.TlsCertPath is { } certPath)
            {
                using var given = X509Certificate2.CreateFromPemFile(certPath, _options.TlsKeyPath);
                if (!given.HasPrivateKey)
                    throw new InvalidOperationException($"{ServerOptions.TlsCertKey} has no private key. Set {ServerOptions.TlsKeyKey}.");
                Swap(ForKestrel(given));
                _logger.LogInformation("TLS: the certificate of {Path} is valid until {NotAfter:u}", certPath, Current.NotAfter.ToUniversalTime());
                return;
            }

            PrivateFiles.EnsureDirectory(_options.KeysDir);
            using var key = LoadOrCreateKey();
            if (File.Exists(CertificatePath))
            {
                using var stored = X509Certificate2.CreateFromPem(File.ReadAllText(CertificatePath));
                if (stored.PublicKey.ExportSubjectPublicKeyInfo().AsSpan().SequenceEqual(key.ExportSubjectPublicKeyInfo()))
                {
                    using var withKey = stored.CopyWithPrivateKey(key);
                    Swap(ForKestrel(withKey));
                }
                else
                {
                    _logger.LogWarning("TLS: {Path} does not belong to {Key}. The server makes a new certificate.", CertificatePath, KeyPath);
                }
            }
            if (_current is null || IsDue(_current))
                Renew(key);
        }
    }

    /// <summary>Makes a new self-signed certificate with the same key if the end is less than 30 days away.</summary>
    /// <returns>True if it made a new certificate.</returns>
    public bool RenewIfDue()
    {
        if (IsGiven)
            return false;
        lock (_gate)
        {
            if (_current is not null && !IsDue(_current))
                return false;
            using var key = LoadOrCreateKey();
            Renew(key);
            return true;
        }
    }

    private bool IsDue(X509Certificate2 certificate) =>
        _time.GetUtcNow() >= new DateTimeOffset(certificate.NotAfter.ToUniversalTime()) - RenewBefore;

    private void Renew(ECDsa key)
    {
        using var created = CreateSelfSigned(key, _time.GetUtcNow(), _options.TlsNames);
        PrivateFiles.WriteAllText(CertificatePath, created.ExportCertificatePem());
        Swap(ForKestrel(created));
        _logger.LogInformation("TLS: new self-signed certificate, valid until {NotAfter:u}", Current.NotAfter.ToUniversalTime());
    }

    private ECDsa LoadOrCreateKey()
    {
        var key = ECDsa.Create();
        try
        {
            if (File.Exists(KeyPath))
            {
                key.ImportFromPem(File.ReadAllText(KeyPath));
                if (!P256Signature.IsP256(key))
                    throw new InvalidOperationException($"{KeyPath} is not an ECDSA P-256 key.");
            }
            else
            {
                key.GenerateKey(ECCurve.NamedCurves.nistP256);
                PrivateFiles.WriteAllText(KeyPath, key.ExportPkcs8PrivateKeyPem());
            }
            return key;
        }
        catch
        {
            key.Dispose();
            throw;
        }
    }

    /// <summary>
    /// A self-signed server certificate for <c>localhost</c>, the loopback addresses, the host name and
    /// <paramref name="extraNames"/> (DNS names or IP addresses). The PC trusts it by its pin, not by its names.
    /// </summary>
    public static X509Certificate2 CreateSelfSigned(ECDsa key, DateTimeOffset now, IEnumerable<string> extraNames)
    {
        var request = new CertificateRequest("CN=Parental Control Server", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));

        var names = new SubjectAlternativeNameBuilder();
        var dnsNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "localhost" };
        var addresses = new HashSet<IPAddress> { IPAddress.Loopback, IPAddress.IPv6Loopback };
        if (!string.IsNullOrWhiteSpace(Environment.MachineName))
            dnsNames.Add(Environment.MachineName);
        foreach (var name in extraNames)
        {
            if (IPAddress.TryParse(name, out var address))
                addresses.Add(address);
            else if (Uri.CheckHostName(name) == UriHostNameType.Dns)
                dnsNames.Add(name);
        }
        foreach (var dns in dnsNames)
            names.AddDnsName(dns);
        foreach (var address in addresses)
            names.AddIpAddress(address);
        request.CertificateExtensions.Add(names.Build());

        // Apple accepts a TLS server certificate of at most 825 days, so the whole period is 825 days.
        var notBefore = now.AddMinutes(-5);
        return request.CreateSelfSigned(notBefore, notBefore + Validity);
    }

    /// <summary>
    /// A copy through PKCS#12. SslStream on macOS and Windows refuses a certificate with an ephemeral key; Linux
    /// accepts both forms.
    /// </summary>
    private static X509Certificate2 ForKestrel(X509Certificate2 certificate) =>
        X509CertificateLoader.LoadPkcs12(certificate.Export(X509ContentType.Pkcs12), null);

    private void Swap(X509Certificate2 next)
    {
        // The old certificate stays alive: a TLS handshake that runs now can still use it.
        _current = next;
    }}

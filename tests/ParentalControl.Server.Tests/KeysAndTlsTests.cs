using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using ParentalControl.Domain.PolicySync;
using ParentalControl.Server.Admin;
using ParentalControl.Server.Hosting;
using ParentalControl.Server.Security;
using ParentalControl.Server.Web;

namespace ParentalControl.Server.Tests;

/// <summary>Task 2.3: the Server Signing Key, the TLS certificate and the rule "HTTPS only" on a real Kestrel.</summary>
public class KeysAndTlsTests
{
    [Fact]
    public async Task A_restart_keeps_the_same_signing_key_and_certificate()
    {
        await using var server = await ServerFixture.StartAsync();
        var key1 = server.App.Services.GetRequiredService<ServerSigningKey>().PublicKey;
        var cert1 = server.App.Services.GetRequiredService<TlsCertificateProvider>().Current;
        var thumbprint1 = cert1.Thumbprint;

        await server.RestartAsync();

        var signingKey = server.App.Services.GetRequiredService<ServerSigningKey>();
        var cert2 = server.App.Services.GetRequiredService<TlsCertificateProvider>().Current;
        Assert.Equal(key1, signingKey.PublicKey);
        Assert.Equal(thumbprint1, cert2.Thumbprint);
        Assert.True(P256Signature.IsValidPublicKey(signingKey.PublicKey));
        Assert.Equal(KeyFingerprint.Of(key1), signingKey.Fingerprint);
    }

    [Fact]
    public async Task The_signing_key_signs_documents_that_the_Domain_verifies()
    {
        await using var server = await ServerFixture.StartAsync();
        var key = server.App.Services.GetRequiredService<ServerSigningKey>();
        var document = "{\"deviceId\":\"dev-1\",\"revision\":1}"u8.ToArray();

        var signature = key.Sign(document);

        Assert.Equal(P256Signature.SignatureLength, signature.Length);
        Assert.True(P256Signature.Verify(key.PublicKey, document, signature));
    }

    [Fact]
    public async Task The_self_signed_certificate_is_P256_for_825_days()
    {
        await using var server = await ServerFixture.StartAsync();
        var cert = server.App.Services.GetRequiredService<TlsCertificateProvider>().Current;

        Assert.True(cert.HasPrivateKey);
        using var publicKey = cert.GetECDsaPublicKey();
        Assert.NotNull(publicKey);
        Assert.True(P256Signature.IsP256(publicKey!));
        Assert.Equal(TimeSpan.FromDays(825), cert.NotAfter - cert.NotBefore);
        Assert.Contains("localhost", cert.GetNameInfo(X509NameType.DnsName, false), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void The_certificate_is_renewed_30_days_before_its_end_with_the_same_key()
    {
        var dir = TempFolder.Create();
        var time = new FakeTimeProvider(ServerFixture.Start);
        var options = new ServerOptions { DataDir = dir, SpaDir = dir };
        var provider = new TlsCertificateProvider(options, time, NullLogger<TlsCertificateProvider>.Instance);
        provider.Initialize();
        var first = provider.Current;
        var spki = first.PublicKey.ExportSubjectPublicKeyInfo();

        time.Advance(TimeSpan.FromDays(825 - 31));
        Assert.False(provider.RenewIfDue());
        Assert.Same(first, provider.Current);

        time.Advance(TimeSpan.FromDays(2));
        Assert.True(provider.RenewIfDue());
        var renewed = provider.Current;
        Assert.NotEqual(first.Thumbprint, renewed.Thumbprint);
        Assert.True(renewed.NotAfter > first.NotAfter);
        // The pin of the PC is the SubjectPublicKeyInfo: it stays the same.
        Assert.Equal(spki, renewed.PublicKey.ExportSubjectPublicKeyInfo());

        // A new start reads the renewed certificate.
        var again = new TlsCertificateProvider(options, time, NullLogger<TlsCertificateProvider>.Instance);
        again.Initialize();
        Assert.Equal(renewed.Thumbprint, again.Current.Thumbprint);
    }

    [Fact]
    public void A_changed_given_certificate_is_loaded_and_a_bad_one_keeps_the_current()
    {
        var root = TempFolder.Create();
        var certPath = Path.Combine(root, "cert.pem");
        var keyPath = Path.Combine(root, "key.pem");
        var firstThumbprint = WriteGivenCertificate(certPath, keyPath, ServerFixture.Start);
        var options = new ServerOptions { DataDir = root, SpaDir = root, TlsCertPath = certPath, TlsKeyPath = keyPath };
        var provider = new TlsCertificateProvider(options, new FakeTimeProvider(ServerFixture.Start), NullLogger<TlsCertificateProvider>.Instance);
        provider.Initialize();
        Assert.Equal(firstThumbprint, provider.Current.Thumbprint);

        // No change of the files: no reload.
        Assert.False(provider.CheckForChange());

        // The parent (or certbot) replaces the files while the server runs.
        var secondThumbprint = WriteGivenCertificate(certPath, keyPath, ServerFixture.Start.AddDays(60));
        TouchLater(certPath, keyPath, 1);
        Assert.True(provider.CheckForChange());
        Assert.Equal(secondThumbprint, provider.Current.Thumbprint);
        Assert.True(provider.Current.HasPrivateKey);

        // A broken file keeps the current certificate.
        File.WriteAllText(certPath, "-----BEGIN CERTIFICATE-----\nnot a certificate\n-----END CERTIFICATE-----\n");
        TouchLater(certPath, keyPath, 2);
        Assert.False(provider.CheckForChange());
        Assert.Equal(secondThumbprint, provider.Current.Thumbprint);

        // A certificate with a key of another certificate keeps the current one too.
        using (var otherKey = ECDsa.Create(ECCurve.NamedCurves.nistP256))
        using (var cert = TlsCertificateProvider.CreateSelfSigned(otherKey, ServerFixture.Start, []))
            File.WriteAllText(certPath, cert.ExportCertificatePem());
        TouchLater(certPath, keyPath, 3);
        Assert.False(provider.CheckForChange());
        Assert.Equal(secondThumbprint, provider.Current.Thumbprint);
    }

    private static string WriteGivenCertificate(string certPath, string keyPath, DateTimeOffset now)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var cert = TlsCertificateProvider.CreateSelfSigned(key, now, ["pcs.example"]);
        File.WriteAllText(certPath, cert.ExportCertificatePem());
        File.WriteAllText(keyPath, key.ExportPkcs8PrivateKeyPem());
        return cert.Thumbprint;
    }

    /// <summary>Sets clearly different file times, because two writes in one test can get the same time.</summary>
    private static void TouchLater(string certPath, string keyPath, int minutes)
    {
        var time = DateTime.UtcNow.AddMinutes(minutes);
        File.SetLastWriteTimeUtc(certPath, time);
        File.SetLastWriteTimeUtc(keyPath, time);
    }

    [Fact]
    public async Task A_given_certificate_is_used_and_not_written()
    {
        var root = TempFolder.Create();
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var cert = TlsCertificateProvider.CreateSelfSigned(key, ServerFixture.Start, ["pcs.example"]);
        var certPath = Path.Combine(root, "cert.pem");
        var keyPath = Path.Combine(root, "key.pem");
        File.WriteAllText(certPath, cert.ExportCertificatePem());
        File.WriteAllText(keyPath, key.ExportPkcs8PrivateKeyPem());

        await using var server = await ServerFixture.StartAsync(new()
        {
            [ServerOptions.TlsCertKey] = certPath,
            [ServerOptions.TlsKeyKey] = keyPath,
        });

        var provider = server.App.Services.GetRequiredService<TlsCertificateProvider>();
        Assert.Equal(cert.Thumbprint, provider.Current.Thumbprint);
        Assert.False(provider.RenewIfDue());
        Assert.False(File.Exists(Path.Combine(server.DataDir, "keys", TlsCertificateProvider.CertificateFileName)));
    }

    [Fact]
    public async Task Kestrel_serves_HTTPS_with_the_stored_certificate_and_has_no_HTTP_port_without_a_proxy()
    {
        var dataDir = TempFolder.Create();
        var (addresses, served) = await RunKestrelAsync(dataDir, trustedProxy: null);
        Assert.Single(addresses);
        Assert.StartsWith("https://", addresses[0]);

        var stored = X509Certificate2.CreateFromPem(File.ReadAllText(Path.Combine(dataDir, "keys", TlsCertificateProvider.CertificateFileName)));
        Assert.Equal(stored.Thumbprint, served.Thumbprint);

        // A restart serves the same certificate (the pin of the PC stays valid).
        var (_, servedAgain) = await RunKestrelAsync(dataDir, trustedProxy: null);
        Assert.Equal(served.Thumbprint, servedAgain.Thumbprint);
    }

    [Fact]
    public async Task Kestrel_refuses_plain_HTTP_from_a_source_that_is_not_the_proxy()
    {
        var dataDir = TempFolder.Create();
        await using var app = BuildKestrel(dataDir, trustedProxy: "10.255.255.1");
        await app.StartAsync();
        var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.ToList();
        var http = addresses.Single(a => a.StartsWith("http://", StringComparison.Ordinal));

        using var client = new HttpClient();
        var response = await client.GetAsync(LocalUrl(http, "/admin"));
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(ServerTexts.HttpsOnly, await response.Content.ReadAsStringAsync());

        var api = await client.PostAsync(LocalUrl(http, ServerRoutes.Login), ServerFixture.Json(new { code = "123456" }));
        Assert.Equal(HttpStatusCode.Forbidden, api.StatusCode);
        await app.StopAsync();
    }

    private static async Task<(List<string> Addresses, X509Certificate2 Served)> RunKestrelAsync(string dataDir, string? trustedProxy)
    {
        await using var app = BuildKestrel(dataDir, trustedProxy);
        await app.StartAsync();
        var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.ToList();
        var https = addresses.Single(a => a.StartsWith("https://", StringComparison.Ordinal));

        X509Certificate2? served = null;
        using var handler = new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = (_, certificate, _, _) =>
            {
                served = new X509Certificate2(certificate!);
                return true;
            },
        };
        using var client = new HttpClient(handler);
        var response = await client.GetAsync(LocalUrl(https, ServerRoutes.Health));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await app.StopAsync();
        SqliteConnection.ClearAllPools();
        return (addresses, served!);
    }

    private static WebApplication BuildKestrel(string dataDir, string? trustedProxy)
    {
        var settings = new Dictionary<string, string?>
        {
            [ServerOptions.DataDirKey] = dataDir,
            [ServerOptions.SpaDirKey] = dataDir,
            [ServerOptions.HttpsPortKey] = "0",
            [ServerOptions.HttpPortKey] = "0",
            [ServerOptions.TrustedProxyKey] = trustedProxy,
        };
        return ServerApp.Build([], builder =>
        {
            builder.Configuration.AddInMemoryCollection(settings);
            builder.Services.AddSingleton<ISetupTokenSink>(new CapturingTokenSink());
        });
    }

    /// <summary>Kestrel reports "https://[::]:port"; the client connects to the loopback address.</summary>
    private static string LocalUrl(string address, string path)
    {
        var port = new Uri(address.Replace("[::]", "localhost", StringComparison.Ordinal).Replace("0.0.0.0", "localhost", StringComparison.Ordinal)).Port;
        var scheme = address.StartsWith("https", StringComparison.Ordinal) ? "https" : "http";
        return $"{scheme}://127.0.0.1:{port}{path}";
    }
}

using ParentalControl.Server.Admin;
using ParentalControl.Server.Data;
using ParentalControl.Server.Devices;
using ParentalControl.Server.Policy;
using ParentalControl.Server.Security;
using ParentalControl.Server.Web;

namespace ParentalControl.Server.Hosting;

/// <summary>
/// Builds the Policy Server: the services, Kestrel, the pipeline and the routes. <c>Program</c> runs it; a test calls
/// <see cref="Build"/> with <c>UseTestServer()</c> and its own settings in <paramref name="configure"/>.
/// </summary>
public static class ServerApp
{
    /// <param name="configure">Changes the builder before the build, for example the settings or the TimeProvider of a test.</param>
    /// <param name="mapRoutes">Adds routes to the route groups (the next tasks, or a test).</param>
    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null, Action<ServerRouteGroups>? mapRoutes = null)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Logging.AddSimpleConsole(o =>
        {
            o.SingleLine = true;
            o.TimestampFormat = "yyyy-MM-dd HH:mm:ss ";
            o.UseUtcTimestamp = true;
        });
        // One line per request is too much for the container log; the server logs its own decisions.
        builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
        // The URL of the Bot API contains the token: no HTTP client log line below Warning (server-telegram, design D2).
        builder.Logging.AddFilter("System.Net.Http.HttpClient", LogLevel.Warning);
        builder.Logging.AddFilter("Microsoft.Extensions.Http", LogLevel.Warning);

        // The settings are read when a service first needs them, so a test can change them in configure.
        builder.Services.AddSingleton(sp => ServerOptions.From(sp.GetRequiredService<IConfiguration>()));
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<ServerDatabase>();
        builder.Services.AddSingleton(sp => ServerSigningKey.LoadOrCreate(sp.GetRequiredService<ServerOptions>().KeysDir));
        builder.Services.AddSingleton<TlsCertificateProvider>();
        builder.Services.AddSingleton<ISetupTokenSink, ConsoleSetupTokenSink>();
        builder.Services.AddSingleton<ServerAdminAccess>();
        builder.Services.AddSingleton<ServerAdminSpa>();
        builder.Services.AddSingleton<DeviceSignals>();
        builder.Services.AddSingleton<SqliteNonceStore>();
        builder.Services.AddSingleton<PolicyService>();
        builder.Services.AddSingleton<PairingService>();
        builder.Services.AddSingleton<CommandService>();
        builder.Services.AddSingleton(_ => Telegram.TelegramTransport.Default());
        builder.Services.AddSingleton<Telegram.TelegramApi>();
        builder.Services.AddSingleton<Telegram.TelegramBot>();
        builder.Services.AddSingleton<Telegram.TelegramSender>();
        builder.Services.AddSingleton(new Telegram.TelegramLoopSettings());
        builder.Services.AddHostedService<Telegram.TelegramPollerService>();
        builder.Services.AddHostedService<Telegram.TelegramSenderService>();
        builder.Services.AddHostedService<CertificateRenewalService>();
        builder.Services.AddHostedService<RetentionService>();

        builder.WebHost.ConfigureKestrel((_, kestrel) =>
        {
            var options = kestrel.ApplicationServices.GetRequiredService<ServerOptions>();
            var certificates = kestrel.ApplicationServices.GetRequiredService<TlsCertificateProvider>();
            kestrel.AddServerHeader = false;
            // The largest body of the server: a usage upload or a Pairing (DeviceAuthFilter.MaxBodyBytes).
            kestrel.Limits.MaxRequestBodySize = DeviceAuthFilter.MaxBodyBytes;
            kestrel.ListenAnyIP(options.HttpsPort, listen =>
                listen.UseHttps(https => https.ServerCertificateSelector = (_, _) => certificates.Current));
            // Plain HTTP only for the trusted TLS proxy (design D15). Without it there is no HTTP port.
            if (options.TrustedProxy is not null)
                kestrel.ListenAnyIP(options.HttpPort);
        });

        configure?.Invoke(builder);

        var app = builder.Build();
        Start(app.Services);

        var options = app.Services.GetRequiredService<ServerOptions>();
        app.UseServerDate(app.Services.GetRequiredService<TimeProvider>());
        app.UseServerFeatures();
        app.UseHttpsOnlyGate(options);
        // The gate runs after routing, so it sees the selected endpoint, and before the endpoints.
        app.UseRouting();
        app.UseAdminGate();
        var groups = ServerRoutes.Map(app);
        DeviceApi.Map(groups);
        AdminPolicyApi.Map(groups);
        AdminDevicesApi.Map(groups);
        TelegramDeviceApi.Map(groups);
        TelegramAdminApi.Map(groups);
        mapRoutes?.Invoke(groups);
        return app;
    }

    /// <summary>
    /// The first steps of each start: the database and its schema, the Server Signing Key, the TLS certificate and,
    /// if the sign-in is not set up, a new Setup Token on stdout.
    /// </summary>
    private static void Start(IServiceProvider services)
    {
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("ParentalControl.Server");
        var options = services.GetRequiredService<ServerOptions>();
        logger.LogInformation("Parental Control {Version}, data folder {DataDir}", ServerVersion.DisplayName, options.DataDir);

        services.GetRequiredService<ServerDatabase>().Initialize();
        var signingKey = services.GetRequiredService<ServerSigningKey>();
        logger.LogInformation("Server Signing Key fingerprint: {Fingerprint}", signingKey.Fingerprint);

        var certificates = services.GetRequiredService<TlsCertificateProvider>();
        certificates.Initialize();
        logger.LogInformation("TLS certificate key fingerprint: {Fingerprint}", certificates.Fingerprint);
        logger.LogInformation("HTTPS on port {Port}{Http}", options.HttpsPort,
            options.TrustedProxy is { } proxy ? $"; plain HTTP on port {options.HttpPort} only from {proxy}" : "");
        if (options.TrustedProxyIsWide)
            logger.LogWarning("{Key} {Proxy} is a wide network: each address in it can send plain HTTP and set the client address. Name only the TLS proxy.",
                ServerOptions.TrustedProxyKey, options.TrustedProxy);

        services.GetRequiredService<ServerAdminAccess>().IssueSetupTokenIfNotSetUp();
    }
}

public static class ServerDateExtensions
{
    /// <summary>
    /// Sends the features of the server on each answer of a device route, also on 204 and on a refusal
    /// (server-telegram, design D14). A PC holds its alerts and requests until it sees <c>telegram</c>.
    /// </summary>
    public static IApplicationBuilder UseServerFeatures(this IApplicationBuilder app) => app.Use((ctx, next) =>
    {
        if (ctx.Request.Path.StartsWithSegments("/api/device") || ctx.Request.Path.StartsWithSegments(ParentalControl.Domain.PolicySync.DeviceRoutes.Pair))
        {
            ctx.Response.OnStarting(() =>
            {
                ctx.Response.Headers[ParentalControl.Domain.PolicySync.TelegramRoutes.FeaturesHeader] = ServerFeatures;
                return Task.CompletedTask;
            });
        }
        return next(ctx);
    });

    /// <summary>The value of the features header.</summary>
    public const string ServerFeatures = ParentalControl.Domain.PolicySync.TelegramRoutes.FeatureTelegram + ","
        + ParentalControl.Domain.PolicySync.TelegramRoutes.FeatureCategoryBreaks + ","
        + ParentalControl.Domain.PolicySync.TelegramRoutes.FeatureCategoryModes;

    /// <summary>The features of the server as a list, for the poll answer (server-telegram D14, category-breaks D10).</summary>
    public static IReadOnlyList<string> ServerFeatureList { get; } = ParentalControl.Domain.PolicySync.TelegramRoutes.ParseFeatures(ServerFeatures);

    /// <summary>
    /// Sends the <c>Date</c> header on each answer, from the clock of the server (design D5). The PC takes the request
    /// time of its signatures from this header, also from a refusal, so the header must be on each answer.
    /// </summary>
    public static IApplicationBuilder UseServerDate(this IApplicationBuilder app, TimeProvider time) => app.Use((ctx, next) =>
    {
        ctx.Response.OnStarting(() =>
        {
            ctx.Response.Headers.Date = time.GetUtcNow().ToString("R", System.Globalization.CultureInfo.InvariantCulture);
            return Task.CompletedTask;
        });
        return next(ctx);
    });
}

/// <summary>
/// Checks the TLS certificate one time per hour: it renews the self-signed certificate 30 days before its end, and it
/// reads a given certificate (<c>PCS_TLS_CERT</c>) again when its files change.
/// </summary>
public sealed class CertificateRenewalService(TlsCertificateProvider certificates, TimeProvider time, ILogger<CertificateRenewalService> logger)
    : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval, time);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                certificates.CheckForChange();
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "TLS: the check of the certificate failed");
            }
        }
    }
}

using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using ParentalControl.Domain.AdminAccess;
using ParentalControl.Server.Admin;
using ParentalControl.Server.Data;
using ParentalControl.Server.Hosting;
using ParentalControl.Server.Web;
using ParentalControl.Server;

namespace ParentalControl.Server.Tests;

/// <summary>A Setup Token sink that keeps the tokens for the test (the server keeps only a hash).</summary>
public sealed class CapturingTokenSink : ISetupTokenSink
{
    private readonly List<string> _tokens = [];

    public IReadOnlyList<string> Tokens
    {
        get { lock (_tokens) return _tokens.ToList(); }
    }

    public string Last => Tokens[^1];

    public void Publish(string token, DateTimeOffset expiresUtc)
    {
        lock (_tokens)
            _tokens.Add(token);
    }
}

/// <summary>
/// One server on a TestServer, with its own data folder, a fake clock and a fake web admin build. Dispose it to stop
/// the server; <see cref="RestartAsync"/> starts a new server on the same data folder.
/// </summary>
public sealed class ServerFixture : IAsyncDisposable
{
    /// <summary>The test header that sets the TCP peer address. Only the test pipeline reads it.</summary>
    public const string RemoteIpHeader = "X-Test-Remote-Ip";

    public const string DefaultRemoteIp = "192.168.1.20";

    public static readonly DateTimeOffset Start = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    private readonly Dictionary<string, string?> _settings;
    private readonly Action<ServerRouteGroups>? _routes;

    private ServerFixture(string dataDir, string spaDir, FakeTimeProvider time, CapturingTokenSink tokens,
        Dictionary<string, string?> settings, Action<ServerRouteGroups>? routes)
    {
        DataDir = dataDir;
        SpaDir = spaDir;
        Time = time;
        Tokens = tokens;
        _settings = settings;
        _routes = routes;
    }

    public string DataDir { get; }
    public string SpaDir { get; }
    public FakeTimeProvider Time { get; }
    public CapturingTokenSink Tokens { get; }

    /// <summary>The fake Bot API of each server of this fixture (server-telegram). It keeps its state across a restart.</summary>
    public FakeBotApi BotApi { get; } = new();

    /// <summary>Each log line of the server, of each category and level.</summary>
    public CapturingLoggerProvider Logs { get; } = new();

    public Telegram.TelegramBot Bot => App.Services.GetRequiredService<Telegram.TelegramBot>();
    public Telegram.TelegramSender Sender => App.Services.GetRequiredService<Telegram.TelegramSender>();
    public WebApplication App { get; private set; } = null!;
    public TestServer Server => App.GetTestServer();
    public ServerDatabase Database => App.Services.GetRequiredService<ServerDatabase>();

    public static async Task<ServerFixture> StartAsync(Dictionary<string, string?>? settings = null, Action<ServerRouteGroups>? routes = null)
    {
        var root = TempFolder.Create();
        var spaDir = Path.Combine(root, "spa");
        WriteFakeSpa(spaDir);
        var fixture = new ServerFixture(Path.Combine(root, "data"), spaDir, new FakeTimeProvider(Start), new CapturingTokenSink(),
            settings ?? [], routes);
        await fixture.StartServerAsync();
        return fixture;
    }

    public async Task RestartAsync()
    {
        await App.DisposeAsync();
        SqliteConnection.ClearAllPools();
        await StartServerAsync();
    }

    private async Task StartServerAsync()
    {
        var settings = new Dictionary<string, string?>(_settings) { [ServerOptions.DataDirKey] = DataDir };
        settings.TryAdd(ServerOptions.SpaDirKey, SpaDir);
        settings.TryAdd(ServerOptions.TelegramApiBaseKey, FakeBotApi.BaseUrl);
        App = ServerApp.Build([], builder =>
        {
            builder.WebHost.UseTestServer();
            builder.Configuration.AddInMemoryCollection(settings);
            builder.Services.AddSingleton<TimeProvider>(Time);
            builder.Services.AddSingleton<ISetupTokenSink>(Tokens);
            builder.Services.AddTransient<IStartupFilter, TestRemoteAddressFilter>();
            // The bot talks only to the fake Bot API, and the test runs its rounds one at a time.
            builder.Services.AddSingleton(new Telegram.TelegramTransport(BotApi));
            builder.Services.AddSingleton(new Telegram.TelegramLoopSettings { Enabled = false });
            builder.Logging.SetMinimumLevel(Microsoft.Extensions.Logging.LogLevel.Trace);
            builder.Logging.AddProvider(Logs);
        }, _routes);
        await App.StartAsync();
    }

    /// <summary>A client with a cookie store. The base address sets the scheme: https for the normal case.</summary>
    public HttpClient Client(string baseAddress = "https://localhost", string remoteIp = DefaultRemoteIp)
    {
        var client = new HttpClient(new CookieHandler(Server.CreateHandler())) { BaseAddress = new Uri(baseAddress) };
        client.DefaultRequestHeaders.Add(RemoteIpHeader, remoteIp);
        return client;
    }

    public byte[] TotpKey()
    {
        var secret = Database.Read(AdminRepository.Get).TotpSecret!;
        Assert.True(TotpSecret.TryDecode(secret, out var key));
        return key;
    }

    public string CurrentCode() => Totp.ComputeCode(TotpKey(), Totp.StepAt(Time.GetUtcNow()));

    public static string CodeFor(string secret, DateTimeOffset time)
    {
        Assert.True(TotpSecret.TryDecode(secret, out var key));
        return Totp.ComputeCode(key, Totp.StepAt(time));
    }

    /// <summary>Runs the setup with the last Setup Token and signs the client in.</summary>
    public async Task SetUpAsync(HttpClient client)
    {
        var start = await client.PostAsync(ServerRoutes.SetupStart, Json(new { token = Tokens.Last }));
        start.EnsureSuccessStatusCode();
        var secret = (await ReadJsonAsync(start)).GetProperty("secret").GetString()!;
        var complete = await client.PostAsync(ServerRoutes.SetupComplete, Json(new { token = Tokens.Last, code = CodeFor(secret, Time.GetUtcNow()) }));
        complete.EnsureSuccessStatusCode();
        // The setup used the code of this step; the next login needs a later step.
        Time.Advance(TimeSpan.FromSeconds(Totp.StepSeconds));
    }

    public static StringContent Json(object value) =>
        new(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json");

    public static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();

    public async ValueTask DisposeAsync()
    {
        await App.DisposeAsync();
        SqliteConnection.ClearAllPools();
    }

    private static void WriteFakeSpa(string spaDir)
    {
        Directory.CreateDirectory(Path.Combine(spaDir, "assets"));
        // The placeholders of web/admin/index.html (AdminPageContract).
        File.WriteAllText(Path.Combine(spaDir, "index.html"),
            """
            <!doctype html><html lang="de"><head>
            <meta name="pc-admin-view" content="__PC_ADMIN_VIEW__" />
            <meta name="pc-admin-host" content="__PC_ADMIN_HOST__" />
            <meta name="pc-version" content="__PC_VERSION__" />
            <meta name="pc-server-url" content="__PC_SERVER_URL__" />
            <script type="module" src="/admin/assets/index-abc.js"></script>
            </head><body><div id="root"></div></body></html>
            """);
        File.WriteAllText(Path.Combine(spaDir, "assets", "index-abc.js"), "console.log('admin');");
    }

    /// <summary>
    /// Sets the TCP peer address from <see cref="RemoteIpHeader"/> and the raw request target, before the server pipeline
    /// runs.
    /// </summary>
    private sealed class TestRemoteAddressFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (ctx, nextMiddleware) =>
            {
                if (IPAddress.TryParse(ctx.Request.Headers[RemoteIpHeader].ToString(), out var address))
                    ctx.Connection.RemoteIpAddress = address;
                // Kestrel sets the raw request target; the TestServer does not. The device signature covers it (design D5).
                var request = ctx.Features.Get<IHttpRequestFeature>()!;
                if (string.IsNullOrEmpty(request.RawTarget))
                    request.RawTarget = ctx.Request.PathBase.ToUriComponent() + ctx.Request.Path.ToUriComponent() + ctx.Request.QueryString.ToUriComponent();
                await nextMiddleware();
            });
            next(app);
        };
    }

    /// <summary>A cookie store for a TestServer handler, which keeps no cookies itself.</summary>
    private sealed class CookieHandler(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        public CookieContainer Cookies { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var header = Cookies.GetCookieHeader(request.RequestUri!);
            if (!string.IsNullOrEmpty(header))
                request.Headers.Add("Cookie", header);
            var response = await base.SendAsync(request, cancellationToken);
            if (response.Headers.TryGetValues("Set-Cookie", out var values))
            {
                foreach (var value in values)
                    Cookies.SetCookies(request.RequestUri!, value);
            }
            return response;
        }
    }
}

public static class TempFolder
{
    public static string Create()
    {
        var path = Path.Combine(Path.GetTempPath(), "pcs-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }
}

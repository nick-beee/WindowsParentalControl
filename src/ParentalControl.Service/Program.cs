using Microsoft.Extensions.Hosting.WindowsServices;
using ParentalControl.Service.Web;
using ParentalControl.Core.Services;
using ParentalControl.Core.Data;
using ParentalControl.Service;

// require-admin-sign-in, CB1 a: the host starts at once, so the service reports "running" to the Service Control
// Manager before any long work. StartupWorker then runs the data folder step (D9, D14). The other workers wait for its
// gate: no limit work and no database use before the data folder, the database and the log are safe. If the step is
// slow or fails, StartupWorker applies the Enforced Workstation Lock to each session of a user who is not an
// administrator, and it tries again every minute.
DatabaseManager.RequireServiceStep();
var startup = new ServiceStartup();
var logger = startup.Logger;
// Issue #83: the log names the version at each start. The first events stay in memory until the log file exists.
logger.Information("Parental Control {Version} starts (file version {FileVersion})", ParentalControl.Core.AppVersion.DisplayName,
    System.Diagnostics.FileVersionInfo.GetVersionInfo(typeof(ServiceStartup).Assembly.Location).FileVersion);

var builder = Host.CreateApplicationBuilder(args);

// S3: a failed worker (for example the web server) must not stop the others. The usage worker restarts the service
// itself after a fault, because without it no limit is enforced.
builder.Services.Configure<HostOptions>(o => o.BackgroundServiceExceptionBehavior = BackgroundServiceExceptionBehavior.Ignore);

builder.Services.AddSingleton(startup);
builder.Services.AddSingleton(logger);
builder.Services.AddSingleton<TelegramBotService>();
builder.Services.AddSingleton<ParentAlertOutbox>();
builder.Services.AddSingleton<ControlTimeService>();
builder.Services.AddSingleton<SessionLocker>();
builder.Services.AddSingleton<BreakEnforcer>();
builder.Services.AddSingleton<SessionTracker>();
builder.Services.AddSingleton<ParentalControl.Domain.Categories.ForegroundHistory>();
// The launch records of the Session Agents (design D9): the Agent Channel host writes them, and the Session Probe host
// reads them to give the exemptions of the agent only to the agent that the service started (design D5).
builder.Services.AddSingleton<ParentalControl.Domain.Sessions.AgentLaunchRegistry>();
builder.Services.AddSingleton<CategoryBreakEnforcer>();
builder.Services.AddSingleton<CategoryEnforcer>();
builder.Services.AddHostedService<DebugPrivilegeMonitor>();
builder.Services.AddHostedService<StartupWorker>();
builder.Services.AddHostedService<UsageMonitorWorker>();
// session-probe-and-agent-channel: the Session Probe in each session of a Restricted User. The lifetime forwards the
// session, power and shutdown events to it.
builder.Services.AddSingleton<SessionProbeHost>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<SessionProbeHost>());
// session-probe-and-agent-channel D7, D9: the Session Agent of each session and its private Agent Channel.
// request-identity-from-launch D3, D4: the Request Tokens of the Request Window. One store for the Agent Channel (issue)
// and the web server (verify, through the AgentRequests singleton); it reads the launch records of the agents.
builder.Services.AddSingleton(sp => new ParentalControl.Domain.Requests.RequestTokenStore(
    sp.GetRequiredService<ParentalControl.Domain.Sessions.AgentLaunchRegistry>()));
builder.Services.AddSingleton<AgentRequests>();
builder.Services.AddSingleton<AgentChannelHost>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<AgentChannelHost>());
builder.Services.AddHostedService<TelegramWorker>();
// central-policy-server: the live actions of the parent (the local routes and the Server Commands use the same code),
// and the sync worker of Server Mode. In Local Mode the worker only reads server_link every 30 seconds.
builder.Services.AddSingleton<ParentActions>();
builder.Services.AddSingleton<ParentalControl.Service.ServerSync.ServerPolicySync>();
builder.Services.AddSingleton<ParentalControl.Service.ServerSync.IServerCommandRunner, ParentalControl.Service.ServerSync.ServerCommandRunner>();
builder.Services.AddSingleton<ParentalControl.Service.ServerSync.IServerUsageUploader, ParentalControl.Service.ServerSync.ServerUsageUploader>();
builder.Services.AddSingleton(sp => new ParentalControl.Service.ServerSync.ServerTelegramSync(sp.GetRequiredService<Serilog.ILogger>()));
builder.Services.AddSingleton(sp => new ParentalControl.Service.ServerSync.ServerSyncWorker(
    sp.GetRequiredService<ParentalControl.Service.ServerSync.ServerPolicySync>(),
    sp.GetRequiredService<ParentalControl.Service.ServerSync.IServerCommandRunner>(),
    sp.GetRequiredService<ParentalControl.Service.ServerSync.IServerUsageUploader>(),
    sp.GetRequiredService<Serilog.ILogger>(),
    sp.GetRequiredService<ServiceStartup>(),
    telegram: sp.GetRequiredService<ParentalControl.Service.ServerSync.ServerTelegramSync>()));
builder.Services.AddHostedService(sp => sp.GetRequiredService<ParentalControl.Service.ServerSync.ServerSyncWorker>());
builder.Services.AddHostedService<WebServerHost>();
builder.Services.AddHostedService<WebView2RuntimeMonitor>();
if (WindowsServiceHelpers.IsWindowsService())
{
    builder.Services.AddSingleton<IHostLifetime>(sp =>
    {
        var env = sp.GetRequiredService<IHostEnvironment>();
        var appLifetime = sp.GetRequiredService<IHostApplicationLifetime>();
        var loggerFactory = sp.GetRequiredService<ILoggerFactory>();
        var hostOptions = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<HostOptions>>();
        var serviceOptions = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<WindowsServiceLifetimeOptions>>();
        var sessionTracker = sp.GetRequiredService<SessionTracker>();
        var serilogLogger = sp.GetRequiredService<Serilog.ILogger>();

        return new ParentalControlServiceLifetime(
            env, appLifetime, loggerFactory, hostOptions, serviceOptions, sessionTracker, serilogLogger, startup,
            sp.GetRequiredService<SessionProbeHost>());
    });
}

using var host = builder.Build();

// Only connects the Telegram callbacks. TelegramWorker waits for the start gate before it reads a command.
host.Services.GetRequiredService<BreakEnforcer>().AttachTelegram();
host.Services.GetRequiredService<CategoryBreakEnforcer>().AttachTelegram(host.Services.GetRequiredService<TelegramBotService>());

// bedtime-extension (design D2, D5): the today commands of the web admin and the PC bot use the Pending Usage, and a
// change of Breaks Off Today ends a running Break and Category Break at once (the tick checks it again each minute).
{
    var breaks = host.Services.GetRequiredService<BreakEnforcer>();
    var categoryBreaks = host.Services.GetRequiredService<CategoryBreakEnforcer>();
    TodayCommands.AllowanceUsed = (userId, day) => UsageLedger.Shared.AllowanceUsed(userId, day);
    TodayCommands.BreaksOffChanged = userId =>
    {
        if (UserRepository.GetById(userId) is not { IsRestricted: true } user) return;
        breaks.CheckOffToday(user);
        categoryBreaks.CheckOffToday(user);
    };
}

// The session tracker starts the Session Agent through the Agent Channel host. A late attach avoids a cycle of the
// dependencies; StartupWorker reads the sessions only after the start gate.
host.Services.GetRequiredService<AgentChannelHost>().Attach();

// control-clock D1: the Control Time Zone before any worker reads a day key. It needs the registry only, not the database.
host.Services.GetRequiredService<ControlTimeService>().Refresh();

host.Run();
return Environment.ExitCode;

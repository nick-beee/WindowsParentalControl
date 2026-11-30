using System.Diagnostics;
using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;
using ParentalControl.Core;
using ParentalControl.Core.Data;
using ParentalControl.Core.Security;
using ParentalControl.Core.Services;
using ParentalControl.Domain.AdminAccess;
using ParentalControl.Domain.Categories;
using ParentalControl.Service;
using ParentalControl.Service.Web;
using ParentalControl.Tests.Shared;

/// <summary>
/// central-policy-server task 10.3 (spec "The same Admin API as the PC"): the shared cases of
/// <c>tests/shared/AdminApiParity</c> against the policy routes of the PC in Local Mode, with the web server in process.
/// The server tests run the same cases against <c>/api/admin/devices/{deviceId}</c> (AdminApiParityTests).
/// </summary>
static class AdminApiParityChecks
{
    private const string Sid = "S-1-5-21-515151-1-1-1001";
    private static readonly Serilog.ILogger Logger = new Serilog.LoggerConfiguration().CreateLogger();

    public static async Task RunAsync()
    {
        Console.WriteLine("\nTesting the same Admin API on the PC (central-policy-server 10.3)...");
        Debug.Assert(!ServerMode.IsServerMode, "10.3: the parity check needs Local Mode, else each admin route answers 403");

        var kid = UserRepository.Upsert(Sid, "ParityKid", true);
        var settingsBefore = SettingsRepository.GetAll();
        var videoBefore = CategoryRepository.GetLimits()[AppCategory.Video];

        var tracker = new SessionTracker(Logger);
        var telegram = new TelegramBotService(Logger);
        var history = new ForegroundHistory();
        var enforcer = new CategoryEnforcer(tracker, history, telegram, Logger);
        var tokens = new ParentalControl.Domain.Requests.RequestTokenStore(new ParentalControl.Domain.Sessions.AgentLaunchRegistry());
        var locker = new SessionLocker(Logger);
        var breaks = new BreakEnforcer(Logger);
        var requests = new AgentRequests(tracker, enforcer, breaks, locker, telegram, Logger, tokens);
        var host = new WebServerHost(tracker, telegram, Logger, history, enforcer, breaks, sessionLocker: locker, agentRequests: requests);
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        await using var web = builder.Build();
        host.ConfigureApp(web);
        await web.StartAsync();
        var baseUrl = web.Urls.First().TrimEnd('/');
        using var http = new HttpClient(new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false });

        try
        {
            // A fresh sign-in, as the web admin does it.
            var secret = TotpService.GenerateSecret();
            TotpSecret.TryDecode(secret, out var secretKey);
            var now = DateTimeOffset.UtcNow;
            AdminAccessRepository.CompleteSetup(secret, Totp.StepAt(now) - 3, now);
            var login = await http.PostAsync(baseUrl + "/api/admin/login", new StringContent(
                $$"""{"code":"{{Totp.ComputeCode(secretKey, Totp.StepAt(DateTimeOffset.UtcNow))}}"}""", Encoding.UTF8, "application/json"));
            var cookie = login.Headers.TryGetValues("Set-Cookie", out var values)
                ? values.Select(v => v.Split(';')[0]).FirstOrDefault(v => v.StartsWith(AdminAccessService.CookieName + "=", StringComparison.Ordinal))
                : null;
            Debug.Assert((int)login.StatusCode == 302 && cookie is not null, "10.3: the local login should work: " + login.StatusCode);

            // In Local Mode the page has no server address (task 10.2). The build embeds the web admin (scripts/vm-test.sh and
            // CI build web/admin first), so a page without it (503) is a failure here.
            var pageResponse = await http.GetAsync(baseUrl + "/admin");
            var page = await pageResponse.Content.ReadAsStringAsync();
            Debug.Assert((int)pageResponse.StatusCode == 200 && page.Contains("name=\"pc-server-url\" content=\"\"", StringComparison.Ordinal)
                         && !page.Contains("__PC_", StringComparison.Ordinal),
                "10.2: in Local Mode /admin should be the web admin with an empty meta tag pc-server-url: " + pageResponse.StatusCode);

            var variables = new Dictionary<string, string>
            {
                ["userId"] = kid.Id.ToString(CultureInfo.InvariantCulture),
                ["today"] = ControlTime.Current.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["tomorrow"] = ControlTime.Current.Today.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["run"] = Guid.NewGuid().ToString("N")[..8],
            };
            var errors = await AdminApiParity.RunAsync(AdminApiParity.HostPc, async (method, path, body) =>
            {
                using var request = new HttpRequestMessage(new HttpMethod(method), baseUrl + "/api/admin" + path);
                request.Headers.Add("Cookie", cookie);
                if (body is not null)
                    request.Content = new StringContent(body, Encoding.UTF8, "application/json");
                using var response = await http.SendAsync(request);
                return new ParityAnswer((int)response.StatusCode, await response.Content.ReadAsStringAsync());
            }, variables);

            foreach (var error in errors)
                Console.WriteLine("   parity: " + error);
            Debug.Assert(errors.Count == 0, "10.3: the PC routes should fit the shared cases:\n" + string.Join("\n", errors));
            Debug.Assert(AdminApiParity.LoadCases().Count >= 38, "10.3: the shared cases should be loaded");
        }
        finally
        {
            await web.StopAsync();
            CategoryRepository.SetLimit(AppCategory.Video, videoBefore);
            SettingsRepository.SetMany(settingsBefore.Where(kv => kv.Key is
                SettingsRepository.KeyMsgCategoryWarn or SettingsRepository.KeyTelegramNotifySignIn or SettingsRepository.KeyTelegramNotifySignOut
                or SettingsRepository.KeyTelegramNotifyAdminLogon or SettingsRepository.KeyTelegramNotifyBreak or SettingsRepository.KeyNotifyBlockedTelegram
                or SettingsRepository.KeyProbeLocksEnforced or SettingsRepository.KeyPromptResponsePresets));
            ScheduleRepository.DeleteForUser(kid.Id);
            LimitRepository.Delete(kid.Id);
            UserRepository.DeleteBySid(Sid);
        }
        Console.WriteLine("✅ The same Admin API on the PC Passed.");
    }
}

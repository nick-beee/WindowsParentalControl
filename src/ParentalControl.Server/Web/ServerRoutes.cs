using System.Text.Json;
using ParentalControl.Domain.AdminAccess;
using ParentalControl.Domain.PolicySync;
using ParentalControl.Server.Admin;

namespace ParentalControl.Server.Web;

/// <summary>
/// The route groups of the server. Add a new route to its group, so the gate of the group applies:
/// <list type="bullet">
/// <item><see cref="Admin"/>: <c>/api/admin</c>, needs an Admin Session (<see cref="AdminGate"/>).</item>
/// <item><see cref="AdminDevice"/>: <c>/api/admin/devices/{deviceId}</c>, the policy routes of one device with the
/// request and response shapes of the PC routes (design D16, task 4.1).</item>
/// <item><see cref="Device"/>: <c>/api/device</c>, each route needs the device signature (<see cref="DeviceAuthFilter"/>).</item>
/// <item><see cref="Pair"/>: <c>/api/pair</c>. <c>POST /api/pair</c> is not signed (the Pairing Code authorizes it);
/// <c>DELETE /api/pair/{deviceId}</c> must call <see cref="DeviceAuthExtensions.RequireDeviceSignature"/>.</item>
/// </list>
/// </summary>
public sealed record ServerRouteGroups(RouteGroupBuilder Admin, RouteGroupBuilder AdminDevice, RouteGroupBuilder Device, RouteGroupBuilder Pair);

/// <summary>The routes of tasks 2 and 3: the page, the setup, the login, the logout and the health check.</summary>
public static class ServerRoutes
{
    public const string AdminPage = "/admin";
    public const string SetupPrefix = "/api/setup";
    public const string SetupStart = SetupPrefix + "/start";
    public const string SetupComplete = SetupPrefix + "/complete";
    public const string Login = "/api/admin/login";
    public const string Logout = "/api/admin/logout";
    public const string Session = "/api/admin/session";
    public const string Health = "/api/health";

    public static ServerRouteGroups Map(WebApplication app)
    {
        app.MapGet("/", () => Results.Redirect(AdminPage));
        app.MapGet(Health, () => Results.Json(new { status = "ok" }));

        // The page selects its view per request: the setup before the sign-in exists, else the login or the app.
        app.MapGet(AdminPage, (HttpContext ctx, ServerAdminAccess access, ServerAdminSpa spa) =>
        {
            if (!access.IsSetUp)
                return spa.Page(ctx, AdminPageContract.ViewSetup);
            if (!access.IsSessionValid(ctx.Request.Cookies[ServerAdminAccess.CookieName]))
                return spa.Page(ctx, AdminPageContract.ViewLogin);
            return spa.Page(ctx, AdminPageContract.ViewApp);
        });
        app.MapGet(AdminPage + "/assets/{file}", (HttpContext ctx, string file, ServerAdminSpa spa) => spa.Asset(ctx, file));

        MapSetup(app);
        MapSignIn(app);

        var admin = app.MapGroup("/api/admin");
        admin.MapGet("/session", () => Results.Json(new { signedIn = true, host = AdminPageContract.HostServer }));
        var adminDevice = admin.MapGroup("/devices/{deviceId}");
        var device = app.MapGroup("/api/device").RequireDeviceSignature();
        var pair = app.MapGroup(DeviceRoutes.Pair);
        return new ServerRouteGroups(admin, adminDevice, device, pair);
    }

    private static void MapSetup(WebApplication app)
    {
        // Step 1: the Setup Token gives a new secret, as the QR code and as text (spec "Admin setup with a one-time
        // Setup Token"). The secret is saved only after step 2.
        app.MapPost(SetupStart, async (HttpContext ctx, ServerAdminAccess access) =>
        {
            var body = await ReadJsonFieldsAsync(ctx, "token");
            var result = access.StartSetup(body.GetValueOrDefault("token"));
            if (result.Outcome != SetupOutcome.Success)
                return SetupRefusal(result.Outcome);
            var uri = Totp.OtpauthUri(ServerAdminAccess.TotpIssuer, ServerAdminAccess.TotpAccount, result.Secret!);
            return Results.Json(new
            {
                secret = result.Secret,
                otpauthUri = uri,
                qrCode = "data:image/png;base64," + Convert.ToBase64String(QrCode.Png(uri)),
            });
        });

        // Step 2: the token again and a valid code of the new secret. Success saves the secret, uses up the token and
        // signs the parent in.
        app.MapPost(SetupComplete, async (HttpContext ctx, ServerAdminAccess access) =>
        {
            var body = await ReadJsonFieldsAsync(ctx, "token", "code");
            var result = access.CompleteSetup(body.GetValueOrDefault("token"), body.GetValueOrDefault("code"),
                ServerAdminAccess.SourceOf(ctx.Connection.RemoteIpAddress));
            if (result.Outcome != SetupOutcome.Success)
                return SetupRefusal(result.Outcome);
            AppendSessionCookie(ctx, result.SessionToken!);
            return Results.Json(new { success = true });
        });
    }

    private static void MapSignIn(WebApplication app)
    {
        // The same contract as the PC route: a redirect to /admin on success, else 401 or 429 with
        // { error, message, blockedUntil } (web/admin/src/api/client.ts).
        app.MapPost(Login, async (HttpContext ctx, ServerAdminAccess access) =>
        {
            var body = await ReadJsonFieldsAsync(ctx, "code");
            var result = access.TryLogin(body.GetValueOrDefault("code"), ServerAdminAccess.SourceOf(ctx.Connection.RemoteIpAddress));
            switch (result.Outcome)
            {
                case ServerLoginOutcome.Success:
                    AppendSessionCookie(ctx, result.Token!);
                    return Results.Redirect(AdminPage);
                case ServerLoginOutcome.NotSetUp:
                    return LoginRefusal(StatusCodes.Status401Unauthorized, "notSetUp", ServerTexts.NotSetUp);
                case ServerLoginOutcome.Blocked:
                    var until = TimeZoneInfo.ConvertTime(result.Limit!.BlockedUntilUtc ?? DateTimeOffset.UtcNow, TimeZoneInfo.Local).DateTime;
                    return LoginRefusal(StatusCodes.Status429TooManyRequests, "blocked", AdminAccessTexts.Blocked(result.Limit.Scope, until),
                        AdminAccessTexts.FormatTime(until));
                default:
                    return LoginRefusal(StatusCodes.Status401Unauthorized, "invalid", AdminAccessTexts.InvalidCode);
            }
        });

        // Logout is a POST (a GET gets 405). The gate has checked the Origin.
        app.MapPost(Logout, (HttpContext ctx, ServerAdminAccess access) =>
        {
            access.Logout(ctx.Request.Cookies[ServerAdminAccess.CookieName]);
            ctx.Response.Cookies.Delete(ServerAdminAccess.CookieName, SessionCookieOptions());
            return Results.Redirect(AdminPage);
        });
    }

    /// <summary>A session cookie (no Expires): Secure, HttpOnly, SameSite=Strict. The server ends the session after 12 hours.</summary>
    private static void AppendSessionCookie(HttpContext ctx, string token) =>
        ctx.Response.Cookies.Append(ServerAdminAccess.CookieName, token, SessionCookieOptions());

    private static CookieOptions SessionCookieOptions() => new()
    {
        Secure = true,
        HttpOnly = true,
        SameSite = SameSiteMode.Strict,
        Path = "/",
    };

    private static IResult LoginRefusal(int statusCode, string error, string message, string? blockedUntil = null) =>
        Results.Json(new { error, message, blockedUntil }, statusCode: statusCode);

    private static IResult SetupRefusal(SetupOutcome outcome) => outcome switch
    {
        SetupOutcome.AlreadySetUp => Results.Json(new { error = "alreadySetUp", message = ServerTexts.AlreadySetUp }, statusCode: StatusCodes.Status409Conflict),
        SetupOutcome.NoPendingSecret => Results.Json(new { error = "restart", message = ServerTexts.SetupRestart }, statusCode: StatusCodes.Status409Conflict),
        SetupOutcome.InvalidCode => Results.Json(new { error = "invalidCode", message = AdminAccessTexts.InvalidCode }, statusCode: StatusCodes.Status401Unauthorized),
        _ => Results.Json(new { error = "invalidToken", message = ServerTexts.InvalidSetupToken }, statusCode: StatusCodes.Status401Unauthorized),
    };

    /// <summary>Reads string fields of a JSON object body. A body that is not a JSON object gives no fields.</summary>
    private static async Task<Dictionary<string, string>> ReadJsonFieldsAsync(HttpContext ctx, params string[] names)
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            using var doc = await JsonDocument.ParseAsync(ctx.Request.Body, cancellationToken: ctx.RequestAborted);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return fields;
            foreach (var name in names)
            {
                if (doc.RootElement.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String)
                    fields[name] = value.GetString()!;
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or BadHttpRequestException)
        {
        }
        return fields;
    }
}

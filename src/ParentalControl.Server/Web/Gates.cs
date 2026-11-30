using System.Net;
using Microsoft.AspNetCore.HttpOverrides;
using IPNetwork = System.Net.IPNetwork;
using ParentalControl.Domain.AdminAccess;
using ParentalControl.Server.Admin;
using ParentalControl.Server.Data;
using ParentalControl.Server.Devices;
using ParentalControl.Server.Hosting;
using Microsoft.AspNetCore.Http.Features;
using ParentalControl.Domain.PolicySync;

namespace ParentalControl.Server.Web;

/// <summary>
/// The rule "HTTPS only" (spec "HTTPS only", design D15). It is the first step of the pipeline and reads the raw
/// connection, before the forwarded-headers step changes the client address. A plain HTTP request passes only if
/// <c>PCS_TRUSTED_PROXY</c> is set and the TCP peer is in that network; each other plain HTTP request gets 403 and no
/// web admin and no API. Without a trusted proxy the server has no HTTP port at all (<see cref="ServerApp"/>).
/// </summary>
public static class HttpsOnlyGate
{
    public static bool Allows(HttpContext ctx, IPNetwork? trustedProxy)
    {
        if (ctx.Request.IsHttps)
            return true;
        return IsTrustedProxy(ctx.Connection.RemoteIpAddress, trustedProxy);
    }

    public static bool IsTrustedProxy(IPAddress? remote, IPNetwork? trustedProxy) =>
        remote is not null && trustedProxy is { } network && network.Contains(LoginSource.Canonical(remote));

    public static IApplicationBuilder UseHttpsOnlyGate(this IApplicationBuilder app, ServerOptions options)
    {
        app.Use(async (ctx, next) =>
        {
            if (Allows(ctx, options.TrustedProxy))
            {
                await next();
                return;
            }
            ctx.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(HttpsOnlyGate))
                .LogWarning("Plain HTTP request from {Remote} refused (not the trusted proxy)", ctx.Connection.RemoteIpAddress);
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            ctx.Response.ContentType = "text/plain; charset=utf-8";
            await ctx.Response.WriteAsync(ServerTexts.HttpsOnly);
        });

        // The client address comes from X-Forwarded-For only if the TCP peer is the trusted proxy, and only its last
        // entry counts. The defaults (loopback is a known proxy) are cleared first.
        if (options.TrustedProxy is { } proxy)
        {
            var forwarded = new ForwardedHeadersOptions
            {
                ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedHost,
                ForwardLimit = 1,
            };
            forwarded.KnownProxies.Clear();
            forwarded.KnownIPNetworks.Clear();
            forwarded.KnownIPNetworks.Add(proxy);
            app.UseForwardedHeaders(forwarded);
        }
        return app;
    }
}

/// <summary>
/// The admin gate of the server (spec "Admin routes need an Admin Session"). It runs after routing and before the
/// endpoints, as <c>AdminGateAsync</c> on the PC. <see cref="AdminRoutePolicy"/> classifies the request (deny by
/// default: each path below <c>/api/admin/</c> needs an Admin Session, also a path without an endpoint). The setup
/// routes below <c>/api/setup/</c> need no session, but get the same Origin check as the login.
/// </summary>
public static class AdminGate
{
    /// <summary>The browser sees the server only over HTTPS, also behind the TLS proxy.</summary>
    public const string Scheme = "https";

    public static AdminRouteClass Classify(HttpContext ctx)
    {
        var template = (ctx.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText;
        var routeClass = AdminRoutePolicy.Classify(ctx.Request.Path.Value, template);
        if (routeClass == AdminRouteClass.Open && IsSetupPath(ctx.Request.Path))
            return AdminRouteClass.Login;
        return routeClass;
    }

    public static bool IsSetupPath(PathString path) => path.StartsWithSegments(ServerRoutes.SetupPrefix, StringComparison.OrdinalIgnoreCase);

    public static IApplicationBuilder UseAdminGate(this IApplicationBuilder app) => app.Use(async (ctx, next) =>
    {
        var routeClass = Classify(ctx);
        if (routeClass == AdminRouteClass.Open)
        {
            await next();
            return;
        }

        var access = ctx.RequestServices.GetRequiredService<ServerAdminAccess>();
        var sessionValid = routeClass == AdminRouteClass.Admin
                           && access.IsSessionValid(ctx.Request.Cookies[ServerAdminAccess.CookieName]);
        var origin = ctx.Request.Headers.Origin.ToString();
        switch (AdminRoutePolicy.Decide(routeClass, ctx.Request.Method, origin, Scheme, ctx.Request.Host.Value, sessionValid))
        {
            case AdminGateResult.Forbidden:
                ctx.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(AdminGate))
                    .LogWarning("Admin gate refused {Method} {Path} from origin {Origin}", ctx.Request.Method, ctx.Request.Path.Value, origin);
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            case AdminGateResult.Unauthorized:
                ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            default:
                await next();
                return;
        }
    });
}

/// <summary>
/// The gate of the signed device routes (spec "Each device request is signed", design D5): each route in
/// <see cref="ServerRouteGroups.Device"/> and each route with <see cref="DeviceAuthExtensions.RequireDeviceSignature"/>.
/// The steps:
/// <list type="number">
/// <item>Parse the header with <see cref="DeviceAuthorization.TryParse"/> (401 if it is missing or not valid).</item>
/// <item>Find the device (401 if unknown, 410 if removed).</item>
/// <item>Read the body into memory (at most <see cref="MaxBodyBytes"/>, else 413).</item>
/// <item>Check the signature over <c>IHttpRequestFeature.RawTarget</c>, the time and the nonce with
/// <see cref="DeviceRequestVerifier.Verify"/> and <see cref="SqliteNonceStore"/> (401 for each refusal).</item>
/// <item>Record the contact and put the device and the body into <see cref="HttpContext.Items"/>.</item>
/// </list>
/// Minimal APIs bind the handler parameters before the endpoint filters run, so a signed handler never binds the body:
/// it reads <see cref="Body"/> and parses it with <c>PolicyJson</c>.
/// </summary>
public sealed class DeviceAuthFilter : IEndpointFilter
{
    /// <summary>The key in <see cref="HttpContext.Items"/> for the <see cref="DeviceRow"/> of a verified request.</summary>
    public const string DeviceKey = "pcs.device";

    /// <summary>The key in <see cref="HttpContext.Items"/> for the body bytes of a verified request.</summary>
    public const string BodyKey = "pcs.body";

    /// <summary>The largest body of a device request: a usage upload of several days with each App Activity row.</summary>
    public const int MaxBodyBytes = 4 * 1024 * 1024;

    /// <summary>The verified device of the request. Only a handler behind this filter calls it.</summary>
    public static DeviceRow Device(HttpContext ctx) => (DeviceRow)ctx.Items[DeviceKey]!;

    /// <summary>The body bytes of the verified request.</summary>
    public static byte[] Body(HttpContext ctx) => (byte[])ctx.Items[BodyKey]!;

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var ctx = context.HttpContext;
        var services = ctx.RequestServices;
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(DeviceAuthFilter));
        var database = services.GetRequiredService<ServerDatabase>();
        var time = services.GetRequiredService<TimeProvider>();

        if (!DeviceAuthorization.TryParse(ctx.Request.Headers[DeviceRoutes.AuthorizationHeader].ToString(), out var authorization))
            return Refuse("unsigned", ServerTexts.DeviceAuthMissing);

        var device = database.Read(db => DeviceRepository.Get(db, authorization!.DeviceId));
        if (device is null)
        {
            logger.LogWarning("Device request for the unknown Device ID {DeviceId} refused", authorization!.DeviceId);
            return Refuse("unknownDevice", ServerTexts.DeviceAuthInvalid);
        }
        if (device.IsRemoved)
            return Results.Json(new { error = "removed", message = ServerTexts.DeviceRemoved }, statusCode: DeviceRoutes.RemovedStatus);

        var body = await ReadLimitedBodyAsync(ctx);
        if (body is null)
            return Results.Json(new { error = "tooLarge", message = ServerTexts.DeviceBodyTooLarge }, statusCode: StatusCodes.Status413PayloadTooLarge);

        var target = ctx.Features.Get<IHttpRequestFeature>()?.RawTarget;
        if (string.IsNullOrEmpty(target))
            return Refuse("noTarget", ServerTexts.DeviceAuthInvalid);

        var now = time.GetUtcNow();
        var verdict = DeviceRequestVerifier.Verify(authorization!, device.PublicKey, ctx.Request.Method, target, body, now,
            services.GetRequiredService<SqliteNonceStore>());
        if (verdict != DeviceRequestVerdict.Valid)
        {
            logger.LogWarning("Device request {Method} {Target} of {DeviceId} refused: {Verdict}", ctx.Request.Method, target,
                device.DeviceId, verdict);
            return Refuse(verdict switch
            {
                DeviceRequestVerdict.TimeOutOfRange => "time",
                DeviceRequestVerdict.ReplayedNonce => "replayed",
                _ => "signature",
            }, ServerTexts.DeviceAuthInvalid);
        }

        // The "Cancel" of a Pairing (DELETE /api/pair/{id}) is not a confirmation of the fingerprint.
        var confirms = !ctx.Request.Path.StartsWithSegments(DeviceRoutes.Pair, StringComparison.OrdinalIgnoreCase);
        database.Write(db => DeviceRepository.RecordContact(db, device.DeviceId, now, confirms));
        ctx.Items[DeviceKey] = device;
        ctx.Items[BodyKey] = body;
        return await next(context);

        static IResult Refuse(string error, string message) =>
            Results.Json(new { error, message }, statusCode: StatusCodes.Status401Unauthorized);
    }

    /// <summary>
    /// Reads the body with the limit <see cref="MaxBodyBytes"/>: the limit of the host for this request (Kestrel) and
    /// the count of the read. Returns null for a larger body.
    /// </summary>
    public static async Task<byte[]?> ReadLimitedBodyAsync(HttpContext ctx)
    {
        if (ctx.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
            limit.MaxRequestBodySize = MaxBodyBytes;
        try
        {
            return await ReadBodyAsync(ctx.Request, ctx.RequestAborted);
        }
        catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return null;
        }
    }

    /// <summary>
    /// Reads the whole body in chunks, or returns null as soon as it is larger than <see cref="MaxBodyBytes"/>. So a
    /// chunked body without a length never fills the memory.
    /// </summary>
    private static async Task<byte[]?> ReadBodyAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        if (request.ContentLength > MaxBodyBytes)
            return null;
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int read;
        while ((read = await request.Body.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > MaxBodyBytes)
                return null;
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }
}

public static class DeviceAuthExtensions
{
    /// <summary>Puts the device signature check (<see cref="DeviceAuthFilter"/>) in front of one endpoint or group.</summary>
    public static TBuilder RequireDeviceSignature<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter(new DeviceAuthFilter());
}

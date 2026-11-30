using System.Net;
using Microsoft.AspNetCore.HttpOverrides;
using IPNetwork = System.Net.IPNetwork;
using ParentalControl.Domain.AdminAccess;
using ParentalControl.Server.Admin;
using ParentalControl.Server.Hosting;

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
/// This change (tasks 2 and 3) has no device route yet, so the gate refuses each request (fail closed).
/// </summary>
/// <remarks>
/// Task 4.3 replaces <see cref="InvokeAsync"/> with the real check: parse the header with
/// <c>DeviceAuthorization.TryParse</c>, find the device in <c>devices</c> (410 if <c>removed_at_utc</c> is set), buffer
/// the body (<c>Request.EnableBuffering</c>), take the path and query from <c>IHttpRequestFeature.RawTarget</c>, and call
/// <c>DeviceRequestVerifier.Verify</c> with an <c>IRequestNonceStore</c> over <c>seen_nonces</c>. Then put the device
/// into <c>HttpContext.Items[DeviceKey]</c> for the handler.
/// </remarks>
public sealed class DeviceAuthFilter : IEndpointFilter
{
    /// <summary>The key in <see cref="HttpContext.Items"/> for the Device ID of a verified request.</summary>
    public const string DeviceKey = "pcs.device";

    public ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next) =>
        ValueTask.FromResult<object?>(Results.Json(new { error = ServerTexts.DeviceAuthMissing }, statusCode: StatusCodes.Status401Unauthorized));
}

public static class DeviceAuthExtensions
{
    /// <summary>Puts the device signature check (<see cref="DeviceAuthFilter"/>) in front of one endpoint or group.</summary>
    public static TBuilder RequireDeviceSignature<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter(new DeviceAuthFilter());
}

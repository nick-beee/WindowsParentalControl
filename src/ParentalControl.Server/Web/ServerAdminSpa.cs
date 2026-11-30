using System.Collections.Frozen;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.StaticFiles;
using ParentalControl.Domain.AdminAccess;
using ParentalControl.Server.Hosting;

namespace ParentalControl.Server.Web;

/// <summary>
/// Serves the web admin (web/admin, ADR 0009) at <c>/admin</c> as the service on the PC does (<c>AdminSpa.cs</c>), with
/// the same CSP and the meta tags of <see cref="AdminPageContract"/>; <c>pc-admin-host</c> is <c>server</c> (design
/// D16). The server reads the build from <see cref="ServerOptions.SpaDir"/> one time at its start. Only an exact name
/// of that build matches a request; no request path reaches the file system.
/// </summary>
public sealed class ServerAdminSpa
{
    private static readonly FileExtensionContentTypeProvider ContentTypes = new();
    private readonly FrozenDictionary<string, byte[]> _files;
    private readonly string _version;

    public ServerAdminSpa(ServerOptions options, ILogger<ServerAdminSpa> logger)
    {
        _files = LoadFiles(options.SpaDir);
        _version = ServerVersion.DisplayName;
        if (!_files.ContainsKey("index.html"))
            logger.LogWarning("The web admin is missing: {Dir} has no index.html", options.SpaDir);
    }

    public bool HasPage => _files.ContainsKey("index.html");

    /// <summary>The page for one of the views, with the CSP. 503 if the build is missing.</summary>
    public IResult Page(HttpContext ctx, string view)
    {
        if (view is not (AdminPageContract.ViewSetup or AdminPageContract.ViewLogin or AdminPageContract.ViewApp))
            throw new ArgumentOutOfRangeException(nameof(view), view, "Unknown view of the admin page.");
        if (!_files.TryGetValue("index.html", out var template))
            return Results.Text("The web admin is not part of this image (web/admin/dist is missing).", "text/plain; charset=utf-8",
                statusCode: StatusCodes.Status503ServiceUnavailable);

        SetSecurityHeaders(ctx.Response);
        // The page depends on the session: no cache, so a logout or a login always gets a fresh view.
        ctx.Response.Headers.CacheControl = "no-store";
        // The values are fixed strings of this server, not request data.
        var html = Encoding.UTF8.GetString(template)
            .Replace(AdminPageContract.ViewPlaceholder, view, StringComparison.Ordinal)
            .Replace(AdminPageContract.HostPlaceholder, AdminPageContract.HostServer, StringComparison.Ordinal)
            .Replace(AdminPageContract.VersionPlaceholder, WebUtility.HtmlEncode(_version), StringComparison.Ordinal)
            // The server address is only for the view "managed" of a PC in Server Mode.
            .Replace(AdminPageContract.ServerUrlPlaceholder, string.Empty, StringComparison.Ordinal);
        return Results.Content(html, "text/html; charset=utf-8");
    }

    /// <summary>A file of /admin/assets/.</summary>
    public IResult Asset(HttpContext ctx, string file)
    {
        if (!_files.TryGetValue("assets/" + file, out var bytes))
            return Results.NotFound();

        SetSecurityHeaders(ctx.Response);
        // Vite puts a content hash into each asset name, so a file never changes under its name.
        ctx.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        return Results.Bytes(bytes, ContentTypeOf(file), entityTag: new Microsoft.Net.Http.Headers.EntityTagHeaderValue(ETagOf(bytes)));
    }

    public static void SetSecurityHeaders(HttpResponse response)
    {
        response.Headers.ContentSecurityPolicy = AdminPageContract.ContentSecurityPolicy;
        response.Headers.XContentTypeOptions = "nosniff";
        response.Headers["Referrer-Policy"] = "no-referrer";
    }

    private static string ContentTypeOf(string file) =>
        !ContentTypes.TryGetContentType(file, out var type) ? "application/octet-stream"
        : type.StartsWith("text/", StringComparison.Ordinal) ? type + "; charset=utf-8"
        : type;

    private static string ETagOf(byte[] bytes) => "\"" + Convert.ToHexString(SHA256.HashData(bytes))[..16] + "\"";

    private static FrozenDictionary<string, byte[]> LoadFiles(string root)
    {
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        if (Directory.Exists(root))
        {
            foreach (var path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                var name = Path.GetRelativePath(root, path).Replace('\\', '/');
                files[name] = File.ReadAllBytes(path);
            }
        }
        return files.ToFrozenDictionary(StringComparer.Ordinal);
    }
}

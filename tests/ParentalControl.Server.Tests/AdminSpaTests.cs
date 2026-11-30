using System.Net;
using System.Text.RegularExpressions;
using ParentalControl.Domain.AdminAccess;
using ParentalControl.Server.Hosting;
using ParentalControl.Server.Web;

namespace ParentalControl.Server.Tests;

/// <summary>Task 2.4: the server serves the web admin at /admin as the PC does (design D16).</summary>
public class AdminSpaTests
{
    [Fact]
    public async Task The_page_has_the_CSP_of_the_PC_and_the_server_meta_tags()
    {
        await using var server = await ServerFixture.StartAsync();
        using var client = server.Client();

        var response = await client.GetAsync(ServerRoutes.AdminPage);
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(AdminPageContract.ContentSecurityPolicy, response.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.Contains("<meta name=\"pc-admin-host\" content=\"server\" />", html);
        Assert.Contains($"<meta name=\"pc-version\" content=\"{ServerVersion.DisplayName}\" />", html);
        Assert.DoesNotContain("__PC_", html);
    }

    [Fact]
    public void The_CSP_is_the_one_of_the_PC_service_and_of_vite_preview()
    {
        // The PC service uses AdminPageContract too (AdminSpa.cs); vite.config.ts has a copy for `vite preview`.
        var root = RepoRoot();
        var service = File.ReadAllText(Path.Combine(root, "src/ParentalControl.Service/Web/AdminSpa.cs"));
        Assert.Contains("ContentSecurityPolicy = AdminPageContract.ContentSecurityPolicy", service);
        var vite = File.ReadAllText(Path.Combine(root, "web/admin/vite.config.ts"));
        var viteCsp = string.Concat(Regex.Matches(
            Regex.Match(vite, @"contentSecurityPolicy\s*=\s*(?<parts>(""[^""]*""\s*\+?\s*)+)\n").Groups["parts"].Value,
            "\"([^\"]*)\"").Select(m => m.Groups[1].Value));
        Assert.Equal(AdminPageContract.ContentSecurityPolicy, viteCsp);
    }

    [Fact]
    public async Task An_asset_is_served_by_its_exact_name_only()
    {
        await using var server = await ServerFixture.StartAsync();
        using var client = server.Client();

        var asset = await client.GetAsync("/admin/assets/index-abc.js");
        Assert.Equal(HttpStatusCode.OK, asset.StatusCode);
        Assert.Equal("public, max-age=31536000, immutable", asset.Headers.CacheControl?.ToString());
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/admin/assets/missing.js")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/admin/assets/..%2Findex.html")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/admin/index.html")).StatusCode);
    }

    [Fact]
    public async Task Without_the_build_the_page_answers_503()
    {
        await using var server = await ServerFixture.StartAsync(new() { [ServerOptions.SpaDirKey] = Path.Combine(TempFolder.Create(), "none") });
        using var client = server.Client();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync(ServerRoutes.AdminPage)).StatusCode);
    }

    [Fact]
    public async Task The_root_goes_to_the_web_admin()
    {
        await using var server = await ServerFixture.StartAsync();
        using var client = server.Client();

        var response = await client.GetAsync("/");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(ServerRoutes.AdminPage, response.Headers.Location?.OriginalString);
    }

    /// <summary>
    /// The setup view shows the text of the server first; de.ts has copies for an answer without a text. Each copy must
    /// equal its constant in ServerTexts.
    /// </summary>
    [Theory]
    [InlineData("serverSetupTokenInvalid", ServerTexts.InvalidSetupToken)]
    [InlineData("serverSetupAlreadyDone", ServerTexts.AlreadySetUp)]
    [InlineData("serverSetupRestart", ServerTexts.SetupRestart)]
    public void The_setup_texts_of_the_web_admin_are_copies_of_ServerTexts(string key, string expected)
    {
        var de = File.ReadAllText(Path.Combine(RepoRoot(), "web/admin/src/i18n/de.ts"));
        var match = Regex.Match(de, $@"\b{key}:\s*'(?<text>[^']*)'");
        Assert.True(match.Success, $"de.ts has no text {key}");
        Assert.Equal(expected, match.Groups["text"].Value);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "ParentalControl.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("The repository root is not found.");
    }
}

using System.Net;
using ParentalControl.Server.Hosting;
using ParentalControl.Server.Web;

namespace ParentalControl.Server.Tests;

/// <summary>Task 2.3, spec "HTTPS only": plain HTTP only from the trusted proxy, and the client address only from it.</summary>
public class HttpsOnlyTests
{
    private const string Proxy = "10.0.0.5";

    [Theory]
    [InlineData("/admin")]
    [InlineData("/api/health")]
    [InlineData("/admin/assets/index-abc.js")]
    public async Task Plain_HTTP_without_a_trusted_proxy_gets_no_web_admin(string path)
    {
        await using var server = await ServerFixture.StartAsync();
        using var client = server.Client("http://pcs.lan");

        var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(ServerTexts.HttpsOnly, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Plain_HTTP_from_a_source_that_is_not_the_proxy_is_refused()
    {
        await using var server = await ServerFixture.StartAsync(new() { [ServerOptions.TrustedProxyKey] = Proxy });
        using var client = server.Client("http://pcs.lan", remoteIp: "10.0.0.6");

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/admin")).StatusCode);
        var login = await client.PostAsync(ServerRoutes.Login, ServerFixture.Json(new { code = "123456" }));
        Assert.Equal(HttpStatusCode.Forbidden, login.StatusCode);
        Assert.Equal(0, server.Database.Read(db => db.ScalarLong("SELECT COUNT(*) FROM admin_login_failures")));
    }

    [Fact]
    public async Task Plain_HTTP_from_the_proxy_is_served()
    {
        await using var server = await ServerFixture.StartAsync(new() { [ServerOptions.TrustedProxyKey] = "10.0.0.0/24" });
        using var client = server.Client("http://pcs.lan", remoteIp: Proxy);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/admin")).StatusCode);
    }

    [Fact]
    public async Task Behind_the_proxy_the_client_address_comes_from_X_Forwarded_For()
    {
        await using var server = await ServerFixture.StartAsync(new() { [ServerOptions.TrustedProxyKey] = Proxy });
        using (var setup = server.Client())
            await server.SetUpAsync(setup);
        using var client = server.Client("http://pcs.lan", remoteIp: Proxy);

        for (var i = 0; i < 10; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAs(client, "192.168.1.50", "000000")).StatusCode);

        Assert.Equal(HttpStatusCode.TooManyRequests, (await LoginAs(client, "192.168.1.50", server.CurrentCode())).StatusCode);
        // Another client behind the same proxy is not blocked.
        Assert.Equal(HttpStatusCode.Redirect, (await LoginAs(client, "192.168.1.51", server.CurrentCode())).StatusCode);
        var sources = server.Database.Read(db => db.Query("SELECT DISTINCT source FROM admin_login_failures", r => r.GetString(0)));
        Assert.Equal(["192.168.1.50"], sources);
    }

    [Fact]
    public async Task X_Forwarded_For_from_another_source_is_ignored()
    {
        await using var server = await ServerFixture.StartAsync(new() { [ServerOptions.TrustedProxyKey] = Proxy });
        using (var setup = server.Client())
            await server.SetUpAsync(setup);
        using var client = server.Client(remoteIp: "192.168.1.77");

        // A client that rotates X-Forwarded-For stays one source: its TCP address.
        for (var i = 0; i < 10; i++)
            await LoginAs(client, $"172.16.0.{i}", "000000");

        Assert.Equal(HttpStatusCode.TooManyRequests, (await LoginAs(client, "172.16.0.99", server.CurrentCode())).StatusCode);
        var sources = server.Database.Read(db => db.Query("SELECT DISTINCT source FROM admin_login_failures", r => r.GetString(0)));
        Assert.Equal(["192.168.1.77"], sources);
    }

    [Fact]
    public async Task An_IPv4_mapped_proxy_address_is_the_proxy_and_the_client_comes_from_X_Forwarded_For()
    {
        // Kestrel on a dual-mode socket gives an IPv4 peer as ::ffff:a.b.c.d.
        await using var server = await ServerFixture.StartAsync(new() { [ServerOptions.TrustedProxyKey] = Proxy });
        using (var setup = server.Client())
            await server.SetUpAsync(setup);
        using var client = server.Client("http://pcs.lan", remoteIp: "::ffff:" + Proxy);

        var response = await LoginAs(client, "192.168.1.50", "000000");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var sources = server.Database.Read(db => db.Query("SELECT DISTINCT source FROM admin_login_failures", r => r.GetString(0)));
        Assert.Equal(["192.168.1.50"], sources);
    }

    [Theory]
    [InlineData("0.0.0.0/0")]
    [InlineData("::/0")]
    public void A_proxy_network_of_each_address_stops_the_start(string value)
    {
        var error = Assert.Throws<InvalidOperationException>(() => ServerOptions.ProxyNetwork(value));
        Assert.Contains("/0", error.Message);
    }

    [Theory]
    [InlineData("10.0.0.0/8", true)]
    [InlineData("10.0.0.0/15", true)]
    [InlineData("10.0.0.0/16", false)]
    [InlineData("10.0.0.5", false)]
    [InlineData("fd00::/8", false)]
    public void A_wide_IPv4_proxy_network_is_marked_for_a_warning(string value, bool wide)
    {
        var options = new ServerOptions { DataDir = "/data", SpaDir = "/spa", TrustedProxy = ServerOptions.ProxyNetwork(value) };
        Assert.Equal(wide, options.TrustedProxyIsWide);
    }

    private static Task<HttpResponseMessage> LoginAs(HttpClient client, string forwardedFor, string code)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, ServerRoutes.Login) { Content = ServerFixture.Json(new { code }) };
        request.Headers.Add("X-Forwarded-For", forwardedFor);
        return client.SendAsync(request);
    }
}

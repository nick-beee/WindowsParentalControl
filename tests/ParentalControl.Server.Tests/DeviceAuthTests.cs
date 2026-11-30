using System.Net;
using ParentalControl.Domain.PolicySync;

namespace ParentalControl.Server.Tests;

/// <summary>Task 4.3, spec "Each device request is signed" (design D5).</summary>
public class DeviceAuthTests
{
    [Fact]
    public async Task A_signed_poll_passes_the_gate_and_the_answer_has_a_Date_header()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);

        var response = await pc.PollAsync(0);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(server.Time.GetUtcNow(), response.Headers.Date);
    }

    [Fact]
    public async Task A_replayed_request_is_refused()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);
        var first = pc.Signed(HttpMethod.Get, DeviceRoutes.PollAfter(0));
        var header = first.Headers.GetValues(DeviceRoutes.AuthorizationHeader).Single();

        Assert.Equal(HttpStatusCode.OK, (await pc.Client.SendAsync(first)).StatusCode);
        var replay = new HttpRequestMessage(HttpMethod.Get, DeviceRoutes.PollAfter(0));
        replay.Headers.TryAddWithoutValidation(DeviceRoutes.AuthorizationHeader, header);
        var refused = await pc.Client.SendAsync(replay);

        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        Assert.Equal("replayed", (await ServerFixture.ReadJsonAsync(refused)).GetProperty("error").GetString());
        // The refusal carries the Date of the server too: the PC takes its request time from it.
        Assert.NotNull(refused.Headers.Date);
    }

    [Fact]
    public async Task A_changed_path_a_changed_body_and_an_old_time_are_refused()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);

        // Signed for after=0, sent to after=5.
        var signed = pc.Signed(HttpMethod.Get, DeviceRoutes.PollAfter(0));
        var changedPath = new HttpRequestMessage(HttpMethod.Get, DeviceRoutes.PollAfter(5));
        changedPath.Headers.TryAddWithoutValidation(DeviceRoutes.AuthorizationHeader, signed.Headers.GetValues(DeviceRoutes.AuthorizationHeader).Single());
        Assert.Equal(HttpStatusCode.Unauthorized, (await pc.Client.SendAsync(changedPath)).StatusCode);

        var body = PolicyJson.Serialize(new UsageUpload(FakePc.Zone, []));
        var changedBody = pc.Signed(HttpMethod.Post, DeviceRoutes.Usage, body);
        changedBody.Content = new ByteArrayContent(PolicyJson.Serialize(new UsageUpload("UTC", [])));
        Assert.Equal(HttpStatusCode.Unauthorized, (await pc.Client.SendAsync(changedBody)).StatusCode);

        var old = pc.Signed(HttpMethod.Get, DeviceRoutes.PollAfter(0), at: server.Time.GetUtcNow() - TimeSpan.FromMinutes(6));
        var oldResponse = await pc.Client.SendAsync(old);
        Assert.Equal(HttpStatusCode.Unauthorized, oldResponse.StatusCode);
        // The PC reads the same code for its last error (DeviceRefusal).
        Assert.Equal("The server answered HTTP 401 (time).", DeviceRefusal.Describe(401, await oldResponse.Content.ReadAsByteArrayAsync()));
    }

    [Fact]
    public async Task An_unsigned_request_and_another_key_are_refused()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);
        using var stranger = new FakePc(server);

        Assert.Equal(HttpStatusCode.Unauthorized, (await pc.Client.GetAsync(DeviceRoutes.PollAfter(0))).StatusCode);

        // A stranger with its own key that names the Device ID of the PC.
        stranger.DeviceId = pc.DeviceId;
        var forged = await stranger.PollAsync(0);
        Assert.Equal(HttpStatusCode.Unauthorized, forged.StatusCode);
        Assert.Equal("signature", (await ServerFixture.ReadJsonAsync(forged)).GetProperty("error").GetString());
    }

    [Fact]
    public async Task A_removed_device_gets_410_and_no_policy()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);

        Assert.Equal(HttpStatusCode.OK, (await admin.DeleteAsync(AdminSide.DevicePath(pc))).StatusCode);
        var response = await pc.PollAsync(0);

        Assert.Equal(HttpStatusCode.Gone, response.StatusCode);
        Assert.DoesNotContain("document", await response.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Gone, (await pc.PostAsync(DeviceRoutes.Usage, new UsageUpload(null, []))).StatusCode);
    }

    [Fact]
    public async Task The_first_signed_request_confirms_the_Pairing_and_records_the_contact()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);
        var before = await AdminSide.GetJsonAsync(admin, AdminSide.DevicePath(pc));
        Assert.False(before.GetProperty("confirmed").GetBoolean());

        server.Time.Advance(TimeSpan.FromSeconds(30));
        var contact = server.Time.GetUtcNow();
        var poll = pc.PollAsync(1);
        await FakePc.WaitForHoldAsync(server);
        var after = await AdminSide.GetJsonAsync(admin, AdminSide.DevicePath(pc));

        Assert.True(after.GetProperty("confirmed").GetBoolean());
        Assert.Equal(contact, after.GetProperty("lastContact").GetDateTimeOffset());
        Assert.Equal(1, after.GetProperty("appliedRevision").GetInt64());
        server.Time.Advance(DeviceRoutes.PollHold);
        Assert.Equal(HttpStatusCode.NoContent, (await poll).StatusCode);
    }
}

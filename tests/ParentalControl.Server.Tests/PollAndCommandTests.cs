using System.Diagnostics;
using System.Net;
using ParentalControl.Domain.PolicySync;

namespace ParentalControl.Server.Tests;

/// <summary>
/// Task 4.3 (long polling, design D4) and task 13.2 (Server Commands, design D18; spec "Server Commands from the web
/// admin", "Bonus reaches the PC at once").
/// </summary>
public class PollAndCommandTests
{
    [Fact]
    public async Task A_poll_answers_at_once_when_a_newer_revision_exists()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);

        var answer = await FakePc.ReadPollAsync(await pc.PollAsync(0));

        Assert.Equal(1, pc.Open(answer.Revision!).Revision);
        Assert.Empty(answer.Commands);
    }

    [Fact]
    public async Task A_poll_without_news_gets_204_after_the_hold_of_50_seconds()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);

        var poll = pc.PollAsync(1);
        await FakePc.WaitForHoldAsync(server);
        server.Time.Advance(TimeSpan.FromSeconds(49));
        await Task.Delay(100);
        Assert.False(poll.IsCompleted);
        server.Time.Advance(TimeSpan.FromSeconds(1));

        var response = await poll.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task A_grant_wakes_the_open_poll_at_once_with_a_new_revision()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);
        var kid = await AdminSide.UserIdAsync(admin, pc);

        var poll = pc.PollAsync(1);
        await FakePc.WaitForHoldAsync(server);
        var grant = await admin.PostAsync(AdminSide.DevicePath(pc, "/grant"), ServerFixture.Json(new { userId = kid, minutes = 30 }));
        Assert.Equal(HttpStatusCode.OK, grant.StatusCode);

        var answer = await FakePc.ReadPollAsync(await poll.WaitAsync(TimeSpan.FromSeconds(3)));
        var document = pc.Open(answer.Revision!, applied: 1);
        Assert.Equal(2, document.Revision);
        var bonus = Assert.Single(document.Policy.BonusGrants);
        Assert.Equal(30, bonus.Minutes);
        Assert.Equal(FakePc.KidSid, bonus.Sid);
    }

    [Fact]
    public async Task A_removal_ends_the_open_poll_with_410()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);

        var poll = pc.PollAsync(1);
        await FakePc.WaitForHoldAsync(server);
        Assert.Equal(HttpStatusCode.OK, (await admin.DeleteAsync(AdminSide.DevicePath(pc))).StatusCode);

        Assert.Equal(HttpStatusCode.Gone, (await poll.WaitAsync(TimeSpan.FromSeconds(3))).StatusCode);
    }

    [Fact]
    public async Task A_command_reaches_an_open_poll_within_3_seconds_and_the_result_is_stored()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);
        var kid = await AdminSide.UserIdAsync(admin, pc);
        await FakePc.ReadPollAsync(await pc.PollAsync(0));

        var poll = pc.PollAsync(1);
        await FakePc.WaitForHoldAsync(server);
        var watch = Stopwatch.StartNew();
        var send = await admin.PostAsync(AdminSide.DevicePath(pc, "/breaks/" + kid + "/end"), null);
        Assert.Equal(HttpStatusCode.Accepted, send.StatusCode);
        var commandId = (await ServerFixture.ReadJsonAsync(send)).GetProperty("commandId").GetString()!;

        var answer = await FakePc.ReadPollAsync(await poll.WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(3));
        Assert.Null(answer.Revision);
        var signed = Assert.Single(answer.Commands);
        var command = PolicyJson.Deserialize<ServerCommandDocument>(signed.Document);
        Assert.Equal(commandId, command.CommandId);
        Assert.Equal(ServerCommandCheck.KindEndBreak, command.Kind);
        Assert.Equal(FakePc.KidSid, command.Sid);
        Assert.Equal(server.Time.GetUtcNow() + ServerCommandCheck.Lifetime, command.NotAfter);
        Assert.Equal("delivered", await StateAsync(admin, pc, commandId));

        var result = await pc.PostAsync(DeviceRoutes.CommandResult(commandId), new ServerCommandResult(ServerCommandResult.NoBreak, "Keine Pause"));
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        var item = await CommandAsync(admin, pc, commandId);
        Assert.Equal("failed", item.GetProperty("state").GetString());
        Assert.Equal(ServerCommandResult.NoBreak, item.GetProperty("result").GetString());
        Assert.Equal("Keine Pause", item.GetProperty("resultDetail").GetString());
        // A second result (the PC sends it again after an error) answers 200 and keeps the first.
        Assert.Equal(HttpStatusCode.OK, (await pc.PostAsync(DeviceRoutes.CommandResult(commandId), new ServerCommandResult(ServerCommandResult.Done))).StatusCode);
        Assert.Equal(ServerCommandResult.NoBreak, (await CommandAsync(admin, pc, commandId)).GetProperty("result").GetString());
    }

    [Fact]
    public async Task A_lock_is_signed_with_its_countdown_and_message_and_done_gives_the_state_done()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);
        var kid = await AdminSide.UserIdAsync(admin, pc);

        var send = await admin.PostAsync(AdminSide.DevicePath(pc, "/commands"),
            ServerFixture.Json(new { kind = "lock", userId = kid, seconds = 15, message = "Abendessen!" }));
        Assert.Equal(HttpStatusCode.OK, send.StatusCode);
        var sent = await ServerFixture.ReadJsonAsync(send);
        Assert.Equal("waiting", sent.GetProperty("state").GetString());

        var answer = await FakePc.ReadPollAsync(await pc.PollAsync(1));
        var command = PolicyJson.Deserialize<ServerCommandDocument>(Assert.Single(answer.Commands).Document);
        Assert.Equal(15, command.Parameters!.LockSeconds);
        Assert.Equal("Abendessen!", command.Parameters.Message);

        var id = sent.GetProperty("commandId").GetString()!;
        await pc.PostAsync(DeviceRoutes.CommandResult(id), new ServerCommandResult(ServerCommandResult.Done));
        Assert.Equal("done", await StateAsync(admin, pc, id));
        Assert.Equal(1, AdminSide.AuditCount(server, "command.lock"));
    }

    [Fact]
    public async Task A_lock_outside_5_to_60_seconds_and_an_unknown_kind_are_refused_and_not_signed()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);
        var kid = await AdminSide.UserIdAsync(admin, pc);

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync(AdminSide.DevicePath(pc, "/commands"),
            ServerFixture.Json(new { kind = "lock", userId = kid, seconds = 4 }))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync(AdminSide.DevicePath(pc, "/commands"),
            ServerFixture.Json(new { kind = "lock", userId = kid, seconds = 61 }))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync(AdminSide.DevicePath(pc, "/commands"),
            ServerFixture.Json(new { kind = "shutdown", userId = kid }))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsync(AdminSide.DevicePath(pc, "/commands"),
            ServerFixture.Json(new { kind = "sign_out", userId = 9999 }))).StatusCode);
        Assert.Equal(0, server.Database.Read(db => db.ScalarLong("SELECT COUNT(*) FROM commands")));
    }

    [Fact]
    public async Task A_command_to_an_offline_PC_is_never_delivered_after_2_minutes_and_shows_expired()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);
        var kid = await AdminSide.UserIdAsync(admin, pc);

        var send = await admin.PostAsync(AdminSide.DevicePath(pc, "/commands"), ServerFixture.Json(new { kind = "lock", userId = kid, seconds = 15 }));
        var id = (await ServerFixture.ReadJsonAsync(send)).GetProperty("commandId").GetString()!;
        server.Time.Advance(ServerCommandCheck.Lifetime + TimeSpan.FromSeconds(1));

        Assert.Equal("expired", await StateAsync(admin, pc, id));
        var poll = pc.PollAsync(1);
        await FakePc.WaitForHoldAsync(server);
        server.Time.Advance(DeviceRoutes.PollHold);
        Assert.Equal(HttpStatusCode.NoContent, (await poll.WaitAsync(TimeSpan.FromSeconds(10))).StatusCode);
        Assert.Equal("expired", await StateAsync(admin, pc, id));
    }

    [Fact]
    public async Task A_delivered_command_without_a_result_shows_expired_after_its_expiry_and_a_late_result_is_kept()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);
        var kid = await AdminSide.UserIdAsync(admin, pc);
        var send = await admin.PostAsync(AdminSide.DevicePath(pc, "/commands"), ServerFixture.Json(new { kind = "sign_out", userId = kid }));
        var id = (await ServerFixture.ReadJsonAsync(send)).GetProperty("commandId").GetString()!;
        Assert.Single((await FakePc.ReadPollAsync(await pc.PollAsync(1))).Commands);
        Assert.Equal("delivered", await StateAsync(admin, pc, id));

        // The PC goes offline before its result: the web admin must not wait for the command for ever.
        server.Time.Advance(ServerCommandCheck.Lifetime);
        Assert.Equal("delivered", await StateAsync(admin, pc, id));
        server.Time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal("expired", await StateAsync(admin, pc, id));

        // The PC ran it before the expiry and sends the result later: the server keeps the result.
        Assert.Equal(HttpStatusCode.OK, (await pc.PostAsync(DeviceRoutes.CommandResult(id), new ServerCommandResult(ServerCommandResult.Done))).StatusCode);
        Assert.Equal("done", await StateAsync(admin, pc, id));
    }

    [Fact]
    public async Task A_result_for_a_command_of_another_device_is_refused()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin, "PC-1");
        using var other = await AdminSide.PairAsync(server, admin, "PC-2");
        var kid = await AdminSide.UserIdAsync(admin, pc);
        var send = await admin.PostAsync(AdminSide.DevicePath(pc, "/commands"), ServerFixture.Json(new { kind = "sign_out", userId = kid }));
        var id = (await ServerFixture.ReadJsonAsync(send)).GetProperty("commandId").GetString()!;

        var foreign = await other.PostAsync(DeviceRoutes.CommandResult(id), new ServerCommandResult(ServerCommandResult.Done));
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        var unknown = await pc.PostAsync(DeviceRoutes.CommandResult(id), new ServerCommandResult("exploded"));
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        Assert.Equal("waiting", await StateAsync(admin, pc, id));
    }

    [Fact]
    public async Task The_newest_poll_of_a_device_wins_and_an_older_poll_ends_without_commands()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);
        var kid = await AdminSide.UserIdAsync(admin, pc);

        var stale = pc.PollAsync(1);
        await FakePc.WaitForHoldAsync(server);
        var fresh = pc.PollAsync(1);
        Assert.Equal(HttpStatusCode.NoContent, (await stale.WaitAsync(TimeSpan.FromSeconds(3))).StatusCode);
        await FakePc.WaitForHoldAsync(server);

        await admin.PostAsync(AdminSide.DevicePath(pc, "/commands"), ServerFixture.Json(new { kind = "sign_out", userId = kid }));
        var answer = await FakePc.ReadPollAsync(await fresh.WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.Single(answer.Commands);
    }

    [Fact]
    public async Task A_delivered_command_without_a_result_goes_again_with_the_end_of_the_next_hold_only()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);
        var kid = await AdminSide.UserIdAsync(admin, pc);
        var send = await admin.PostAsync(AdminSide.DevicePath(pc, "/commands"), ServerFixture.Json(new { kind = "lock", userId = kid, seconds = 10 }));
        var id = (await ServerFixture.ReadJsonAsync(send)).GetProperty("commandId").GetString()!;

        // The first answer carries the command; the PC "loses" it.
        Assert.Single((await FakePc.ReadPollAsync(await pc.PollAsync(1))).Commands);

        // The next poll is held: the delivered command alone does not answer at once (no hot loop).
        var again = pc.PollAsync(1);
        await FakePc.WaitForHoldAsync(server);
        Assert.False(again.IsCompleted);
        server.Time.Advance(DeviceRoutes.PollHold);
        var answer = await FakePc.ReadPollAsync(await again.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(id, PolicyJson.Deserialize<ServerCommandDocument>(Assert.Single(answer.Commands).Document).CommandId);

        // With a result it is not sent again.
        await pc.PostAsync(DeviceRoutes.CommandResult(id), new ServerCommandResult(ServerCommandResult.Done));
        var done = pc.PollAsync(1);
        await FakePc.WaitForHoldAsync(server);
        server.Time.Advance(DeviceRoutes.PollHold);
        Assert.Equal(HttpStatusCode.NoContent, (await done.WaitAsync(TimeSpan.FromSeconds(5))).StatusCode);
    }

    [Fact]
    public async Task A_delivered_command_goes_again_with_a_new_revision()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);
        var kid = await AdminSide.UserIdAsync(admin, pc);
        await admin.PostAsync(AdminSide.DevicePath(pc, "/commands"), ServerFixture.Json(new { kind = "sign_out", userId = kid }));
        Assert.Single((await FakePc.ReadPollAsync(await pc.PollAsync(1))).Commands);

        var poll = pc.PollAsync(1);
        await FakePc.WaitForHoldAsync(server);
        await admin.PostAsync(AdminSide.DevicePath(pc, "/grant"), ServerFixture.Json(new { userId = kid, minutes = 10 }));
        var answer = await FakePc.ReadPollAsync(await poll.WaitAsync(TimeSpan.FromSeconds(3)));

        Assert.NotNull(answer.Revision);
        Assert.Single(answer.Commands);
    }

    [Fact]
    public async Task The_device_list_shows_a_PC_that_did_not_take_a_revision_for_2_minutes()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);
        async Task<bool> Behind() => (await AdminSide.GetJsonAsync(admin, AdminSide.DevicePath(pc))).GetProperty("revisionBehind").GetBoolean();

        Assert.False(await Behind());
        server.Time.Advance(TimeSpan.FromMinutes(3));
        Assert.True(await Behind());

        // The PC takes revision 1; then it refuses revision 2 and keeps naming 1.
        await FinishedPollAsync(server, pc, 1);
        Assert.False(await Behind());
        await admin.PutAsync(AdminSide.DevicePath(pc, "/categories"), ServerFixture.Json(new { category = "Video", weekdayMinutes = 20, weekendMinutes = 20 }));
        await FakePc.ReadPollAsync(await pc.PollAsync(1));
        Assert.False(await Behind());
        server.Time.Advance(TimeSpan.FromMinutes(3));
        await FakePc.ReadPollAsync(await pc.PollAsync(1));
        Assert.True(await Behind());
    }

    [Fact]
    public async Task An_applied_revision_above_the_newest_is_clamped()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);

        await FinishedPollAsync(server, pc, long.MaxValue);
        Assert.Equal(1, (await AdminSide.GetJsonAsync(admin, AdminSide.DevicePath(pc))).GetProperty("appliedRevision").GetInt64());

        var change = await admin.PutAsync(AdminSide.DevicePath(pc, "/categories"), ServerFixture.Json(new { category = "Video", weekdayMinutes = 20, weekendMinutes = 20 }));
        Assert.Equal(HttpStatusCode.OK, change.StatusCode);
        Assert.Equal(2, AdminSide.NewestDocument(server, pc).Revision);
    }

    /// <summary>A poll without news, to its 204 at the end of the hold.</summary>
    private static async Task FinishedPollAsync(ServerFixture server, FakePc pc, long after)
    {
        var poll = pc.PollAsync(after);
        await FakePc.WaitForHoldAsync(server);
        server.Time.Advance(DeviceRoutes.PollHold);
        Assert.Equal(HttpStatusCode.NoContent, (await poll.WaitAsync(TimeSpan.FromSeconds(5))).StatusCode);
    }

    private static async Task<System.Text.Json.JsonElement> CommandAsync(HttpClient admin, FakePc pc, string id)
    {
        var list = await AdminSide.GetJsonAsync(admin, AdminSide.DevicePath(pc, "/commands"));
        return list.GetProperty("commands").EnumerateArray().Single(c => c.GetProperty("commandId").GetString() == id);
    }

    private static async Task<string> StateAsync(HttpClient admin, FakePc pc, string id) =>
        (await CommandAsync(admin, pc, id)).GetProperty("state").GetString()!;
}

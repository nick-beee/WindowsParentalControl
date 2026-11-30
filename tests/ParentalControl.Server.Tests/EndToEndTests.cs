using System.Net;
using ParentalControl.Domain.PolicySync;

namespace ParentalControl.Server.Tests;

/// <summary>
/// The whole flow as the PC sees it: the Pairing, the checks of the PC (<see cref="PolicyRevisionCheck"/>,
/// <see cref="ServerCommandCheck"/>) on each answer of the server, the request time from the <c>Date</c> of the server
/// (<see cref="DeviceRequestClock"/>), the result of a command and the unpair.
/// </summary>
public class EndToEndTests
{
    private sealed class MemoryCommandLog : IServerCommandLog
    {
        private readonly HashSet<string> _ids = [];

        public bool TryRecord(ServerCommand command) => _ids.Add(command.CommandId);
    }

    [Fact]
    public async Task The_checks_of_the_PC_accept_what_the_server_sends_and_refuse_a_replay()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = new FakePc(server);
        var sent = FakePc.SamplePolicy(new DateOnly(2026, 12, 3));

        // Pairing: the PC pins the key of the answer and checks the first revision with it (applied revision 0).
        var paired = await pc.PairAsync(await AdminSide.NewCodeAsync(admin), sent);
        var first = PolicyRevisionCheck.Check(paired.FirstRevision.Document, paired.FirstRevision.Signature, paired.ServerSigningKey, paired.DeviceId, 0);
        Assert.True(first.IsValid, first.Detail);
        Assert.True(PolicyContentValidator.Validate(first.Document!.Policy, null).IsValid);
        long applied = first.Document.Revision;

        // The first poll after the apply: nothing new until the parent changes the Games limit.
        var poll = pc.PollAsync(applied);
        await FakePc.WaitForHoldAsync(server);
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsync(AdminSide.DevicePath(pc, "/categories"),
            ServerFixture.Json(new { category = "Games", weekdayMinutes = 30, weekendMinutes = 90 }))).StatusCode);
        var response = await poll.WaitAsync(TimeSpan.FromSeconds(3));
        var clock = new DeviceRequestClock(() => DateTimeOffset.UnixEpoch, () => 0);
        clock.RecordServerDate(response.Headers.Date!.Value);
        var answer = await FakePc.ReadPollAsync(response);

        var second = PolicyRevisionCheck.Check(answer.Revision!.Document, answer.Revision.Signature, pc.ServerKey, pc.DeviceId, applied);
        Assert.True(second.IsValid, second.Detail);
        Assert.Equal(30, second.Document!.Policy.AppCategories.Single(c => c.Category == "Games").WeekdayMinutes);
        // A replay of the first revision is older than the applied one.
        Assert.Equal(PolicyRevisionRefusal.NotNewer,
            PolicyRevisionCheck.Check(paired.FirstRevision.Document, paired.FirstRevision.Signature, pc.ServerKey, pc.DeviceId, second.Document.Revision).Refusal);
        applied = second.Document.Revision;

        // A lock from the web admin: the PC checks it with the server time of the Date header.
        var kid = await AdminSide.UserIdAsync(admin, pc);
        await admin.PostAsync(AdminSide.DevicePath(pc, "/commands"), ServerFixture.Json(new { kind = "lock", userId = kid, seconds = 20, message = "Zeit!" }));
        var withCommand = await pc.PollAsync(applied);
        clock.RecordServerDate(withCommand.Headers.Date!.Value);
        var signed = Assert.Single((await FakePc.ReadPollAsync(withCommand)).Commands);
        var log = new MemoryCommandLog();
        var check = ServerCommandCheck.Check(signed.Document, signed.Signature, pc.ServerKey, pc.DeviceId, clock.ServerNow, log);
        Assert.True(check.IsValid, check.Detail);
        Assert.Equal(ServerCommandKind.Lock, check.Command!.Kind);
        Assert.Equal(20, check.Command.LockSeconds);
        Assert.Equal("Zeit!", check.Command.Message);
        Assert.Equal(FakePc.KidSid, check.Command.Sid);
        Assert.Equal(ServerCommandRefusal.AlreadySeen,
            ServerCommandCheck.Check(signed.Document, signed.Signature, pc.ServerKey, pc.DeviceId, clock.ServerNow, log).Refusal);
        // After its expiry in server time, the PC refuses it too.
        Assert.Equal(ServerCommandRefusal.Expired, ServerCommandCheck.Check(signed.Document, signed.Signature, pc.ServerKey, pc.DeviceId,
            clock.ServerNow + ServerCommandCheck.Lifetime + TimeSpan.FromSeconds(1), new MemoryCommandLog()).Refusal);

        var result = await pc.PostAsync(DeviceRoutes.CommandResult(check.Command.CommandId), new ServerCommandResult(ServerCommandResult.Done));
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);

        // A Device Policy Edit from an approved request, then the unpair.
        var edit = await pc.PostAsync(DeviceRoutes.Edits,
            new DevicePolicyEdit(DevicePolicyEdit.KindScheduleException, FakePc.KidSid, new DateOnly(2026, 12, 6), null, 180, "09:00", "21:00", 9));
        var editResult = PolicyJson.Deserialize<DevicePolicyEditResult>(await edit.Content.ReadAsByteArrayAsync());
        Assert.True(editResult.Accepted);
        var third = await FakePc.ReadPollAsync(await pc.PollAsync(applied));
        var thirdCheck = PolicyRevisionCheck.Check(third.Revision!.Document, third.Revision.Signature, pc.ServerKey, pc.DeviceId, applied);
        Assert.True(thirdCheck.IsValid, thirdCheck.Detail);
        Assert.Equal(editResult.Revision, thirdCheck.Document!.Revision);

        Assert.Equal(HttpStatusCode.OK, (await pc.SendAsync(HttpMethod.Delete, DeviceRoutes.Device)).StatusCode);
        Assert.Equal(HttpStatusCode.Gone, (await pc.PollAsync(thirdCheck.Document.Revision)).StatusCode);
    }

    [Fact]
    public async Task A_revision_of_one_device_is_refused_by_another_device()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var first = await AdminSide.PairAsync(server, admin, "PC-1");
        using var second = await AdminSide.PairAsync(server, admin, "PC-2");

        var revision = first.Paired!.FirstRevision;

        Assert.Equal(PolicyRevisionRefusal.OtherDevice,
            PolicyRevisionCheck.Check(revision.Document, revision.Signature, second.ServerKey, second.DeviceId, 0).Refusal);
    }
}

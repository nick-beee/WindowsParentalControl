using System.Security.Cryptography;
using ParentalControl.Domain.PolicySync;
using static ParentalControl.Domain.Tests.PolicySync.PolicySyncTestData;

namespace ParentalControl.Domain.Tests.PolicySync;

/// <summary>Design D18; spec server-mode "Server Commands run one time and only in time".</summary>
public class ServerCommandCheckTests
{
    private const string Sid = "S-1-5-21-1-2-3-1001";
    private static readonly DateTimeOffset SentAt = new(2026, 11, 30, 18, 0, 0, TimeSpan.Zero);

    private readonly ECDsa _server = NewP256Key();
    private readonly MemoryCommandLog _log = new();
    private byte[] ServerKey => _server.ExportSubjectPublicKeyInfo();

    private static ServerCommandDocument Lock(string? id = null, string deviceId = DeviceId, int? seconds = 15, string kind = "lock") =>
        new(id ?? ServerCommandCheck.NewCommandId(), deviceId, kind, Sid, new ServerCommandParameters(seconds, "Pause!"),
            SentAt + ServerCommandCheck.Lifetime);

    private (byte[] Document, byte[] Signature) Signed(ServerCommandDocument command)
    {
        var bytes = PolicyJson.Serialize(command);
        return (bytes, Sign(_server, bytes));
    }

    private ServerCommandCheckResult Check(ServerCommandDocument command, DateTimeOffset? serverNow)
    {
        var (document, signature) = Signed(command);
        return ServerCommandCheck.Check(document, signature, ServerKey, DeviceId, serverNow, _log);
    }

    [Fact]
    public void Valid_lock_runs()
    {
        var command = Lock();

        var result = Check(command, SentAt.AddSeconds(2));

        Assert.True(result.IsValid);
        Assert.Equal(new ServerCommand(command.CommandId, ServerCommandKind.Lock, Sid, 15, "Pause!", command.NotAfter), result.Command);
        Assert.Equal(command.CommandId, Assert.Single(_log.Ids));
    }

    [Theory]
    [InlineData("sign_out", ServerCommandKind.SignOut)]
    [InlineData("end_break", ServerCommandKind.EndBreak)]
    public void Other_kinds_run_without_parameters(string kind, ServerCommandKind expected)
    {
        var command = new ServerCommandDocument(ServerCommandCheck.NewCommandId(), DeviceId, kind, Sid, null, SentAt.AddMinutes(2));

        var result = Check(command, SentAt);

        Assert.True(result.IsValid);
        Assert.Equal(expected, result.Command!.Kind);
        Assert.Null(result.Command.LockSeconds);
        Assert.Equal(kind, ServerCommandCheck.WireName(expected));
    }

    [Fact]
    public void Same_command_two_times_runs_one_time()
    {
        var (document, signature) = Signed(Lock());

        var first = ServerCommandCheck.Check(document, signature, ServerKey, DeviceId, SentAt, _log);
        var second = ServerCommandCheck.Check(document, signature, ServerKey, DeviceId, SentAt.AddSeconds(5), _log);

        Assert.True(first.IsValid);
        Assert.Equal(ServerCommandRefusal.AlreadySeen, second.Refusal);
        Assert.Null(second.Command);
    }

    [Fact]
    public void Expired_command_does_not_run()
    {
        var result = Check(Lock(), SentAt.AddMinutes(5));

        Assert.Equal(ServerCommandRefusal.Expired, result.Refusal);
        Assert.Empty(_log.Ids);
    }

    [Fact]
    public void Command_at_its_expiry_still_runs()
    {
        Assert.True(Check(Lock(), SentAt + ServerCommandCheck.Lifetime).IsValid);
    }

    [Fact]
    public void Recorded_command_after_its_expiry_does_not_run_with_the_clock_set_back()
    {
        // The PC got a server answer 10 minutes after the send. Then the child sets the system clock back by one hour.
        var system = SentAt.AddMinutes(10);
        long ticks = 5_000_000;
        var clock = new DeviceRequestClock(() => system, () => ticks);
        clock.RecordServerDate(SentAt.AddMinutes(10));
        system = system.AddHours(-1);
        ticks += 3_000;

        var result = Check(Lock(), clock.ServerNow);

        Assert.Equal(ServerCommandRefusal.Expired, result.Refusal);
        Assert.True(clock.RequestTime > SentAt.AddMinutes(10)); // the system clock has no effect
    }

    [Fact]
    public void Command_without_a_server_time_does_not_run()
    {
        var clock = new DeviceRequestClock(() => SentAt, () => 0);

        var result = Check(Lock(), clock.ServerNow);

        Assert.Equal(ServerCommandRefusal.NoServerTime, result.Refusal);
        Assert.Empty(_log.Ids);
    }

    [Fact]
    public void Command_with_an_expiry_too_far_ahead_does_not_run()
    {
        var command = Lock() with { NotAfter = SentAt.AddDays(30) };

        Assert.Equal(ServerCommandRefusal.ExpiryTooFar, Check(command, SentAt).Refusal);
    }

    [Fact]
    public void Command_for_another_PC_does_not_run()
    {
        Assert.Equal(ServerCommandRefusal.OtherDevice, Check(Lock(deviceId: "dev-other"), SentAt).Refusal);
        Assert.Empty(_log.Ids);
    }

    [Theory]
    [InlineData("shutdown")]
    [InlineData("LOCK")]
    [InlineData("")]
    public void Unknown_kind_does_not_run(string kind)
    {
        Assert.Equal(ServerCommandRefusal.UnknownKind, Check(Lock(kind: kind), SentAt).Refusal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(4)]
    [InlineData(61)]
    public void Lock_with_a_bad_countdown_does_not_run(int? seconds)
    {
        Assert.Equal(ServerCommandRefusal.BadParameters, Check(Lock(seconds: seconds), SentAt).Refusal);
    }

    [Fact]
    public void Lock_without_parameters_does_not_run()
    {
        var command = Lock() with { Parameters = null };

        Assert.Equal(ServerCommandRefusal.BadParameters, Check(command, SentAt).Refusal);
    }

    [Fact]
    public void Changed_command_is_a_bad_signature()
    {
        var (document, signature) = Signed(Lock());
        var changed = Utf8(System.Text.Encoding.UTF8.GetString(document).Replace("\"lockSeconds\":15", "\"lockSeconds\":60"));

        var result = ServerCommandCheck.Check(changed, signature, ServerKey, DeviceId, SentAt, _log);

        Assert.Equal(ServerCommandRefusal.BadSignature, result.Refusal);
        Assert.Empty(_log.Ids);
    }

    [Fact]
    public void Command_of_another_key_is_a_bad_signature()
    {
        using var other = NewP256Key();
        var document = PolicyJson.Serialize(Lock());

        var result = ServerCommandCheck.Check(document, Sign(other, document), ServerKey, DeviceId, SentAt, _log);

        Assert.Equal(ServerCommandRefusal.BadSignature, result.Refusal);
    }

    [Theory]
    [InlineData("""{"commandId":"short","deviceId":"dev-7Kq2","kind":"lock","sid":"S-1","parameters":{"lockSeconds":15},"notAfter":"2026-11-30T18:02:00+00:00"}""")]
    [InlineData("""{"commandId":"AQIDBAUGBwgJCgsMDQ4PEA","deviceId":"dev-7Kq2","kind":"lock","sid":"","parameters":{"lockSeconds":15},"notAfter":"2026-11-30T18:02:00+00:00"}""")]
    [InlineData("""{"commandId":"AQIDBAUGBwgJCgsMDQ4PEA","deviceId":"dev-7Kq2","kind":"lock","sid":"S-1"}""")]
    [InlineData("[]")]
    public void Signed_bytes_that_are_not_a_command_are_malformed(string json)
    {
        var document = Utf8(json);

        var result = ServerCommandCheck.Check(document, Sign(_server, document), ServerKey, DeviceId, SentAt, _log);

        Assert.Equal(ServerCommandRefusal.Malformed, result.Refusal);
    }

    [Fact]
    public void New_command_id_has_128_bits()
    {
        var id = ServerCommandCheck.NewCommandId();

        Assert.Equal(22, id.Length);
        Assert.NotEqual(id, ServerCommandCheck.NewCommandId());
    }

    /// <summary>A command log in memory.</summary>
    private sealed class MemoryCommandLog : IServerCommandLog
    {
        public List<string> Ids { get; } = [];

        public bool TryRecord(ServerCommand command)
        {
            if (Ids.Contains(command.CommandId))
                return false;
            Ids.Add(command.CommandId);
            return true;
        }
    }
}

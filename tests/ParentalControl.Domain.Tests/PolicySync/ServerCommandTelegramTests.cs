using System.Security.Cryptography;
using ParentalControl.Domain.PolicySync;
using static ParentalControl.Domain.Tests.PolicySync.PolicySyncTestData;

namespace ParentalControl.Domain.Tests.PolicySync;

/// <summary>server-telegram task 1.3: the kind <c>security_lock</c> and the Break start of <c>end_break</c>.</summary>
public class ServerCommandTelegramTests
{
    private const string Sid = "S-1-5-21-1-2-3-500";
    private static readonly DateTimeOffset SentAt = new(2026, 12, 1, 18, 0, 0, TimeSpan.Zero);

    private readonly ECDsa _server = NewP256Key();
    private readonly MemoryCommandLog _log = new();

    private ServerCommandCheckResult Check(string kind, ServerCommandParameters? parameters)
    {
        var doc = new ServerCommandDocument(ServerCommandCheck.NewCommandId(), DeviceId, kind, Sid, parameters, SentAt + ServerCommandCheck.Lifetime);
        var bytes = PolicyJson.Serialize(doc);
        return ServerCommandCheck.Check(bytes, Sign(_server, bytes), _server.ExportSubjectPublicKeyInfo(), DeviceId, SentAt, _log);
    }

    [Fact]
    public void Old_end_break_without_the_start_still_passes()
    {
        var result = Check("end_break", null);
        Assert.True(result.IsValid);
        Assert.Null(result.Command!.BreakStartedUtc);
    }

    [Fact]
    public void End_break_carries_the_start_of_its_Break()
    {
        var start = new DateTimeOffset(2026, 12, 1, 17, 30, 0, TimeSpan.Zero);
        var result = Check("end_break", new ServerCommandParameters(BreakStartedUtc: start));
        Assert.Equal(start, result.Command!.BreakStartedUtc);
    }

    [Fact]
    public void Security_lock_needs_a_session()
    {
        Assert.Equal(ServerCommandRefusal.BadParameters, Check("security_lock", null).Refusal);
        Assert.Equal(ServerCommandRefusal.BadParameters, Check("security_lock", new ServerCommandParameters(SessionId: 0)).Refusal);
        var valid = Check("security_lock", new ServerCommandParameters(SessionId: 3));
        Assert.True(valid.IsValid);
        Assert.Equal(ServerCommandKind.SecurityLock, valid.Command!.Kind);
        Assert.Equal(3, valid.Command.SessionId);
        Assert.Null(valid.Command.LockSeconds);
        Assert.Equal("security_lock", ServerCommandCheck.WireName(ServerCommandKind.SecurityLock));
    }

    [Fact]
    public void Other_kinds_ignore_the_new_parameters()
    {
        var result = Check("sign_out", new ServerCommandParameters(SessionId: 3, BreakStartedUtc: SentAt));
        Assert.Null(result.Command!.SessionId);
        Assert.Null(result.Command.BreakStartedUtc);
    }
}

/// <summary>A command log in memory.</summary>
internal sealed class MemoryCommandLog : IServerCommandLog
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

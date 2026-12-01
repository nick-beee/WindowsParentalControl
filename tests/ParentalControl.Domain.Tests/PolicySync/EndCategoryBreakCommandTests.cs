using System.Security.Cryptography;
using System.Text;
using ParentalControl.Domain.Categories;
using ParentalControl.Domain.PolicySync;
using static ParentalControl.Domain.Tests.PolicySync.PolicySyncTestData;

namespace ParentalControl.Domain.Tests.PolicySync;

/// <summary>Change category-breaks, task 3.4: the Server Command end_category_break.</summary>
public class EndCategoryBreakCommandTests
{
    private const string Sid = "S-1-5-21-1-2-3-1001";
    private static readonly DateTimeOffset SentAt = new(2026, 12, 1, 14, 0, 0, TimeSpan.Zero);
    private readonly ECDsa _server = NewP256Key();
    private readonly MemoryCommandLog _log = new();

    private ServerCommandCheckResult Check(string kind, ServerCommandParameters? parameters)
    {
        var command = new ServerCommandDocument(ServerCommandCheck.NewCommandId(), DeviceId, kind, Sid, parameters, SentAt.AddMinutes(2));
        var bytes = PolicyJson.Serialize(command);
        return ServerCommandCheck.Check(bytes, Sign(_server, bytes), _server.ExportSubjectPublicKeyInfo(), DeviceId, SentAt, _log);
    }

    [Fact]
    public void Valid_command_names_the_category_and_the_start()
    {
        var start = SentAt.AddMinutes(-3);
        var result = Check("end_category_break", new ServerCommandParameters(BreakStartedUtc: start, Category: "Games"));
        Assert.True(result.IsValid, result.Detail);
        Assert.Equal(ServerCommandKind.EndCategoryBreak, result.Command!.Kind);
        Assert.Equal(AppCategory.Games, result.Command.Category);
        Assert.Equal(start, result.Command.BreakStartedUtc);
        Assert.Equal("end_category_break", ServerCommandCheck.WireName(ServerCommandKind.EndCategoryBreak));
    }

    [Fact]
    public void Command_without_a_start_ends_any_running_Category_Break()
    {
        var result = Check("end_category_break", new ServerCommandParameters(Category: "video"));
        Assert.True(result.IsValid);
        Assert.Equal(AppCategory.Video, result.Command!.Category);
        Assert.Null(result.Command.BreakStartedUtc);
    }

    [Theory]
    [InlineData("System")]
    [InlineData("School")]
    [InlineData("6")]
    [InlineData("")]
    [InlineData(null)]
    public void Command_without_a_valid_category_does_not_run(string? category)
    {
        Assert.Equal(ServerCommandRefusal.BadParameters, Check("end_category_break", new ServerCommandParameters(Category: category)).Refusal);
        Assert.Equal(ServerCommandRefusal.BadParameters, Check("end_category_break", null).Refusal);
    }

    [Fact]
    public void Category_of_an_end_break_is_ignored()
    {
        // end_break ends the session Break; the category field means nothing for it.
        var result = Check("end_break", new ServerCommandParameters(Category: "Games"));
        Assert.True(result.IsValid);
        Assert.Null(result.Command!.Category);
    }

    /// <summary>The kinds of ServerCommandCheck at commit e2e1df7, the last main before category-breaks.</summary>
    private static readonly string[] KindsBeforeCategoryBreaks = ["lock", "sign_out", "end_break", "security_lock"];

    [Fact]
    public void Release_before_refuses_the_new_kind()
    {
        // The check of the release before switches on these kinds only; each other kind gives UnknownKind, so an older PC
        // never ends the session Break for an end_category_break (ADR 0017, decision 4).
        Assert.DoesNotContain(ServerCommandCheck.KindEndCategoryBreak, KindsBeforeCategoryBreaks);
        Assert.Equal(ServerCommandRefusal.UnknownKind, Check("end_category_breaks", new ServerCommandParameters(Category: "Games")).Refusal);
    }

    [Fact]
    public void Command_without_a_category_is_written_as_before()
    {
        var json = Encoding.UTF8.GetString(PolicyJson.Serialize(new ServerCommandParameters(BreakStartedUtc: SentAt)));
        Assert.DoesNotContain("category", json);
        var parsed = PolicyJson.Deserialize<ServerCommandParameters>(Encoding.UTF8.GetBytes("""{"lockSeconds":null,"message":null,"sessionId":null,"breakStartedUtc":null}"""));
        Assert.Null(parsed.Category);
    }
}

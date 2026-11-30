using ParentalControl.Domain.Categories;
using ParentalControl.Domain.PolicySync;

namespace ParentalControl.Domain.Tests.PolicySync;

/// <summary>The value check of a Policy Revision before the apply (design D8, D9).</summary>
public class PolicyContentValidatorTests
{
    private const string Sid = "S-1-5-21-1-2-3-1001";

    private static readonly ProtectedPrograms Protected =
        new(@"C:\Windows", [@"C:\Program Files\Parental Control"], new TrustedWebView2(@"C:\Program Files (x86)", @"C:\Program Files"));

    private static PolicyUser User(PolicyLimit? limit = null, IReadOnlyList<PolicyScheduleDay>? days = null,
        IReadOnlyList<PolicyScheduleException>? exceptions = null, PolicyBreakRule? breakRule = null, string sid = Sid) =>
        new(sid, "Kid", true, limit ?? new PolicyLimit(120, "08:00", "20:00"), days ?? [], exceptions ?? [], breakRule);

    private static PolicyContent Policy(IReadOnlyList<PolicyUser>? users = null, IReadOnlyList<PolicyAppCategory>? categories = null,
        IReadOnlyList<PolicyAppRule>? rules = null, IReadOnlyList<PolicyBonusGrant>? grants = null) =>
        new(users ?? [User()], categories ?? [new PolicyAppCategory("Games", 60, 120)], rules ?? [],
            new Dictionary<string, string>(), grants ?? []);

    private static PolicyAppRule Rule(string type, string pattern, string category = "Games", bool blocked = false, int? weekday = null) =>
        new(type, pattern, category, weekday, null, IsDefault: false, IsBlocked: blocked);

    [Fact]
    public void A_valid_policy_gives_all_categories_and_the_normalized_rules()
    {
        var result = PolicyContentValidator.Validate(Policy(rules:
        [
            Rule("file", "  game.exe "),
            Rule("folder", @"D:\SteamLibrary\steamapps\common"),
            Rule("package", "Microsoft.MinecraftUWP_8WEKYB3D8BBWE"),
        ]), Protected);

        Assert.True(result.IsValid, result.Error);
        Assert.Equal(AppCategories.All.Count, result.CategoryLimits.Count);
        Assert.Equal(new DailyLimit(60, 120), result.CategoryLimits[AppCategory.Games]);
        Assert.True(result.CategoryLimits[AppCategory.Video].IsNone);
        Assert.Equal("game.exe", result.Rules[0].Pattern);
        Assert.Equal(@"D:\SteamLibrary\steamapps\common\", result.Rules[1].Pattern);
        Assert.Equal("Microsoft.MinecraftUWP_8wekyb3d8bbwe", result.Rules[2].Pattern);
        Assert.Equal(AppCategory.Games, result.Rules[0].Category);
        Assert.Null(result.Rules[0].AppLimit);
    }

    public static TheoryData<string, PolicyContent> RefusedPolicies => new()
    {
        { "bad start time", Policy(users: [User(limit: new PolicyLimit(120, "8:00", "20:00"))]) },
        { "time 24:00", Policy(users: [User(limit: new PolicyLimit(120, "08:00", "24:00"))]) },
        { "minutes out of range", Policy(users: [User(limit: new PolicyLimit(1441, "08:00", "20:00"))]) },
        { "negative minutes", Policy(users: [User(days: [new PolicyScheduleDay(1, -1, "08:00", "20:00")])]) },
        { "weekday 7", Policy(users: [User(days: [new PolicyScheduleDay(7, 60, "08:00", "20:00")])]) },
        { "two day schedules", Policy(users: [User(days: [new PolicyScheduleDay(1, 60, "08:00", "20:00"), new PolicyScheduleDay(1, 90, "08:00", "20:00")])]) },
        { "two exceptions", Policy(users: [User(exceptions: [new PolicyScheduleException(new DateOnly(2026, 12, 24), 60, "08:00", "20:00"), new PolicyScheduleException(new DateOnly(2026, 12, 24), 90, "08:00", "20:00")])]) },
        { "bad exception time", Policy(users: [User(exceptions: [new PolicyScheduleException(new DateOnly(2026, 12, 24), 60, "noon", "20:00")])]) },
        { "break rule out of range", Policy(users: [User(breakRule: new PolicyBreakRule(true, 5, 10))]) },
        { "two users with one SID", Policy(users: [User(), User(sid: Sid.ToLowerInvariant())]) },
        { "unknown category", Policy(categories: [new PolicyAppCategory("School", null, null)]) },
        { "category two times", Policy(categories: [new PolicyAppCategory("Games", 1, 1), new PolicyAppCategory("games", 2, 2)]) },
        { "System with a limit", Policy(categories: [new PolicyAppCategory("System", 60, null)]) },
        { "category limit out of range", Policy(categories: [new PolicyAppCategory("Video", 2000, null)]) },
        { "unknown match type", Policy(rules: [Rule("regex", "game.*")]) },
        { "rule with unknown category", Policy(rules: [Rule("file", "game.exe", "School")]) },
        { "file rule with a folder", Policy(rules: [Rule("file", @"C:\Games\game.exe")]) },
        { "blocked Package Rule", Policy(rules: [Rule("package", "Microsoft.MinecraftUWP_8wekyb3d8bbwe", blocked: true)]) },
        { "blocked Windows folder", Policy(rules: [Rule("folder", @"C:\Windows\System32\", blocked: true)]) },
        { "blocked service exe", Policy(rules: [Rule("file", "ParentalControl.Service.exe", blocked: true)]) },
        { "System rule with an App Limit", Policy(rules: [Rule("file", "tool.exe", "System", weekday: 30)]) },
        { "two rules that differ in case", Policy(rules: [Rule("file", "Game.exe"), Rule("file", "game.EXE", "Video")]) },
        { "grant two times", Policy(grants: [new PolicyBonusGrant("G1", Sid, new DateOnly(2026, 11, 30), 10), new PolicyBonusGrant("G1", Sid, new DateOnly(2026, 11, 30), 10)]) },
        { "grant of 0 minutes", Policy(grants: [new PolicyBonusGrant("G1", Sid, new DateOnly(2026, 11, 30), 0)]) },
        { "grant too large", Policy(grants: [new PolicyBonusGrant("G1", Sid, new DateOnly(2026, 11, 30), 1441)]) },
    };

    [Theory]
    [MemberData(nameof(RefusedPolicies))]
    public void A_bad_value_refuses_the_whole_revision(string name, PolicyContent policy)
    {
        var result = PolicyContentValidator.Validate(policy, Protected);
        Assert.False(result.IsValid, name);
        Assert.NotNull(result.Error);
        Assert.Empty(result.Rules);
    }

    [Fact]
    public void A_null_limit_and_a_null_break_rule_are_valid()
    {
        var user = new PolicyUser(Sid, "Kid", true, null, [], [], null);
        Assert.True(PolicyContentValidator.Validate(Policy(users: [user]), Protected).IsValid);
    }

    [Theory]
    [InlineData("00:00", true)]
    [InlineData("23:59", true)]
    [InlineData("08:00", true)]
    [InlineData("8:00", false)]
    [InlineData("24:00", false)]
    [InlineData("08:00:00", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Time_of_day_is_HH_mm(string? text, bool valid) => Assert.Equal(valid, PolicyContentValidator.IsTimeOfDay(text));
}

public class ServerSyncBackoffTests
{
    [Fact]
    public void The_wait_doubles_from_5_seconds_to_5_minutes()
    {
        var backoff = new ServerSyncBackoff();
        var waits = Enumerable.Range(0, 9).Select(_ => backoff.NextDelay().TotalSeconds).ToArray();
        Assert.Equal(new double[] { 5, 10, 20, 40, 80, 160, 300, 300, 300 }, waits);
    }

    [Fact]
    public void A_valid_answer_resets_the_wait()
    {
        var backoff = new ServerSyncBackoff();
        backoff.NextDelay();
        backoff.NextDelay();
        backoff.Reset();
        Assert.Equal(TimeSpan.FromSeconds(5), backoff.NextDelay());
    }

    [Fact]
    public void A_max_limits_the_wait()
    {
        var backoff = new ServerSyncBackoff(TimeSpan.FromSeconds(30));
        var waits = Enumerable.Range(0, 6).Select(_ => backoff.NextDelay().TotalSeconds).ToArray();
        Assert.Equal(new double[] { 5, 10, 20, 30, 30, 30 }, waits);
    }
}

public class ServerSyncRetryTests
{
    [Fact]
    public void A_refused_revision_waits_at_most_30_seconds()
    {
        var retry = new ServerSyncRetry();
        var waits = Enumerable.Range(0, 8).Select(_ => retry.DelayAfter(ServerPollOutcome.RevisionRefused)!.Value.TotalSeconds).ToArray();
        Assert.Equal(new double[] { 5, 10, 20, 30, 30, 30, 30, 30 }, waits);
        Assert.True(waits.All(w => w < ServerCommandCheck.Lifetime.TotalSeconds));
    }

    [Fact]
    public void A_connection_failure_waits_up_to_5_minutes()
    {
        var retry = new ServerSyncRetry();
        var waits = Enumerable.Range(0, 8).Select(_ => retry.DelayAfter(ServerPollOutcome.Failed)!.Value.TotalSeconds).ToArray();
        Assert.Equal(new double[] { 5, 10, 20, 40, 80, 160, 300, 300 }, waits);
    }

    [Fact]
    public void A_valid_answer_resets_both_waits()
    {
        var retry = new ServerSyncRetry();
        retry.DelayAfter(ServerPollOutcome.Failed);
        retry.DelayAfter(ServerPollOutcome.Failed);
        retry.DelayAfter(ServerPollOutcome.RevisionRefused);
        Assert.Null(retry.DelayAfter(ServerPollOutcome.Ok));
        Assert.Equal(TimeSpan.FromSeconds(5), retry.DelayAfter(ServerPollOutcome.Failed));
        Assert.Equal(TimeSpan.FromSeconds(5), retry.DelayAfter(ServerPollOutcome.RevisionRefused));
    }

    [Fact]
    public void A_refused_revision_after_connection_failures_starts_at_5_seconds()
    {
        var retry = new ServerSyncRetry();
        for (var i = 0; i < 5; i++)
            retry.DelayAfter(ServerPollOutcome.Failed);
        Assert.Equal(TimeSpan.FromSeconds(5), retry.DelayAfter(ServerPollOutcome.RevisionRefused));
        Assert.Equal(TimeSpan.FromSeconds(5), retry.DelayAfter(ServerPollOutcome.Failed));
    }
}

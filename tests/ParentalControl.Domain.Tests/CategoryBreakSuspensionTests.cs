using ParentalControl.Domain.Categories;

namespace ParentalControl.Domain.Tests;

/// <summary>Change category-breaks, tasks 2.1 to 2.3: a Category Break is a third reason of a suspension.</summary>
public class CategoryBreakSuspensionTests
{
    private const int KidUser = 2;
    private const int KidSession = 1;
    private const string Agent = @"C:\Program Files\ParentalControl\agent\ParentalControl.Agent.exe";
    private const string Game = @"C:\Steam\steamapps\common\Portal\portal.exe";
    private const string Launcher = @"C:\Steam\steam.exe";
    private const string Word = @"C:\Office\WINWORD.EXE";
    private const string Chrome = @"C:\Chrome\chrome.exe";
    private static readonly TrustedWebView2 Trusted = new(@"C:\Program Files (x86)", @"C:\Program Files");
    private static readonly DateTime T0 = new(2026, 12, 1, 14, 0, 0, DateTimeKind.Utc);
    private static readonly Dictionary<int, int> KidSessions = new() { [KidSession] = KidUser };

    /// <summary>The verdict: Games and Unknown (chrome) are in a Category Break unless the flags say other.</summary>
    private static Func<int, string, ExeVerdict> Verdict(bool gamesBreak = true, bool gamesExhausted = false, bool chromeBlocked = false,
        bool unknownBreak = false) =>
        (_, path) => path switch
        {
            Game or Launcher => new ExeVerdict(AppCategory.Games, gamesExhausted, IsInBreak: gamesBreak),
            Word => new ExeVerdict(AppCategory.Study, false),
            Chrome => new ExeVerdict(AppCategory.Unknown, false, chromeBlocked, unknownBreak),
            _ => new ExeVerdict(AppCategory.Unknown, false),
        };

    private static SessionProcess Proc(int pid, string path, bool suspended = false) => new(pid, T0, path, KidSession, suspended);

    private static SuspensionRecord Record(int pid, string path, SuspensionReason reason, AppCategory category = AppCategory.Games) =>
        new(pid, T0, KidSession, KidUser, category, path, reason);

    private static SuspensionPlan Plan(IEnumerable<SessionProcess> processes, Func<int, string, ExeVerdict> verdict,
        IEnumerable<SuspensionRecord>? records = null, Func<int, string, bool>? seen = null) =>
        SuspensionPlanner.Plan(new PlannerInput(processes.ToList(), KidSessions, verdict,
            seen ?? ((_, path) => path is Game or Word or Chrome), (records ?? []).ToList(), Agent, @"C:\Windows", Trusted));

    [Fact]
    public void Games_break_suspends_the_game_and_not_homework()
    {
        // Spec scenario "Games break while homework runs".
        var plan = Plan([Proc(10, Game), Proc(11, Word)], Verdict());
        var action = Assert.Single(plan.ToSuspend);
        Assert.Equal(10, action.Process.Pid);
        Assert.Equal(SuspensionReason.CategoryBreak, action.Reason);
        Assert.False(action.IsRecorded);
    }

    [Fact]
    public void Background_helper_of_the_category_keeps_running()
    {
        // Spec scenario "Background helper of the category": never a Foreground Window today.
        Assert.Empty(Plan([Proc(12, Launcher)], Verdict()).ToSuspend);
    }

    [Fact]
    public void Recorded_process_of_a_Category_Break_stays_suspended_after_a_restart()
    {
        // Spec scenario "Restart during a Category Break": the Foreground history is empty after a restart.
        var plan = Plan([Proc(10, Game, suspended: true)], Verdict(), [Record(10, Game, SuspensionReason.CategoryBreak)], (_, _) => false);
        Assert.Empty(plan.ToResume);
        Assert.Empty(plan.ToSuspend);
        Assert.Empty(plan.ToRelabel);
    }

    [Fact]
    public void Child_resumes_a_game_during_a_Category_Break()
    {
        // Spec scenario "Child resumes a game during a Category Break" (category-limits).
        var plan = Plan([Proc(10, Game, suspended: false)], Verdict(), [Record(10, Game, SuspensionReason.CategoryBreak)]);
        var action = Assert.Single(plan.ToSuspend);
        Assert.True(action.IsRecorded);
        Assert.Equal(SuspensionReason.CategoryBreak, action.Reason);
    }

    [Fact]
    public void End_of_the_Category_Break_resumes_the_game()
    {
        // Spec scenario "Game continues after the break".
        var plan = Plan([Proc(10, Game, suspended: true)], Verdict(gamesBreak: false), [Record(10, Game, SuspensionReason.CategoryBreak)]);
        Assert.Equal(10, Assert.Single(plan.ToResume).Pid);
    }

    [Fact]
    public void Limit_ends_during_a_Category_Break()
    {
        // Spec scenario "Limit ends during a Category Break": the record changes to the reason limit.
        var plan = Plan([Proc(10, Game, suspended: true)], Verdict(gamesExhausted: true), [Record(10, Game, SuspensionReason.CategoryBreak)],
            (_, _) => false);
        Assert.Equal(SuspensionReason.Limit, Assert.Single(plan.ToRelabel).Reason);
        Assert.Empty(plan.ToResume);
    }

    [Fact]
    public void Games_limit_exhausted_at_the_end_keeps_the_game_suspended()
    {
        // Spec scenario "Games limit exhausted at the end".
        var plan = Plan([Proc(10, Game, suspended: true)], Verdict(gamesBreak: false, gamesExhausted: true),
            [Record(10, Game, SuspensionReason.Limit)]);
        Assert.Empty(plan.ToResume);
        Assert.Empty(plan.ToRelabel);
    }

    [Fact]
    public void Bonus_Minutes_during_a_Category_Break_keep_the_game_suspended()
    {
        // Spec scenario "Bonus Minutes during a Category Break": the limit record changes to the Category Break.
        var plan = Plan([Proc(10, Game, suspended: true)], Verdict(gamesBreak: true, gamesExhausted: false),
            [Record(10, Game, SuspensionReason.Limit)], (_, _) => false);
        Assert.Empty(plan.ToResume);
        Assert.Equal(SuspensionReason.CategoryBreak, Assert.Single(plan.ToRelabel).Reason);
    }

    [Fact]
    public void Limit_comes_before_a_Category_Break_for_a_new_suspension()
    {
        var action = Assert.Single(Plan([Proc(10, Game)], Verdict(gamesBreak: true, gamesExhausted: true)).ToSuspend);
        Assert.Equal(SuspensionReason.Limit, action.Reason);
    }

    [Fact]
    public void Blocked_exe_in_a_Category_Break_keeps_the_reason_block()
    {
        var plan = Plan([Proc(20, Chrome, suspended: true)], Verdict(chromeBlocked: true, unknownBreak: true),
            [Record(20, Chrome, SuspensionReason.Blocked, AppCategory.Unknown)]);
        Assert.Empty(plan.ToRelabel);
        Assert.Empty(plan.ToResume);
    }

    [Fact]
    public void Block_removed_during_a_Category_Break_changes_to_the_Category_Break_if_seen()
    {
        var plan = Plan([Proc(20, Chrome, suspended: true)], Verdict(chromeBlocked: false, unknownBreak: true),
            [Record(20, Chrome, SuspensionReason.Blocked, AppCategory.Unknown)]);
        Assert.Equal(SuspensionReason.CategoryBreak, Assert.Single(plan.ToRelabel).Reason);
    }

    [Fact]
    public void Block_removed_during_a_Category_Break_resumes_an_exe_that_was_never_in_front()
    {
        var plan = Plan([Proc(20, Chrome, suspended: true)], Verdict(chromeBlocked: false, unknownBreak: true),
            [Record(20, Chrome, SuspensionReason.Blocked, AppCategory.Unknown)], (_, _) => false);
        Assert.Equal(20, Assert.Single(plan.ToResume).Pid);
    }

    [Fact]
    public void System_never_has_a_Category_Break()
    {
        var verdict = new ExeVerdict(AppCategory.System, false, IsInBreak: true);
        Assert.False(verdict.HasLimitOrBreak);
        Assert.Empty(Plan([Proc(10, Game)], (_, _) => verdict).ToSuspend);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    public void Limit_or_break_is_a_reason(bool exhausted, bool inBreak, bool expected)
    {
        Assert.Equal(expected, new ExeVerdict(AppCategory.Games, exhausted, IsInBreak: inBreak).HasLimitOrBreak);
    }

    [Fact]
    public void Bonus_Minutes_during_the_Pending_Suspension_of_a_Category_Break()
    {
        // Spec scenario "Bonus Minutes during the Pending Suspension of a Category Break": the planner still lists the
        // game, so the Pending Suspension is not dropped and the game is suspended at the end of the 10 seconds.
        var pending = new PendingSuspensions();
        pending.Step(Plan([Proc(10, Game)], Verdict(gamesExhausted: true)).ToSuspend, T0);
        var afterBonus = Plan([Proc(10, Game)], Verdict(gamesExhausted: false));
        Assert.Single(afterBonus.ToSuspend);
        var step = pending.Step(afterBonus.ToSuspend, T0.AddSeconds(10));
        Assert.Equal(10, Assert.Single(step.Ready).Process.Pid);
    }

    [Fact]
    public void Resume_during_a_Category_Break_counts_and_the_end_of_the_break_ends_the_Resume_Lock()
    {
        // Spec scenarios "Resume during a Category Break" and "The Category Break ends": the caller passes the reason test
        // of ExeVerdict.HasLimitOrBreak (or a block) to the Resume Lock.
        var locks = new ResumeLocks();
        var day = DateOnly.FromDateTime(T0);
        var now = T0;
        for (var i = 0; i < ResumeLocks.Threshold; i++)
        {
            locks.MarkSuspended(10, T0, TimeSpan.FromSeconds(i));
            now = now.AddMinutes(1);
            locks.Check([new ResumedProcess(10, T0, KidUser, Game, TimeSpan.FromSeconds(i + 0.5))], now, day, _ => 0);
        }
        Assert.True(locks.IsLocked(KidUser));

        var inBreak = Verdict(gamesBreak: true);
        Assert.Empty(locks.Release(day, _ => 0, (user, path) => inBreak(user, path).HasLimitOrBreak));
        Assert.True(locks.IsLocked(KidUser));

        var breakOver = Verdict(gamesBreak: false);
        var ended = Assert.Single(locks.Release(day, _ => 0, (user, path) => breakOver(user, path).HasLimitOrBreak));
        Assert.Equal(ResumeLockEndReason.NoReasonLeft, ended.Reason);
    }
}

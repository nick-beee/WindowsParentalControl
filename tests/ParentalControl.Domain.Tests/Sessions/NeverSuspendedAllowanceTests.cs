using ParentalControl.Domain.Categories;
using ParentalControl.Domain.Sessions;

namespace ParentalControl.Domain.Tests.Sessions;

public class NeverSuspendedAllowanceTests
{
    private static readonly DateTime T0 = new(2026, 11, 27, 8, 0, 0, DateTimeKind.Utc);
    private const string FakeWebView2 = @"C:\Users\Kid\Downloads\msedgewebview2.exe";
    private const string Notepad = @"C:\Windows\notepad.exe";
    private const string Agent = @"C:\Program Files\ParentalControl\ParentalControl.Agent.exe";
    private const string Game = @"C:\Games\game.exe";

    private static readonly ProtectedPrograms Protected = new(@"C:\Windows", [@"C:\Program Files\ParentalControl"], new TrustedWebView2(@"C:\Program Files (x86)", @"C:\Program Files"));

    private static NeverSuspendedAllowance New() => new(Protected.IsProtected);

    private static SampleSelection Sel(params CountedProcess[] counted) =>
        new(counted, counted.Select(c => c.Category).Distinct().ToList(), counted.Select(c => c.ExePath).ToList(), false, false, [], null);

    private static CountedProcess P(string exe, AppCategory category, bool agent = false) =>
        new(new ProcessIdentity(exe.Length, T0), exe, category, ProbeRole.Foreground, agent);

    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    // Feeds samples of `step` seconds from `start` for `total` seconds; returns the result of the last sample.
    private static IReadOnlyList<string> Run(NeverSuspendedAllowance allowance, SampleSelection selection, double start, double total,
        double step = 5, bool unlocked = true, Func<AppCategory, bool>? exhausted = null, double agentExempt = 0)
    {
        IReadOnlyList<string> result = [];
        for (var t = step; t <= total; t += step)
            result = allowance.Sample(S(start + t), unlocked, selection, S(step), exhausted ?? (_ => true), S(agentExempt));
        return result;
    }

    [Fact]
    public void Never_suspended_exe_in_a_Games_Category_Break_gets_the_fallback()
    {
        // category-breaks 2.4: the probe host passes "limit reached or in a Category Break" as the exhausted test, so a
        // never-suspended Games exe counts toward the Probe Lock during a Games Category Break while Games has time left.
        var gamesLimitReached = false;
        var gamesBreakRuns = true;
        bool Exhausted(AppCategory c) => c == AppCategory.Games && (gamesLimitReached || gamesBreakRuns);
        const string windowsGame = @"C:\Windows\Games\solitaire.exe";
        var allowance = New();
        Assert.Empty(Run(allowance, Sel(P(windowsGame, AppCategory.Games)), 0, 60, exhausted: Exhausted));
        Assert.Equal([windowsGame], allowance.Sample(S(61), true, Sel(P(windowsGame, AppCategory.Games)), S(1), Exhausted));

        // Without the Category Break the exe has time left and gets nothing.
        gamesBreakRuns = false;
        Assert.Empty(Run(New(), Sel(P(windowsGame, AppCategory.Games)), 0, 120, exhausted: Exhausted));
    }

    [Fact]
    public void Agent_Window_Budget_still_exempts_the_agent_during_a_Category_Break()
    {
        // The agent in Unknown during an Unknown Category Break: the exempt part does not count (design, Risks).
        Assert.Empty(Run(New(), Sel(P(Agent, AppCategory.Unknown, agent: true)), 0, 300, exhausted: c => c == AppCategory.Unknown, agentExempt: 5));
    }

    [Fact]
    public void Thirty_seconds_give_no_fallback()
    {
        Assert.Empty(Run(New(), Sel(P(Notepad, AppCategory.Unknown)), 0, 30));
    }

    [Fact]
    public void Sixty_one_seconds_give_the_fallback()
    {
        var allowance = New();
        Assert.Empty(Run(allowance, Sel(P(Notepad, AppCategory.Unknown)), 0, 60));
        Assert.Equal([Notepad], allowance.Sample(S(61), true, Sel(P(Notepad, AppCategory.Unknown)), S(1), _ => true));
    }

    [Fact]
    public void WebView2_name_in_Downloads_in_an_exhausted_Unknown_gives_no_fallback()
    {
        // suspend-untrusted-webview2 (#48): the copy is an ordinary exe. SuspensionPlanner suspends it
        // (SuspensionPlannerTests.Untrusted_WebView2_copy_is_suspended_and_not_protected), so this rule does not
        // apply to it and it gives no lock.
        Assert.Empty(Run(New(), Sel(P(FakeWebView2, AppCategory.Unknown)), 0, 300));
    }

    [Fact]
    public void Exe_with_a_path_that_is_not_absolute_gives_the_fallback()
    {
        // ForegroundHistory does not record such a path (ForegroundRecord.InvalidPath), so the exe is no suspend
        // candidate. It is never suspended, so this rule limits it; no full-set lock applies (final review, item 8).
        const string shadowCopy = @"\\?\GLOBALROOT\Device\HarddiskVolumeShadowCopy1\Games\game.exe";
        Assert.Equal([shadowCopy], Run(New(), Sel(P(shadowCopy, AppCategory.Unknown)), 0, 65));
    }

    [Fact]
    public void Exe_below_the_Windows_folder_without_a_System_rule_gives_the_fallback()
    {
        Assert.Equal([Notepad], Run(New(), Sel(P(Notepad, AppCategory.Unknown)), 0, 65));
    }

    [Fact]
    public void Time_before_the_exhaustion_does_not_count()
    {
        var allowance = New();
        var exhausted = false;
        Run(allowance, Sel(P(Notepad, AppCategory.Unknown)), 0, 300, exhausted: _ => exhausted);
        exhausted = true;
        Assert.Empty(Run(allowance, Sel(P(Notepad, AppCategory.Unknown)), 300, 60, exhausted: _ => exhausted));
        Assert.Equal([Notepad], Run(allowance, Sel(P(Notepad, AppCategory.Unknown)), 360, 5, exhausted: _ => exhausted));
    }

    [Fact]
    public void Locked_time_does_not_count()
    {
        var allowance = New();
        Assert.Empty(Run(allowance, Sel(P(Notepad, AppCategory.Unknown)), 0, 600, unlocked: false));
        Assert.Empty(Run(allowance, Sel(P(Notepad, AppCategory.Unknown)), 0, 60));
    }

    [Fact]
    public void Time_older_than_ten_minutes_of_unlocked_time_leaves_the_window()
    {
        var allowance = New();
        Run(allowance, Sel(P(Notepad, AppCategory.Unknown)), 0, 50);
        Assert.Empty(Run(allowance, Sel(P(Notepad, AppCategory.Unknown)), 650, 50));
    }

    [Fact]
    public void Agent_during_an_active_prompt_adds_nothing()
    {
        // The selection has no agent entry during a prompt (CountedProcesses, S10).
        Assert.Empty(Run(New(), Sel(), 0, 300));
    }

    [Fact]
    public void Agent_counts_without_the_exempt_time()
    {
        var agent = Sel(P(Agent, AppCategory.Unknown, agent: true));
        Assert.Empty(Run(New(), agent, 0, 300, agentExempt: 5));
        Assert.Equal([Agent], Run(New(), agent, 0, 65));
    }

    [Fact]
    public void Trusted_WebView2_whose_creator_can_be_suspended_adds_nothing()
    {
        // The selection counts a trusted WebView2 as its creator, here a game that can be suspended.
        Assert.Empty(Run(New(), Sel(P(Game, AppCategory.Games)), 0, 300));
    }

    [Fact]
    public void System_and_a_category_with_time_left_add_nothing()
    {
        Assert.Empty(Run(New(), Sel(P(Notepad, AppCategory.System)), 0, 300));
        Assert.Empty(Run(New(), Sel(P(Notepad, AppCategory.Study)), 0, 300, exhausted: c => c != AppCategory.Study));
    }

    // ---------- review S3: only exes of this sample ----------

    [Fact]
    public void Switch_to_another_program_after_the_lock_returns_no_old_exe()
    {
        var allowance = New();
        Assert.Equal([Notepad], Run(allowance, Sel(P(Notepad, AppCategory.Unknown)), 0, 65));
        Assert.Empty(allowance.Sample(S(70), true, Sel(P(Game, AppCategory.Games)), S(5), _ => true));
        Assert.Empty(allowance.Sample(S(75), true, Sel(P(FakeWebView2, AppCategory.Unknown)), S(5), _ => true));
        Assert.Empty(allowance.Sample(S(80), true, Sel(), S(5), _ => true));
        // Its time stays in the window: a return to it gives the fallback at once.
        Assert.Equal([Notepad], allowance.Sample(S(85), true, Sel(P(Notepad, AppCategory.Unknown)), S(5), _ => true));
    }

    [Fact]
    public void Exe_whose_category_has_time_again_is_not_returned()
    {
        var allowance = New();
        Assert.Equal([Notepad], Run(allowance, Sel(P(Notepad, AppCategory.Unknown)), 0, 65));
        Assert.Empty(allowance.Sample(S(70), true, Sel(P(Notepad, AppCategory.Unknown)), S(5), _ => false));
    }

    [Fact]
    public void Locked_sample_returns_nothing_also_over_the_allowance()
    {
        var allowance = New();
        Assert.Equal([Notepad], Run(allowance, Sel(P(Notepad, AppCategory.Unknown)), 0, 65));
        Assert.Empty(allowance.Sample(S(70), false, Sel(P(Notepad, AppCategory.Unknown)), S(5), _ => true));
    }

    [Fact]
    public void Two_processes_of_one_exe_add_the_interval_once()
    {
        var two = Sel(
            new CountedProcess(new ProcessIdentity(1, T0), Notepad, AppCategory.Unknown, ProbeRole.Foreground, false),
            new CountedProcess(new ProcessIdentity(2, T0), Notepad.ToUpperInvariant(), AppCategory.Unknown, ProbeRole.Focus, false));
        var allowance = New();
        Assert.Empty(Run(allowance, two, 0, 60));
        var over = allowance.Sample(S(65), true, two, S(5), _ => true);
        Assert.Single(over);
    }
}

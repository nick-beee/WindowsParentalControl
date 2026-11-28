using ParentalControl.Domain.Categories;
using ParentalControl.Domain.Sessions;

namespace ParentalControl.Domain.Tests.Sessions;

public class CountedProcessesTests
{
    private static readonly DateTime T0 = new(2026, 11, 27, 8, 0, 0, DateTimeKind.Utc);

    private const string Game = @"C:\Games\game.exe";
    private const string Study = @"C:\Study\study.exe";
    private const string Notepad = @"C:\Windows\notepad.exe";
    private const string Explorer = @"C:\Windows\explorer.exe";
    private const string Dwm = @"C:\Windows\System32\dwm.exe";
    private const string FrameHost = @"C:\Windows\System32\ApplicationFrameHost.exe";
    private const string Calculator = @"C:\Program Files\WindowsApps\Microsoft.WindowsCalculator_1\CalculatorApp.exe";
    private const string Agent = @"C:\Program Files\ParentalControl\ParentalControl.Agent.exe";
    private const string WebView2 = @"C:\Program Files (x86)\Microsoft\EdgeWebView\Application\158.0.4370.45\msedgewebview2.exe";
    private const string FakeWebView2 = @"C:\Users\Kid\Downloads\msedgewebview2.exe";

    private static readonly ProcessIdentity GameP = new(10, T0);
    private static readonly ProcessIdentity StudyP = new(20, T0);
    private static readonly ProcessIdentity NotepadP = new(30, T0);
    private static readonly ProcessIdentity ExplorerP = new(40, T0);
    private static readonly ProcessIdentity DwmP = new(50, T0);
    private static readonly ProcessIdentity AgentP = new(60, T0);
    private static readonly ProcessIdentity WebView2P = new(70, T0);
    private static readonly ProcessIdentity OtherP = new(80, T0);

    private static readonly TrustedWebView2 Trusted = new(@"C:\Program Files (x86)", @"C:\Program Files");

    private static AppCategory Categorize(string path) =>
        path.StartsWith(@"C:\Games\", StringComparison.OrdinalIgnoreCase) ? AppCategory.Games
        : path.StartsWith(@"C:\Study\", StringComparison.OrdinalIgnoreCase) ? AppCategory.Study
        : path.StartsWith(@"C:\Windows\", StringComparison.OrdinalIgnoreCase) ? AppCategory.System
        : path.StartsWith(@"C:\Program Files\ParentalControl\", StringComparison.OrdinalIgnoreCase) ? AppCategory.System
        : AppCategory.Unknown;

    private static SelectionContext Context(
        bool prompt = false,
        ForegroundProcess? last = null,
        Func<ProcessIdentity, bool>? running = null,
        Func<ProcessIdentity, bool>? suspended = null,
        Func<ProcessIdentity, bool>? launched = null) =>
        new(Categorize, @"C:\Windows", AgentByPath, launched ?? (p => p == AgentP), prompt, suspended ?? (_ => false),
            running ?? (_ => true), last);

    private static bool AgentByPath(string path) => string.Equals(path, Agent, StringComparison.OrdinalIgnoreCase);

    private static SampleEntry E(ProbeRole role, ProcessIdentity p, string exe, WebView2Creator? creator = null) =>
        new(role, EntryOutcome.Read, p, exe, creator);

    private static SampleSelection Select(SampleReading reading, SelectionContext? context = null) =>
        CountedProcesses.Select(reading, context ?? Context(), Trusted);

    private static SampleSelection Select(params SampleEntry[] entries) => Select(new SampleReading(entries));

    private static AppCategory[] Cats(SampleSelection s) => s.Categories.OrderBy(c => c).ToArray();

    // ---- window: false samples with the chain under the cursor (final review, item 5)

    private static readonly ProbeWindow GameWindow = new(1, 2, 10);
    private static readonly ProbeWindow ExplorerWindow = new(3, 4, 40);

    private static SampleEntry ReadFake(ProbeRole role, ProbeWindow window) => window.Pid switch
    {
        10 => E(role, GameP, Game),
        40 => E(role, ExplorerP, Explorer),
        _ => new SampleEntry(role, EntryOutcome.Unreadable),
    };

    [Fact]
    public void No_window_sample_reads_the_cursor_entries_only_with_noActivate()
    {
        var with = SampleReading.From(new ProbeSample(5, ProbeSampleKind.NoWindow, Cursor: new ProbeCursor(true, [GameWindow])), ReadFake);
        Assert.True(with.NoForegroundWindow);
        Assert.True(with.CursorNoActivate);
        var entry = Assert.Single(with.Entries);
        Assert.Equal(ProbeRole.Cursor, entry.Role);
        Assert.Equal(Game, entry.ExePath);

        var without = SampleReading.From(new ProbeSample(5, ProbeSampleKind.NoWindow, Cursor: new ProbeCursor(false, [GameWindow])), ReadFake);
        Assert.Empty(without.Entries);
        Assert.Empty(SampleReading.From(new ProbeSample(5, ProbeSampleKind.NoWindow), ReadFake).Entries);
    }

    [Fact]
    public void Window_sample_reads_each_role()
    {
        var sample = new ProbeSample(5, ProbeSampleKind.Window, Foreground: ExplorerWindow, Children: [GameWindow],
            Cursor: new ProbeCursor(false, [GameWindow]));
        var reading = SampleReading.From(sample, ReadFake);
        Assert.False(reading.NoForegroundWindow);
        Assert.Equal([ProbeRole.Foreground, ProbeRole.Child, ProbeRole.Cursor], reading.Entries.Select(e => e.Role));
    }

    [Fact]
    public void Blind_sample_reads_no_entry()
    {
        var reading = SampleReading.From(new ProbeSample(5, ProbeSampleKind.Blind, ProbeBlindReason.Desktop), ReadFake);
        Assert.Empty(reading.Entries);
        Assert.True(reading.ProbeBlind);
    }

    [Fact]
    public void NoActivate_game_under_the_cursor_counts_when_no_window_is_in_front()
    {
        var reading = SampleReading.From(new ProbeSample(5, ProbeSampleKind.NoWindow, Cursor: new ProbeCursor(true, [GameWindow])), ReadFake);
        var s = Select(reading);
        Assert.Equal([AppCategory.Games], Cats(s));
        Assert.Equal(ProbeRole.Cursor, s.Counted[0].Role);
        Assert.Contains(Game, s.ExesToRecord);
        Assert.False(s.Blind);
        Assert.Null(s.NextLastForeground);
    }

    [Fact]
    public void Unreadable_or_ended_cursor_entry_of_a_no_window_sample_gives_no_blind_sample_and_no_item()
    {
        var reading = new SampleReading([
            new SampleEntry(ProbeRole.Cursor, EntryOutcome.Unreadable),
            new SampleEntry(ProbeRole.Cursor, EntryOutcome.Ended)], CursorNoActivate: true, NoForegroundWindow: true);
        var s = Select(reading);
        Assert.False(s.Blind);
        Assert.False(s.EndedItem);
        Assert.Empty(s.Counted);
    }

    [Fact]
    public void Unreadable_cursor_entry_of_a_window_sample_is_still_blind()
    {
        var reading = new SampleReading([
            E(ProbeRole.Foreground, ExplorerP, Explorer),
            new SampleEntry(ProbeRole.Cursor, EntryOutcome.Unreadable)], CursorNoActivate: true);
        Assert.True(Select(reading).Blind);
    }

    [Fact]
    public void Launched_agent_under_the_cursor_of_a_no_window_sample_counts_nothing()
    {
        var reading = new SampleReading([E(ProbeRole.Cursor, AgentP, Agent)], CursorNoActivate: true, NoForegroundWindow: true);
        Assert.Empty(Select(reading).Counted);
    }

    [Fact]
    public void Game_child_in_a_System_window_with_the_focus_on_the_host_counts_in_Games()
    {
        var s = Select(E(ProbeRole.Foreground, NotepadP, Notepad), E(ProbeRole.Child, GameP, Game));
        Assert.Equal([AppCategory.Games], Cats(s));
        Assert.Contains(Game, s.ExesToRecord);
    }

    [Fact]
    public void System_window_in_a_game_counts_in_Games()
    {
        var s = Select(E(ProbeRole.Foreground, GameP, Game), E(ProbeRole.Focus, NotepadP, Notepad), E(ProbeRole.Child, NotepadP, Notepad));
        Assert.Equal([AppCategory.Games], Cats(s));
    }

    [Fact]
    public void Study_window_in_a_game_counts_in_Games_and_Study()
    {
        var s = Select(E(ProbeRole.Foreground, GameP, Game), E(ProbeRole.Focus, StudyP, Study), E(ProbeRole.Child, StudyP, Study));
        Assert.Equal([AppCategory.Games, AppCategory.Study], Cats(s));
        Assert.Equal(2, s.Counted.Count);
    }

    [Fact]
    public void NoActivate_game_under_the_cursor_with_Study_in_front_counts_both()
    {
        var s = Select(new SampleReading([E(ProbeRole.Foreground, StudyP, Study), E(ProbeRole.Cursor, GameP, Game)], CursorNoActivate: true));
        Assert.Equal([AppCategory.Games, AppCategory.Study], Cats(s));
    }

    [Fact]
    public void Normal_game_window_under_the_cursor_with_Study_in_front_counts_Study_only_and_records_the_game()
    {
        var s = Select(new SampleReading([E(ProbeRole.Foreground, StudyP, Study), E(ProbeRole.Cursor, GameP, Game)]));
        Assert.Equal([AppCategory.Study], Cats(s));
        Assert.Contains(Game, s.ExesToRecord);
    }

    [Fact]
    public void Game_inside_a_noActivate_Notepad_under_the_cursor_counts_Games_and_Study()
    {
        var s = Select(new SampleReading(
            [E(ProbeRole.Foreground, StudyP, Study), E(ProbeRole.Cursor, GameP, Game), E(ProbeRole.Cursor, NotepadP, Notepad)],
            CursorNoActivate: true));
        Assert.Equal([AppCategory.Games, AppCategory.Study], Cats(s));
    }

    [Fact]
    public void Game_inside_a_Notepad_without_noActivate_under_the_cursor_counts_Study_only()
    {
        var s = Select(new SampleReading(
            [E(ProbeRole.Foreground, StudyP, Study), E(ProbeRole.Cursor, GameP, Game), E(ProbeRole.Cursor, NotepadP, Notepad)]));
        Assert.Equal([AppCategory.Study], Cats(s));
        Assert.Contains(Game, s.ExesToRecord);
    }

    [Fact]
    public void Trusted_WebView2_in_a_Study_app_counts_Study_only()
    {
        var s = Select(E(ProbeRole.Foreground, StudyP, Study),
            E(ProbeRole.Focus, WebView2P, WebView2, new WebView2Creator(CreatorOutcome.Read, StudyP, Study)),
            E(ProbeRole.Child, WebView2P, WebView2, new WebView2Creator(CreatorOutcome.Read, StudyP, Study)));
        Assert.Equal([AppCategory.Study], Cats(s));
        Assert.Single(s.Counted);
    }

    [Fact]
    public void Trusted_WebView2_popup_of_a_Study_app_in_front_counts_Study()
    {
        var s = Select(E(ProbeRole.Foreground, WebView2P, WebView2, new WebView2Creator(CreatorOutcome.Read, StudyP, Study)));
        Assert.Equal([AppCategory.Study], Cats(s));
        Assert.Equal(ProbeRole.Foreground, s.Counted[0].Role);
    }

    [Fact]
    public void Trusted_WebView2_control_of_a_Games_app_moved_into_Notepad_counts_Games_and_records_the_app()
    {
        var s = Select(E(ProbeRole.Foreground, NotepadP, Notepad),
            E(ProbeRole.Child, WebView2P, WebView2, new WebView2Creator(CreatorOutcome.Read, GameP, Game)));
        Assert.Equal([AppCategory.Games], Cats(s));
        Assert.Contains(Game, s.ExesToRecord);
        Assert.Contains(WebView2, s.ExesToRecord);
    }

    [Fact]
    public void Trusted_WebView2_in_explorer_counts_nothing()
    {
        var s = Select(E(ProbeRole.Foreground, WebView2P, WebView2, new WebView2Creator(CreatorOutcome.Read, ExplorerP, Explorer)));
        Assert.Empty(s.Counted);
        Assert.False(s.Blind);
        Assert.False(s.EndedItem);
    }

    [Fact]
    public void Trusted_WebView2_whose_parent_ended_counts_nothing_and_is_no_item()
    {
        var s = Select(E(ProbeRole.Foreground, WebView2P, WebView2, WebView2Creator.NotAttributed));
        Assert.Empty(s.Counted);
        Assert.False(s.Blind);
        Assert.False(s.EndedItem);
        Assert.Equal([WebView2], s.NotAttributed);
    }

    [Fact]
    public void Trusted_WebView2_without_a_creator_counts_nothing_and_is_not_blind()
    {
        // The start-time test failed: the service gives no creator. Not attributed, never a blind sample.
        var s = Select(E(ProbeRole.Focus, WebView2P, WebView2), E(ProbeRole.Foreground, NotepadP, Notepad));
        Assert.Empty(s.Counted);
        Assert.False(s.Blind);
        Assert.Single(s.NotAttributed);
    }

    [Fact]
    public void WebView2_name_in_the_Downloads_folder_counts_by_its_rule_in_Unknown()
    {
        Assert.False(Trusted.IsTrusted(FakeWebView2));
        var s = Select(E(ProbeRole.Foreground, StudyP, Study), E(ProbeRole.Child, OtherP, FakeWebView2));
        Assert.Equal([AppCategory.Study, AppCategory.Unknown], Cats(s));
        // It counts as itself, not as its parent, and is a suspend candidate (suspend-untrusted-webview2, #48).
        Assert.Contains(FakeWebView2, s.ExesToRecord);
    }

    [Fact]
    public void Trusted_folder_needs_the_file_name_and_the_folder()
    {
        Assert.True(Trusted.IsTrusted(WebView2));
        Assert.True(Trusted.IsTrusted(@"C:\Program Files\Microsoft\EdgeWebView\Application\1.0.0.0\MSEDGEWEBVIEW2.EXE"));
        Assert.False(Trusted.IsTrusted(@"C:\Program Files (x86)\Microsoft\EdgeWebView\Application\1.0.0.0\game.exe"));
        Assert.False(Trusted.IsTrusted(@"C:\Program Files (x86)\Microsoft\EdgeWebView\msedgewebview2.exe"));
        Assert.False(Trusted.IsTrusted(@"C:\Program Files (x86)\Microsoft\EdgeWebView\Application\..\..\x\msedgewebview2.exe"));
    }

    [Fact]
    public void Agent_as_cursor_counts_nothing()
    {
        var s = Select(new SampleReading([E(ProbeRole.Foreground, NotepadP, Notepad), E(ProbeRole.Cursor, AgentP, Agent)], CursorNoActivate: true));
        Assert.Empty(s.Counted);
    }

    [Fact]
    public void Agent_as_a_child_of_Notepad_counts_in_Unknown()
    {
        var s = Select(E(ProbeRole.Foreground, NotepadP, Notepad), E(ProbeRole.Child, AgentP, Agent));
        Assert.Equal([AppCategory.Unknown], Cats(s));
        Assert.True(s.Counted[0].IsAgent);
    }

    [Fact]
    public void Agent_as_creator_of_a_trusted_WebView2_counts_in_Unknown()
    {
        var s = Select(E(ProbeRole.Foreground, WebView2P, WebView2, new WebView2Creator(CreatorOutcome.Read, AgentP, Agent)));
        Assert.Equal([AppCategory.Unknown], Cats(s));
        Assert.True(s.Counted[0].IsAgent);
    }

    // Review of group 4, item 3: the agent exe path counts in Unknown. A WebView2 of the agent that a script moved into
    // another window has the agent as its creator, but no window of the agent is in the sample.
    [Fact]
    public void Moved_agent_WebView2_child_without_an_agent_window_counts_in_Unknown_as_the_agent()
    {
        var s = Select(new SampleReading([
                E(ProbeRole.Foreground, NotepadP, Notepad),
                E(ProbeRole.Child, WebView2P, WebView2, new WebView2Creator(CreatorOutcome.Read, AgentP, Agent))]));
        Assert.Equal([AppCategory.Unknown], Cats(s));
        Assert.Single(s.Counted);
        Assert.True(s.Counted[0].IsAgent);
        Assert.Equal(ProbeRole.Child, s.Counted[0].Role);
    }

    // Review of groups 5 and 6, item 2: only the agent that the service started uses the Agent Window Budget. A WebView2
    // whose creator has the agent exe but is a copy that the child started counts as a normal Unknown exe.
    [Fact]
    public void Moved_WebView2_child_of_a_self_started_agent_counts_in_Unknown_without_the_budget()
    {
        var s = Select(new SampleReading([
                E(ProbeRole.Foreground, NotepadP, Notepad),
                E(ProbeRole.Child, WebView2P, WebView2, new WebView2Creator(CreatorOutcome.Read, OtherP, Agent))]));
        Assert.Equal([AppCategory.Unknown], Cats(s));
        Assert.Single(s.Counted);
        Assert.False(s.Counted[0].IsAgent);
        Assert.Equal(OtherP, s.Counted[0].Process);
    }

    [Fact]
    public void Self_started_agent_with_a_game_drawn_in_it_gets_no_budget_and_the_never_suspended_lock_after_60_seconds()
    {
        // The child starts the agent exe itself (for example with DOTNET_STARTUP_HOOKS) and draws a game in its window.
        var reading = new SampleReading([E(ProbeRole.Foreground, OtherP, Agent)]);
        var context = Context();
        var budget = new AgentWindowBudget();
        // The install folder is protected (ProtectedPrograms), so the copy is never suspended.
        var allowance = new NeverSuspendedAllowance(path => string.Equals(path, Agent, StringComparison.OrdinalIgnoreCase));
        var unlocked = TimeSpan.Zero;
        IReadOnlyList<string> over = [];
        var seconds = 0;
        while (over.Count == 0 && seconds < 3600)
        {
            var s = CountedProcesses.Select(reading, context, Trusted);
            Assert.Equal([AppCategory.Unknown], Cats(s));
            var agentCounted = s.Counted.Any(c => c.IsAgent);
            Assert.False(agentCounted);
            var exempt = budget.Sample(TimeSpan.FromSeconds(seconds), TimeSpan.FromSeconds(1), 1, agentCounted, unlocked: true);
            Assert.Equal(0, exempt);
            unlocked += TimeSpan.FromSeconds(1);
            seconds++;
            over = allowance.Sample(unlocked, true, s, TimeSpan.FromSeconds(1), c => c == AppCategory.Unknown, TimeSpan.FromSeconds(exempt));
        }
        Assert.Equal([Agent], over);
        Assert.InRange(seconds, NeverSuspendedAllowance.AllowedSeconds, NeverSuspendedAllowance.AllowedSeconds + 2);
    }

    [Fact]
    public void Self_started_agent_gets_no_prompt_exemption()
    {
        var s = Select(new SampleReading([E(ProbeRole.Foreground, OtherP, Agent)]), Context(prompt: true));
        Assert.Equal([AppCategory.Unknown], Cats(s));
        Assert.False(s.Counted[0].IsAgent);
    }

    [Fact]
    public void Moved_agent_WebView2_child_uses_the_Agent_Window_Budget_and_then_gets_the_never_suspended_lock()
    {
        var context = Context();
        var reading = new SampleReading([
            E(ProbeRole.Foreground, NotepadP, Notepad),
            E(ProbeRole.Child, WebView2P, WebView2, new WebView2Creator(CreatorOutcome.Read, AgentP, Agent))]);
        var budget = new AgentWindowBudget();
        // The agent is protected by its rule (IsAgent), not by ProtectedPrograms.
        var allowance = new NeverSuspendedAllowance(_ => false);
        var unlocked = TimeSpan.Zero;
        var exemptTotal = 0;
        IReadOnlyList<string> over = [];
        var seconds = 0;
        while (over.Count == 0 && seconds < 3600)
        {
            var s = CountedProcesses.Select(reading, context, Trusted);
            var agentCounted = s.Counted.Any(c => c.IsAgent);
            Assert.True(agentCounted);
            var exempt = budget.Sample(TimeSpan.FromSeconds(seconds), TimeSpan.FromSeconds(1), 1, agentCounted, unlocked: true);
            exemptTotal += exempt;
            unlocked += TimeSpan.FromSeconds(1);
            seconds++;
            over = allowance.Sample(unlocked, true, s, TimeSpan.FromSeconds(1), c => c == AppCategory.Unknown, TimeSpan.FromSeconds(exempt));
        }
        Assert.Equal(AgentWindowBudget.MaxExemptSeconds, exemptTotal);
        Assert.Equal([Agent], over);
        // The budget first, then more than the 60 seconds of the allowance.
        Assert.InRange(seconds, AgentWindowBudget.MaxExemptSeconds + NeverSuspendedAllowance.AllowedSeconds,
            AgentWindowBudget.MaxExemptSeconds + NeverSuspendedAllowance.AllowedSeconds + 2);
    }

    [Fact]
    public void Agent_in_front_during_an_active_prompt_counts_nothing()
    {
        var s = Select(new SampleReading([E(ProbeRole.Foreground, AgentP, Agent)]), Context(prompt: true));
        Assert.Empty(s.Counted);
    }

    [Fact]
    public void Process_with_the_agent_exe_that_is_not_the_launched_agent_counts_in_Unknown_not_in_System()
    {
        // The App Rules put the install folder in System; the agent exe path still counts in Unknown (D5 rule 5).
        var s = Select(E(ProbeRole.Foreground, OtherP, Agent));
        Assert.Equal([AppCategory.Unknown], Cats(s));
        Assert.False(s.Counted[0].IsAgent);
    }

    [Fact]
    public void Self_started_agent_as_cursor_counts_like_a_normal_Unknown_exe()
    {
        Assert.DoesNotContain(Select(new SampleReading([E(ProbeRole.Foreground, StudyP, Study), E(ProbeRole.Cursor, OtherP, Agent)])).Counted,
            c => c.Process == OtherP);
        var s = Select(new SampleReading([E(ProbeRole.Foreground, StudyP, Study), E(ProbeRole.Cursor, OtherP, Agent)], CursorNoActivate: true));
        Assert.Contains(s.Counted, c => c.Process == OtherP && c.Category == AppCategory.Unknown && !c.IsAgent);
    }

    [Fact]
    public void Store_app_counts_the_app_only()
    {
        var calc = new ProcessIdentity(90, T0);
        var s = Select(E(ProbeRole.Foreground, new ProcessIdentity(91, T0), FrameHost), E(ProbeRole.Focus, calc, Calculator), E(ProbeRole.Child, calc, Calculator));
        Assert.Equal([AppCategory.Unknown], Cats(s));
        Assert.Single(s.Counted);
        Assert.Equal(Calculator, s.Counted[0].ExePath);
    }

    [Fact]
    public void Same_process_in_fg_and_focus_counts_once()
    {
        var s = Select(E(ProbeRole.Foreground, GameP, Game), E(ProbeRole.Focus, GameP, Game));
        Assert.Single(s.Counted);
    }

    [Fact]
    public void Ended_focus_entry_keeps_the_fg_and_gives_one_item()
    {
        var s = Select(E(ProbeRole.Foreground, GameP, Game), new SampleEntry(ProbeRole.Focus, EntryOutcome.Ended));
        Assert.Equal([AppCategory.Games], Cats(s));
        Assert.True(s.EndedItem);
        Assert.False(s.Blind);
    }

    [Fact]
    public void Ended_cursor_entry_gives_an_item_only_with_noActivate()
    {
        var entries = new[] { E(ProbeRole.Foreground, StudyP, Study), new SampleEntry(ProbeRole.Cursor, EntryOutcome.Ended) };
        Assert.False(Select(new SampleReading(entries)).EndedItem);
        Assert.True(Select(new SampleReading(entries, CursorNoActivate: true)).EndedItem);
    }

    [Fact]
    public void Read_fg_with_an_Unreadable_child_counts_the_fg_and_is_blind()
    {
        var s = Select(E(ProbeRole.Foreground, StudyP, Study), new SampleEntry(ProbeRole.Child, EntryOutcome.Unreadable));
        Assert.Equal([AppCategory.Study], Cats(s));
        Assert.True(s.Blind);
    }

    [Fact]
    public void Unreadable_cursor_entry_without_noActivate_is_blind()
    {
        var s = Select(new SampleReading([E(ProbeRole.Foreground, StudyP, Study), new SampleEntry(ProbeRole.Cursor, EntryOutcome.Unreadable)]));
        Assert.True(s.Blind);
    }

    [Fact]
    public void Blind_sample_of_the_probe_is_blind_and_counts_nothing()
    {
        var s = Select(new SampleReading([], ProbeBlind: true));
        Assert.True(s.Blind);
        Assert.Empty(s.Counted);
        Assert.Null(s.NextLastForeground);
    }

    [Fact]
    public void Ghost_window_with_a_Read_hung_game_counts_in_Games()
    {
        var s = Select(new SampleReading([E(ProbeRole.Foreground, DwmP, Dwm)], Hung: E(ProbeRole.Foreground, GameP, Game)));
        Assert.Equal([AppCategory.Games], Cats(s));
        Assert.Equal(new ForegroundProcess(GameP, Game), s.NextLastForeground);
        Assert.Contains(Game, s.ExesToRecord);
    }

    [Fact]
    public void Ghost_window_without_hung_keeps_the_game_while_it_runs()
    {
        var last = new ForegroundProcess(GameP, Game);
        var running = Select(new SampleReading([E(ProbeRole.Foreground, DwmP, Dwm)]), Context(last: last, running: p => p == GameP));
        Assert.Equal([AppCategory.Games], Cats(running));
        Assert.Equal(last, running.NextLastForeground);

        var ended = Select(new SampleReading([E(ProbeRole.Foreground, DwmP, Dwm)]), Context(last: last, running: _ => false));
        Assert.Empty(ended.Counted);
        Assert.False(ended.Blind);
        Assert.False(ended.EndedItem);
    }

    [Fact]
    public void Ghost_window_with_an_Ended_hung_entry_is_an_item_without_the_fallback()
    {
        var last = new ForegroundProcess(GameP, Game);
        var s = Select(new SampleReading([E(ProbeRole.Foreground, DwmP, Dwm)], Hung: new SampleEntry(ProbeRole.Foreground, EntryOutcome.Ended)),
            Context(last: last));
        Assert.Empty(s.Counted);
        Assert.True(s.EndedItem);
        Assert.False(s.Blind);
    }

    [Fact]
    public void Ghost_window_with_an_Unreadable_hung_entry_is_blind()
    {
        var s = Select(new SampleReading([E(ProbeRole.Foreground, DwmP, Dwm)], Hung: new SampleEntry(ProbeRole.Foreground, EntryOutcome.Unreadable)),
            Context(last: new ForegroundProcess(GameP, Game)));
        Assert.Empty(s.Counted);
        Assert.True(s.Blind);
    }

    [Fact]
    public void Hung_entry_with_a_fg_that_is_not_dwm_is_ignored()
    {
        // A game that registers the class Ghost after a Study program: the game counts, not Study.
        var s = Select(new SampleReading([E(ProbeRole.Foreground, GameP, Game)], Hung: E(ProbeRole.Foreground, StudyP, Study)),
            Context(last: new ForegroundProcess(StudyP, Study)));
        Assert.Equal([AppCategory.Games], Cats(s));
        Assert.DoesNotContain(Study, s.ExesToRecord);
    }

    [Fact]
    public void Dwm_from_another_folder_is_not_a_ghost()
    {
        var fake = @"C:\Users\Kid\dwm.exe";
        var s = Select(new SampleReading([E(ProbeRole.Foreground, OtherP, fake)], Hung: E(ProbeRole.Foreground, StudyP, Study)));
        Assert.Equal([AppCategory.Unknown], Cats(s));
    }

    [Fact]
    public void Ghost_of_a_suspended_game_counts_nothing()
    {
        var s = Select(new SampleReading([E(ProbeRole.Foreground, DwmP, Dwm)], Hung: E(ProbeRole.Foreground, GameP, Game)),
            Context(suspended: p => p == GameP));
        Assert.Empty(s.Counted);
    }

    // store-package-rules (design Context): the counting needs no change; the resolver gives System for a default
    // Package Rule, and a game below C:\Games\ still counts in Games.
    private const string StoreTerminal = @"C:\Program Files\WindowsApps\Microsoft.WindowsTerminal_1.24.11911.0_x64__8wekyb3d8bbwe\WindowsTerminal.exe";

    private static SampleSelection SelectWithDefaults(params SampleEntry[] entries)
    {
        var rules = CategoryDefaults.Rules(new DefaultRuleFolders(@"C:\Windows", @"C:\Program Files", @"C:\Program Files (x86)",
                @"C:\Program Files\ParentalControl"))
            .Append(new AppRule(100, RuleMatchType.Folder, @"C:\Games\", AppCategory.Games))
            .Concat(CategoryDefaults.PackageRules());
        var resolver = new CategoryResolver(rules, TestFolders.WindowsApps);
        var context = new SelectionContext(path => resolver.Resolve(path).Category, @"C:\Windows", AgentByPath, p => p == AgentP, false,
            _ => false, _ => true, null);
        return CountedProcesses.Select(new SampleReading(entries), context, Trusted);
    }

    [Fact]
    public void Windows_Terminal_in_front_with_the_default_Package_Rule_counts_nothing()
    {
        var selection = SelectWithDefaults(E(ProbeRole.Foreground, OtherP, StoreTerminal));
        Assert.Empty(selection.Counted);
        Assert.Empty(selection.Categories);
    }

    [Fact]
    public void Game_below_C_Games_in_front_still_counts_Games()
    {
        var selection = SelectWithDefaults(E(ProbeRole.Foreground, GameP, Game));
        Assert.Equal([AppCategory.Games], Cats(selection));
    }
}

using System.Reflection;
using ParentalControl.Domain.Categories;

namespace ParentalControl.Domain.Tests.Blocking;

public class BlockedStartDeciderTests
{
    private const string Chrome = @"C:\Program Files\Google\Chrome\Application\chrome.exe";
    private static readonly ProtectedPrograms Protected = new(@"C:\Windows", [@"C:\Program Files\ParentalControl"], new TrustedWebView2(@"C:\Program Files (x86)", @"C:\Program Files"));
    private static readonly DateTime Epoch = new(2026, 11, 26, 8, 0, 0, DateTimeKind.Utc);

    private static readonly CategoryResolver Resolver = new([
        new AppRule(1, RuleMatchType.File, "chrome.exe", AppCategory.Unknown, Exception: RuleException.Block),
        new AppRule(2, RuleMatchType.File, "notepad.exe", AppCategory.Unknown, Exception: RuleException.Block),
        new AppRule(3, RuleMatchType.File, "msedgewebview2.exe", AppCategory.Unknown, Exception: RuleException.Block),
        new AppRule(4, RuleMatchType.File, "game.exe", AppCategory.Games),
        new AppRule(5, RuleMatchType.File, "systool.exe", AppCategory.System, Exception: RuleException.Block),
        new AppRule(6, RuleMatchType.Folder, @"C:\Users\Kid\Downloads\", AppCategory.Unknown, Exception: RuleException.Block),
        new AppRule(7, RuleMatchType.Folder, @"C:\Program Files (x86)\Microsoft\", AppCategory.Unknown, Exception: RuleException.Block),
    ], TestFolders.WindowsApps);

    private static BlockDecision Decide(string? path, double createdAfterEpochSeconds = 5, double detectedAfterCreationSeconds = 1,
        bool restricted = true, BlockParent? parent = null)
    {
        var created = Epoch.AddSeconds(createdAfterEpochSeconds);
        return BlockedStartDecider.Decide(new BlockedStartInput(
            Resolver.Resolve(path), restricted, created, created.AddSeconds(detectedAfterCreationSeconds), Epoch, parent), Protected);
    }

    [Fact]
    public void Start_after_the_epoch_detected_after_1_s_is_closed() =>
        Assert.Equal(BlockDecision.Close, Decide(Chrome));

    [Fact]
    public void Start_detected_after_exactly_10_s_is_closed() =>
        Assert.Equal(BlockDecision.Close, Decide(Chrome, detectedAfterCreationSeconds: 10));

    [Fact]
    public void Start_detected_after_11_s_is_suspended() =>
        Assert.Equal(BlockDecision.Suspend, Decide(Chrome, detectedAfterCreationSeconds: 11));

    [Fact]
    public void Start_before_the_epoch_is_suspended() =>
        Assert.Equal(BlockDecision.Suspend, Decide(Chrome, createdAfterEpochSeconds: -2));

    [Fact]
    public void Start_at_the_epoch_is_suspended() =>
        Assert.Equal(BlockDecision.Suspend, Decide(Chrome, createdAfterEpochSeconds: 0));

    [Fact]
    public void Protected_exe_is_ignored()
    {
        Assert.Equal(BlockDecision.Ignore, Decide(@"C:\Windows\System32\notepad.exe"));
        Assert.Equal(BlockDecision.Ignore, Decide(@"C:\Program Files (x86)\Microsoft\EdgeWebView\Application\1\msedgewebview2.exe"));
    }

    // suspend-untrusted-webview2 (#48): a copy of msedgewebview2.exe below a blocked folder is a Blocked Start; the
    // Trusted WebView2 Runtime below a blocked folder is not.
    [Fact]
    public void Untrusted_WebView2_copy_in_a_blocked_folder_is_closed()
    {
        Assert.Equal(BlockDecision.Close, Decide(@"C:\Users\Kid\Downloads\wv\msedgewebview2.exe"));
        Assert.Equal(BlockDecision.Suspend, Decide(@"C:\Users\Kid\Downloads\wv\msedgewebview2.exe", detectedAfterCreationSeconds: 11));
        Assert.Equal(BlockDecision.Ignore, Decide(@"C:\Program Files (x86)\Microsoft\EdgeWebView\Application\131.0\msedgewebview2.exe"));
    }

    [Fact]
    public void Blocked_notepad_outside_the_Windows_folder_is_closed() =>
        Assert.Equal(BlockDecision.Close, Decide(@"C:\Users\Kid\Downloads\notepad.exe"));

    [Fact]
    public void Unrestricted_session_is_ignored() =>
        Assert.Equal(BlockDecision.Ignore, Decide(Chrome, restricted: false));

    [Fact]
    public void Null_path_is_ignored() => Assert.Equal(BlockDecision.Ignore, Decide(null));

    [Fact]
    public void Exe_without_a_block_is_ignored()
    {
        Assert.Equal(BlockDecision.Ignore, Decide(@"C:\Games\game.exe"));
        Assert.Equal(BlockDecision.Ignore, Decide(@"C:\Users\Kid\other.exe"));
    }

    [Fact]
    public void Blocked_System_rule_is_ignored() => Assert.Equal(BlockDecision.Ignore, Decide(@"C:\Tools\systool.exe"));

    [Fact]
    public void New_process_of_a_blocked_browser_that_ran_before_the_epoch_is_suspended() =>
        Assert.Equal(BlockDecision.Suspend, Decide(Chrome, parent: new BlockParent(100, Epoch.AddMinutes(-30), IsBlockedProgram: true)));

    [Fact]
    public void Parent_that_started_at_the_epoch_is_old() =>
        Assert.Equal(BlockDecision.Suspend, Decide(Chrome, parent: new BlockParent(100, Epoch, IsBlockedProgram: true)));

    [Fact]
    public void Reused_parent_pid_with_a_later_start_time_does_not_match() =>
        // The pid of the old browser now belongs to a process that started after the new process: no match.
        Assert.Equal(BlockDecision.Close, Decide(Chrome, createdAfterEpochSeconds: 5,
            parent: new BlockParent(100, Epoch.AddSeconds(6), IsBlockedProgram: true)));

    [Fact]
    public void New_process_whose_parent_is_a_Blocked_Start_is_closed() =>
        Assert.Equal(BlockDecision.Close, Decide(Chrome, createdAfterEpochSeconds: 5,
            parent: new BlockParent(100, Epoch.AddSeconds(4), IsBlockedProgram: true)));

    [Fact]
    public void Old_parent_that_is_not_blocked_does_not_matter() =>
        Assert.Equal(BlockDecision.Close, Decide(Chrome, parent: new BlockParent(100, Epoch.AddHours(-2), IsBlockedProgram: false)));

    // Spec: Process data for a block is untrusted. The decider has no command line input.

    [Fact]
    public void Decider_input_has_no_command_line()
    {
        var names = typeof(BlockedStartInput).GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.Name).ToList();
        Assert.Equal(["Resolution", "IsRestrictedSession", "CreatedUtc", "DetectedUtc", "BlockEpochUtc", "Parent"], names);
        Assert.Single(typeof(BlockedStartDecider).GetMethods(BindingFlags.Public | BindingFlags.Static), m => m.Name == "Decide");
    }

    // store-package-rules, design D4: a blocked file rule still blocks a Store exe; a System Package Rule alone does not.
    private const string StoreNotepad = @"C:\Program Files\WindowsApps\Microsoft.WindowsNotepad_11.2609.11.0_x64__8wekyb3d8bbwe\Notepad\Notepad.exe";
    private static readonly AppRule NotepadPackage = new(20, RuleMatchType.Package, "Microsoft.WindowsNotepad_8wekyb3d8bbwe", AppCategory.System);

    private static BlockDecision DecideWith(CategoryResolver resolver, string path)
    {
        var created = Epoch.AddSeconds(5);
        return BlockedStartDecider.Decide(new BlockedStartInput(
            resolver.Resolve(path), true, created, created.AddSeconds(1), Epoch, null), Protected);
    }

    [Fact]
    public void Blocked_file_rule_closes_the_Store_Notepad_also_with_the_System_Package_Rule()
    {
        var resolver = new CategoryResolver([
            new AppRule(1, RuleMatchType.File, "Notepad.exe", AppCategory.Unknown, Exception: RuleException.Block),
            NotepadPackage,
        ], TestFolders.WindowsApps);
        Assert.Equal(BlockDecision.Close, DecideWith(resolver, StoreNotepad));
        // The stub below C:\Windows stays protected.
        Assert.Equal(BlockDecision.Ignore, DecideWith(resolver, @"C:\Windows\System32\notepad.exe"));
    }

    [Fact]
    public void System_Package_Rule_alone_is_ignored()
    {
        var resolver = new CategoryResolver([NotepadPackage], TestFolders.WindowsApps);
        Assert.Equal(BlockDecision.Ignore, DecideWith(resolver, StoreNotepad));
    }
}

public class SilentStartClassifierTests
{
    [Fact]
    public void Edge_Startup_Boost_is_silent_and_counts_as_a_start()
    {
        var kind = SilentStartClassifier.Classify(
            "\"C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe\" --no-startup-window --win-session-start /prefetch:5");
        Assert.True(kind.IsSilent);
        Assert.False(kind.IsSubProcess);
    }

    [Fact]
    public void Chrome_renderer_is_a_silent_sub_process()
    {
        var kind = SilentStartClassifier.Classify(
            "\"C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe\" --type=renderer --lang=de --renderer-client-id=7 /prefetch:1");
        Assert.True(kind.IsSilent);
        Assert.True(kind.IsSubProcess);
    }

    [Fact]
    public void Normal_start_is_not_silent() =>
        Assert.Equal(new StartKind(false, false),
            SilentStartClassifier.Classify("\"C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe\""));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Empty_command_line_is_not_silent(string? commandLine) =>
        Assert.Equal(new StartKind(false, false), SilentStartClassifier.Classify(commandLine));

    [Fact]
    public void Flag_inside_a_URL_argument_is_not_silent() =>
        Assert.False(SilentStartClassifier.Classify("chrome.exe https://example.com/?q=--no-startup-window").IsSilent);

    [Fact]
    public void Flag_text_inside_a_quoted_argument_with_spaces_is_not_silent() =>
        Assert.False(SilentStartClassifier.Classify("chrome.exe \"see --no-startup-window here\"").IsSilent);

    [Fact]
    public void Quoted_flag_and_upper_case_are_silent()
    {
        Assert.True(SilentStartClassifier.Classify("msedge.exe \"--no-startup-window\"").IsSilent);
        Assert.True(SilentStartClassifier.Classify("chrome.exe --TYPE=gpu-process").IsSilent);
    }

    [Fact]
    public void Firefox_content_process_is_a_sub_process_but_not_silent()
    {
        var kind = SilentStartClassifier.Classify("\"C:\\Program Files\\Mozilla Firefox\\firefox.exe\" -contentproc -childID 1 -isForBrowser 8 tab");
        Assert.False(kind.IsSilent);
        Assert.True(kind.IsSubProcess);
    }
}

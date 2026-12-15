namespace ParentalControl.Domain.Categories;

/// <summary>The result of <see cref="CategoryDefaults.PlanBlockedBrowserSeed"/>: the rules to insert and the rule ids to block.</summary>
public sealed record BlockedBrowserSeedPlan(IReadOnlyList<AppRule> ToInsert, IReadOnlyList<long> ToBlock);

/// <summary>The folders of this computer that the default rules use.</summary>
public sealed record DefaultRuleFolders(string WindowsFolder, string ProgramFiles, string ProgramFilesX86, string InstallFolder);

/// <summary>
/// The default Category Limits and the default App Rules. The service writes them one time,
/// on the first start of the version that has categories.
/// </summary>
public static class CategoryDefaults
{
    public const int WeekdayMinutes = 120;
    public const int WeekendMinutes = 180;

    public static IReadOnlyDictionary<AppCategory, DailyLimit> Limits { get; } = new Dictionary<AppCategory, DailyLimit>
    {
        [AppCategory.Games] = new(WeekdayMinutes, WeekendMinutes),
        [AppCategory.Video] = new(WeekdayMinutes, WeekendMinutes),
        [AppCategory.Social] = new(WeekdayMinutes, WeekendMinutes),
        [AppCategory.Unknown] = new(WeekdayMinutes, WeekendMinutes),
        [AppCategory.Study] = DailyLimit.None,
        [AppCategory.Creative] = DailyLimit.None,
        [AppCategory.System] = DailyLimit.None,
        [AppCategory.Browser] = DailyLimit.None,
    };

    /// <summary>The default rules, without ids (Id = 0). The patterns are in their stored form.</summary>
    public static IReadOnlyList<AppRule> Rules(DefaultRuleFolders folders)
    {
        var rules = new List<AppRule>();

        void Folder(string path, AppCategory category)
        {
            var pattern = AppRule.NormalizePattern(RuleMatchType.Folder, path);
            if (pattern is not null && !rules.Any(r => r.MatchType == RuleMatchType.Folder &&
                                                       string.Equals(r.Pattern, pattern, StringComparison.OrdinalIgnoreCase)))
                rules.Add(new AppRule(0, RuleMatchType.Folder, pattern, category));
        }

        void File(string name, AppCategory category) =>
            rules.Add(new AppRule(0, RuleMatchType.File, name, category));

        Folder(folders.WindowsFolder, AppCategory.System);
        Folder(folders.InstallFolder, AppCategory.System);

        Folder(folders.ProgramFilesX86 + @"\Steam\steamapps\common", AppCategory.Games);
        Folder(folders.ProgramFiles + @"\Steam\steamapps\common", AppCategory.Games);
        Folder(folders.ProgramFiles + @"\Epic Games", AppCategory.Games);
        Folder(folders.ProgramFilesX86 + @"\Epic Games", AppCategory.Games);
        Folder(SystemDrive(folders.WindowsFolder) + @"\Riot Games", AppCategory.Games);
        File("RobloxPlayerBeta.exe", AppCategory.Games);
        File("Minecraft.Windows.exe", AppCategory.Games);
        File("MinecraftLauncher.exe", AppCategory.Games);

        File("WINWORD.EXE", AppCategory.Study);
        File("EXCEL.EXE", AppCategory.Study);
        File("POWERPNT.EXE", AppCategory.Study);
        File("ONENOTE.EXE", AppCategory.Study);

        return rules;
    }

    /// <summary>
    /// The file names of the default blocked browsers. Each one is a file rule in the category Browser with
    /// <see cref="RuleException.Inherit"/>, and Browser is Blocked by default (category-allow-deny, design D5).
    /// <c>firefox.exe</c> covers Tor Browser, and <c>opera.exe</c> covers Opera GX. There is no rule for
    /// <c>launcher.exe</c>: many game launchers have this name.
    /// </summary>
    public static IReadOnlyList<string> BlockedBrowsers { get; } =
    [
        "chrome.exe", "firefox.exe", "msedge.exe", "opera.exe", "brave.exe", "vivaldi.exe", "browser.exe", "iexplore.exe",
        "chromium.exe", "waterfox.exe", "librewolf.exe", "floorp.exe", "palemoon.exe", "thorium.exe", "DuckDuckGo.exe",
    ];

    /// <summary>
    /// True for a file rule whose pattern is one of <see cref="BlockedBrowsers"/> (letter case ignored). The admin UI
    /// marks these rules as default browsers. A folder rule is never a default browser.
    /// </summary>
    public static bool IsBlockedBrowser(RuleMatchType matchType, string pattern) =>
        matchType == RuleMatchType.File && BlockedBrowsers.Contains(pattern, StringComparer.OrdinalIgnoreCase);

    /// <summary>The default blocked browser rules, without ids (Id = 0).</summary>
    public static IReadOnlyList<AppRule> BlockedBrowserRules() =>
        BlockedBrowsers.Select(name => new AppRule(0, RuleMatchType.File, name, AppCategory.Browser)).ToList();

    /// <summary>
    /// The one-time seed of the default blocked browsers on a database with <paramref name="existing"/> rules.
    /// A new rule for each browser without a file rule; the exception <see cref="RuleException.Block"/> on each existing
    /// file rule outside Browser with the same pattern (letter case ignored), which keeps its category and App Limit. A
    /// System rule keeps no block, because a block on System is not valid.
    /// </summary>
    public static BlockedBrowserSeedPlan PlanBlockedBrowserSeed(IEnumerable<AppRule> existing)
    {
        var fileRules = existing.Where(r => r.MatchType == RuleMatchType.File).ToList();
        var insert = new List<AppRule>();
        var block = new List<long>();
        foreach (var rule in BlockedBrowserRules())
        {
            var match = fileRules.FirstOrDefault(r => string.Equals(r.Pattern, rule.Pattern, StringComparison.OrdinalIgnoreCase));
            if (match is null)
                insert.Add(rule);
            else if (match.Exception != RuleException.Block && match.Category is not (AppCategory.System or AppCategory.Browser))
                block.Add(match.Id);
        }
        return new BlockedBrowserSeedPlan(insert, block);
    }

    /// <summary>
    /// The one-time migration of the block switch to the Rule Exceptions (category-allow-deny, design D6). It changes no
    /// Effective Block and no limit of a rule. The input has each rule with the exception of its block switch
    /// (<see cref="RuleExceptions.FromBlockSwitch"/>); the result has the same rules in the same order. Only a default
    /// browser rule in its seed state (Unknown, blocked, no App Limit) changes: it moves to Browser with
    /// <see cref="RuleException.Inherit"/>. A browser rule that the parent changed stays where it is.
    /// </summary>
    /// <param name="browserMode">
    /// The stored mode of Browser. If it is Allowed (a Policy Server on which the parent allowed the browsers, and a PC
    /// before this change that pairs), no rule moves, because the move would end its block.
    /// </param>
    public static IReadOnlyList<AppRule> PlanCategoryModeMigration(IEnumerable<AppRule> rules, CategoryMode browserMode = CategoryMode.Blocked) =>
        rules.Select(r => browserMode == CategoryMode.Blocked && IsBlockedBrowser(r.MatchType, r.Pattern)
                          && r is { Category: AppCategory.Unknown, Exception: RuleException.Block } && r.AppLimit is null or { IsNone: true }
                ? r with { Category = AppCategory.Browser, Exception = RuleException.Inherit }
                : r)
            .ToList();

    /// <summary>
    /// The Package Family Names of the default Package Rules and their categories (store-package-rules, design D5).
    /// Windows 11 ships these inbox apps as Store packages below WindowsApps, so the Windows folder rule does not cover
    /// them. Microsoft Store (it installs games), Xbox, the video apps and the games get no default rule.
    /// </summary>
    public static IReadOnlyList<(string FamilyName, AppCategory Category)> Packages { get; } =
    [
        ("Microsoft.WindowsNotepad_8wekyb3d8bbwe", AppCategory.System),                // Notepad.exe
        ("Microsoft.WindowsTerminal_8wekyb3d8bbwe", AppCategory.System),               // WindowsTerminal.exe
        ("MicrosoftWindows.Client.WebExperience_cw5n1h2txyewy", AppCategory.System),   // WidgetBoard.exe (Widgets board)
        ("Microsoft.WindowsCalculator_8wekyb3d8bbwe", AppCategory.System),             // CalculatorApp.exe
        ("Microsoft.ScreenSketch_8wekyb3d8bbwe", AppCategory.System),                  // SnippingTool.exe
        ("Microsoft.WindowsAlarms_8wekyb3d8bbwe", AppCategory.System),                 // Time.exe (Clock)
        ("Microsoft.Paint_8wekyb3d8bbwe", AppCategory.Creative),                       // mspaint.exe
    ];

    /// <summary>The default Package Rules, without ids (Id = 0), no App Limit and no block.</summary>
    public static IReadOnlyList<AppRule> PackageRules() =>
        Packages.Select(p => new AppRule(0, RuleMatchType.Package, p.FamilyName, p.Category)).ToList();

    /// <summary>
    /// The one-time seed of the default Package Rules on a database with <paramref name="existing"/> rules: each default
    /// rule without an existing Package Rule of the same family name (letter case ignored). It never changes an
    /// existing rule, so a category that the parent set stays.
    /// </summary>
    public static IReadOnlyList<AppRule> PlanPackageSeed(IEnumerable<AppRule> existing)
    {
        var present = new HashSet<string>(
            existing.Where(r => r.MatchType == RuleMatchType.Package)
                .Select(r => AppRule.NormalizePattern(RuleMatchType.Package, r.Pattern) ?? r.Pattern),
            StringComparer.OrdinalIgnoreCase);
        return PackageRules().Where(r => !present.Contains(r.Pattern)).ToList();
    }

    /// <summary>The drive root of a folder, for example "C:" for "C:\Windows".</summary>
    private static string SystemDrive(string folder)
    {
        var canonical = WindowsPath.Canonicalize(folder);
        if (canonical is null || canonical.Length < 2 || canonical[1] != ':')
            return "C:";
        return canonical[..2];
    }
}

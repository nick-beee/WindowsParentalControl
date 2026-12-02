using ParentalControl.Domain.Categories;

namespace ParentalControl.Domain.Tests.Usage;

// app-identity task 1.2: spec app-categories "Parent edits categories and rules in the web admin" (the rule of an App
// Usage row), and spec app-categories "Exe data is untrusted" (the App Name never matches a rule).
public class AppRuleTargetTests
{
    private static readonly AppFolders Folders = AppFolders.Defaults;
    private static readonly AppRule[] NoRules = [];
    private const string MinecraftPath = @"C:\Program Files\WindowsApps\Microsoft.MinecraftUWP_1.21.4401.0_x64__8WEKYB3D8BBWE\Minecraft.Windows.exe";
    private const string BeachBuggyPath = @"C:\Program Files (x86)\Steam\steamapps\common\Beach Buggy Racing 2\Game_x64.exe";

    // Scenario "Add a rule from the App Usage table".
    [Fact]
    public void A_row_without_a_package_and_a_game_folder_gets_a_file_rule()
    {
        var target = AppRuleTarget.For("RobloxPlayerBeta.exe", @"C:\Users\Kid\AppData\Local\Roblox\Versions\version-1\RobloxPlayerBeta.exe", Folders, NoRules);
        Assert.Equal(new AppRuleTarget(RuleMatchType.File, "RobloxPlayerBeta.exe"), target);
        Assert.Equal("file", target.MatchTypeName);
    }

    // Scenario "Add a rule for a game with a generic exe name".
    [Fact]
    public void A_Steam_row_gets_a_folder_rule_for_its_game_folder()
    {
        var target = AppRuleTarget.For("Game_x64.exe",
            @"C:\Program Files (x86)\Steam\steamapps\common\Beach Buggy Racing 2\Game_x64.exe", Folders, NoRules);
        Assert.Equal(new AppRuleTarget(RuleMatchType.Folder, @"C:\Program Files (x86)\Steam\steamapps\common\Beach Buggy Racing 2\"), target);
        Assert.Equal("folder", target.MatchTypeName);
        Assert.Null(AppRule.Validate(target.MatchType, target.Pattern, AppCategory.Games, null));
        Assert.Equal(target.Pattern, AppRule.NormalizePattern(target.MatchType, target.Pattern));

        // The rule matches the game, and another game with the same exe name keeps its category.
        var resolver = new CategoryResolver([new AppRule(1, target.MatchType, target.Pattern, AppCategory.Games)], Folders.WindowsAppsFolder);
        Assert.Equal(AppCategory.Games, resolver.Resolve(@"C:\Program Files (x86)\Steam\steamapps\common\Beach Buggy Racing 2\Game_x64.exe").Category);
        Assert.Equal(AppCategory.Unknown, resolver.Resolve(@"C:\Games\Other\Game_x64.exe").Category);
    }

    // Scenario "Add a rule for a Store app from the App Usage table".
    [Fact]
    public void A_Store_row_gets_a_Package_Rule()
    {
        var target = AppRuleTarget.For("Minecraft.Windows.exe",
            @"C:\Program Files\WindowsApps\Microsoft.MinecraftUWP_1.21.4401.0_x64__8WEKYB3D8BBWE\Minecraft.Windows.exe", Folders, NoRules);
        Assert.Equal(new AppRuleTarget(RuleMatchType.Package, "Microsoft.MinecraftUWP_8wekyb3d8bbwe"), target);
        Assert.Equal("package", target.MatchTypeName);
        Assert.Null(AppRule.Validate(target.MatchType, target.Pattern, AppCategory.Games, null));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(@"steamapps\common\Beach Buggy Racing 2\Game_x64.exe")]
    public void A_null_or_relative_path_gives_the_file_rule(string? path) =>
        Assert.Equal(new AppRuleTarget(RuleMatchType.File, "Game_x64.exe"), AppRuleTarget.For("Game_x64.exe", path, Folders, NoRules));

    [Fact]
    public void A_process_name_without_exe_gets_exe() =>
        Assert.Equal(new AppRuleTarget(RuleMatchType.File, "roblox.exe"), AppRuleTarget.For("roblox", null, Folders, NoRules));

    [Fact]
    public void FindRule_needs_the_same_match_type_and_pattern()
    {
        var target = new AppRuleTarget(RuleMatchType.Folder, @"C:\Program Files (x86)\Steam\steamapps\common\Beach Buggy Racing 2\");
        AppRule[] rules =
        [
            new(1, RuleMatchType.File, "Game_x64.exe", AppCategory.Video),
            new(2, RuleMatchType.Folder, @"C:\Program Files (x86)\Steam\steamapps\common\", AppCategory.Games),
            new(3, RuleMatchType.Folder, @"c:\program files (x86)\steam\steamapps\common\beach buggy racing 2", AppCategory.Creative),
        ];
        Assert.Equal(3, target.FindRule(rules)?.Id);
        Assert.Equal(1, new AppRuleTarget(RuleMatchType.File, "game_x64.EXE").FindRule(rules)?.Id);
        Assert.Null(new AppRuleTarget(RuleMatchType.Package, "Microsoft.MinecraftUWP_8wekyb3d8bbwe").FindRule(rules));
    }

    // Scenario "App Name that looks like a rule": the category comes from the path and the file name only.
    [Fact]
    public void An_App_Name_never_matches_a_rule()
    {
        var path = @"C:\Users\Kid\Downloads\setup.exe";
        var appName = AppNameResolver.Resolve(path, Folders, (_, _) => null, _ => new ExeVersionNames("Microsoft Word", null));
        Assert.Equal("Microsoft Word", appName);
        var resolver = new CategoryResolver([new AppRule(1, RuleMatchType.File, "WINWORD.EXE", AppCategory.Study)], Folders.WindowsAppsFolder);
        Assert.Equal(AppCategory.Unknown, resolver.Resolve(path).Category);
        Assert.Equal(new AppRuleTarget(RuleMatchType.File, "setup.exe"), AppRuleTarget.For("setup.exe", path, Folders, NoRules));
    }

    // Scenario "A file-name rule for the exe exists": the default file rule Minecraft.Windows.exe -> Games decides the
    // category before each Package Rule, so the target is that file rule and not a new Package Rule.
    [Fact]
    public void A_file_rule_for_the_exe_of_a_Store_row_is_the_target()
    {
        AppRule[] rules =
        [
            new(1, RuleMatchType.Package, "Microsoft.MinecraftUWP_8wekyb3d8bbwe", AppCategory.Creative),
            new(2, RuleMatchType.File, " minecraft.windows.EXE ", AppCategory.Games),
        ];
        var target = AppRuleTarget.For("Minecraft.Windows.exe", MinecraftPath, Folders, rules);
        Assert.Equal(new AppRuleTarget(RuleMatchType.File, "minecraft.windows.EXE"), target);
        Assert.Equal(2, target.FindRule(rules)?.Id);
        // The row shows the category that the resolver gives the exe.
        var resolver = new CategoryResolver(rules, Folders.WindowsAppsFolder);
        Assert.Equal(resolver.Resolve(MinecraftPath).Rule, target.FindRule(rules));

        // The assign changes that rule, and the next use of the exe counts for the new category.
        AppRule[] assigned = [rules[0], rules[1] with { Category = AppCategory.Video }];
        Assert.Equal(AppCategory.Video, new CategoryResolver(assigned, Folders.WindowsAppsFolder).Resolve(MinecraftPath).Category);
    }

    // An older file rule Game_x64.exe decides the category of each game with that exe name, so the target is that file
    // rule and not a new folder rule for the game folder, which would have no effect.
    [Fact]
    public void A_file_rule_for_the_exe_of_a_Steam_row_is_the_target()
    {
        AppRule[] rules =
        [
            new(4, RuleMatchType.Folder, @"C:\Program Files (x86)\Steam\steamapps\common\Beach Buggy Racing 2\", AppCategory.Creative),
            new(7, RuleMatchType.File, "Game_x64.exe", AppCategory.Games),
            new(9, RuleMatchType.File, "GAME_X64.EXE", AppCategory.Study),
        ];
        var target = AppRuleTarget.For("Game_x64.exe", BeachBuggyPath, Folders, rules);
        Assert.Equal(new AppRuleTarget(RuleMatchType.File, "Game_x64.exe"), target);
        // Of two file rules with the same pattern, the lowest id decides, as in the resolver.
        Assert.Equal(7, target.FindRule(rules)?.Id);
        Assert.Equal(new CategoryResolver(rules, Folders.WindowsAppsFolder).Resolve(BeachBuggyPath).Rule, target.FindRule(rules));
    }

    // Without a file rule for the exe, the target stays the Package Rule or the folder rule, also if other file rules exist.
    [Fact]
    public void Without_a_file_rule_for_the_exe_the_target_is_the_package_or_the_folder()
    {
        AppRule[] rules =
        [
            new(1, RuleMatchType.File, "RobloxPlayerBeta.exe", AppCategory.Games),
            new(2, RuleMatchType.File, "Game_x64", AppCategory.Games), // no ".exe": it never matches Game_x64.exe
            new(3, RuleMatchType.Folder, @"C:\Program Files (x86)\Steam\steamapps\common\", AppCategory.Games),
        ];
        Assert.Equal(new AppRuleTarget(RuleMatchType.Package, "Microsoft.MinecraftUWP_8wekyb3d8bbwe"),
            AppRuleTarget.For("Minecraft.Windows.exe", MinecraftPath, Folders, rules));
        var steam = AppRuleTarget.For("Game_x64.exe", BeachBuggyPath, Folders, rules);
        Assert.Equal(new AppRuleTarget(RuleMatchType.Folder, @"C:\Program Files (x86)\Steam\steamapps\common\Beach Buggy Racing 2\"), steam);
        Assert.Null(steam.FindRule(rules));
        Assert.Equal(new AppRuleTarget(RuleMatchType.File, "RobloxPlayerBeta.exe"), AppRuleTarget.For("RobloxPlayerBeta", null, Folders, rules));
    }

    // The default file rule of Minecraft makes a Store row of Minecraft a file target on a new install.
    [Fact]
    public void The_default_file_rule_of_Minecraft_is_the_target_of_its_Store_row()
    {
        var folders = new DefaultRuleFolders(@"C:\Windows", @"C:\Program Files", @"C:\Program Files (x86)", @"C:\Program Files\ParentalControl");
        var defaults = CategoryDefaults.Rules(folders).Concat(CategoryDefaults.PackageRules()).Select((r, i) => r with { Id = i + 1 }).ToList();
        var target = AppRuleTarget.For("Minecraft.Windows.exe", MinecraftPath, Folders, defaults);
        Assert.Equal(RuleMatchType.File, target.MatchType);
        Assert.Equal(AppCategory.Games, target.FindRule(defaults)?.Category);
    }
}

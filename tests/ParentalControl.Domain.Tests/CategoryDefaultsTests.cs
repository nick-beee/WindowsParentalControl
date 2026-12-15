using ParentalControl.Domain.Categories;

namespace ParentalControl.Domain.Tests;

public class CategoryDefaultsTests
{
    private static readonly DefaultRuleFolders Folders = new(
        @"C:\Windows", @"C:\Program Files", @"C:\Program Files (x86)", @"C:\Program Files\ParentalControl");

    [Theory]
    [InlineData(AppCategory.Games)]
    [InlineData(AppCategory.Video)]
    [InlineData(AppCategory.Social)]
    [InlineData(AppCategory.Unknown)]
    public void Limited_categories_get_120_on_weekdays_and_180_on_weekends(AppCategory category) =>
        Assert.Equal(new DailyLimit(120, 180), CategoryDefaults.Limits[category]);

    [Theory]
    [InlineData(AppCategory.Study)]
    [InlineData(AppCategory.Creative)]
    [InlineData(AppCategory.System)]
    [InlineData(AppCategory.Browser)]
    public void Other_categories_have_no_limit(AppCategory category) =>
        Assert.True(CategoryDefaults.Limits[category].IsNone);

    [Fact]
    public void Every_category_has_a_default_limit() =>
        Assert.Equal(AppCategories.All.Count, CategoryDefaults.Limits.Count);

    [Theory]
    [InlineData(@"C:\Program Files (x86)\Steam\steamapps\common\Portal 2\portal2.exe", AppCategory.Games)]
    [InlineData(@"C:\Program Files\Epic Games\Fortnite\FortniteClient-Win64-Shipping.exe", AppCategory.Games)]
    [InlineData(@"C:\Riot Games\League of Legends\LeagueClient.exe", AppCategory.Games)]
    [InlineData(@"C:\Users\Kid\AppData\Local\Roblox\Versions\v1\RobloxPlayerBeta.exe", AppCategory.Games)]
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft.MinecraftUWP\Minecraft.Windows.exe", AppCategory.Games)]
    [InlineData(@"C:\Program Files\Microsoft Office\root\Office16\WINWORD.EXE", AppCategory.Study)]
    [InlineData(@"C:\Program Files\Microsoft Office\root\Office16\excel.exe", AppCategory.Study)]
    [InlineData(@"C:\Windows\explorer.exe", AppCategory.System)]
    [InlineData(@"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe", AppCategory.System)]
    [InlineData(@"C:\Program Files\ParentalControl\agent\ParentalControl.Agent.exe", AppCategory.System)]
    [InlineData(@"C:\Program Files (x86)\Steam\steam.exe", AppCategory.Unknown)]
    [InlineData(@"C:\Users\Kid\Downloads\new.exe", AppCategory.Unknown)]
    public void Default_rules_resolve_known_programs(string exePath, AppCategory expected)
    {
        var resolver = new CategoryResolver(CategoryDefaults.Rules(Folders), TestFolders.WindowsApps);
        Assert.Equal(expected, resolver.Resolve(exePath).Category);
    }

    [Fact]
    public void Default_rules_have_valid_patterns_and_no_App_Limit()
    {
        foreach (var rule in CategoryDefaults.Rules(Folders))
        {
            Assert.Null(AppRule.Validate(rule.MatchType, rule.Pattern, rule.Category, rule.AppLimit));
            Assert.Equal(rule.Pattern, AppRule.NormalizePattern(rule.MatchType, rule.Pattern));
            Assert.Null(rule.AppLimit);
        }
    }

    [Fact]
    public void Default_rules_have_no_duplicate_pattern()
    {
        var rules = CategoryDefaults.Rules(Folders);
        var keys = rules.Select(r => (r.MatchType, r.Pattern.ToUpperInvariant())).ToList();
        Assert.Equal(keys.Count, keys.Distinct().Count());
    }

    // store-package-rules, design D5: the default Package Rules and their one-time seed.

    [Theory]
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft.WindowsNotepad_11.2609.11.0_x64__8wekyb3d8bbwe\Notepad\Notepad.exe", AppCategory.System)]
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft.WindowsTerminal_1.24.11911.0_x64__8wekyb3d8bbwe\WindowsTerminal.exe", AppCategory.System)]
    [InlineData(@"C:\Program Files\WindowsApps\MicrosoftWindows.Client.WebExperience_526.28801.60.0_x64__cw5n1h2txyewy\WidgetBoard.exe", AppCategory.System)]
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft.WindowsCalculator_11.2410.0.0_x64__8wekyb3d8bbwe\CalculatorApp.exe", AppCategory.System)]
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft.ScreenSketch_11.2410.27.0_x64__8wekyb3d8bbwe\SnippingTool\SnippingTool.exe", AppCategory.System)]
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft.WindowsAlarms_11.2410.6.0_x64__8wekyb3d8bbwe\Time.exe", AppCategory.System)]
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft.Paint_11.2410.28.0_x64__8wekyb3d8bbwe\PaintApp\mspaint.exe", AppCategory.Creative)]
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft.MinecraftUWP_1.21.0.0_x64__8wekyb3d8bbwe\Minecraft.Windows.exe", AppCategory.Games)]
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft.WindowsStore_22410.1401.3.0_x64__8wekyb3d8bbwe\WinStore.App.exe", AppCategory.Unknown)]
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft.GamingApp_2410.1001.11.0_x64__8wekyb3d8bbwe\XboxPcApp.exe", AppCategory.Unknown)]
    [InlineData(@"C:\Users\Kid\Downloads\Notepad.exe", AppCategory.Unknown)]
    public void Default_rules_with_Package_Rules_resolve_Store_apps(string exePath, AppCategory expected)
    {
        var resolver = new CategoryResolver(CategoryDefaults.Rules(Folders).Concat(CategoryDefaults.PackageRules()), TestFolders.WindowsApps);
        Assert.Equal(expected, resolver.Resolve(exePath).Category);
    }

    [Fact]
    public void Default_Package_Rules_are_valid_unique_and_without_App_Limit_or_block()
    {
        var rules = CategoryDefaults.PackageRules();
        Assert.Equal(7, rules.Count);
        foreach (var rule in rules)
        {
            Assert.Equal(RuleMatchType.Package, rule.MatchType);
            Assert.Null(AppRule.Validate(rule.MatchType, rule.Pattern, rule.Category, rule.AppLimit));
            Assert.Equal(rule.Pattern, AppRule.NormalizePattern(rule.MatchType, rule.Pattern));
            Assert.Null(rule.AppLimit);
            Assert.Equal(RuleException.Inherit, rule.Exception);
            Assert.Equal(0, rule.Id);
        }
        Assert.Equal(rules.Count, rules.Select(r => r.Pattern.ToUpperInvariant()).Distinct().Count());
        Assert.Equal(AppCategory.Creative, rules.Single(r => r.Pattern == "Microsoft.Paint_8wekyb3d8bbwe").Category);
        Assert.All(rules.Where(r => r.Pattern != "Microsoft.Paint_8wekyb3d8bbwe"), r => Assert.Equal(AppCategory.System, r.Category));
    }

    [Theory]
    [InlineData("Microsoft.WindowsStore_8wekyb3d8bbwe")]
    [InlineData("Microsoft.GamingApp_8wekyb3d8bbwe")]
    [InlineData("Microsoft.XboxApp_8wekyb3d8bbwe")]
    [InlineData("Microsoft.Windows.Photos_8wekyb3d8bbwe")]
    [InlineData("Microsoft.ZuneVideo_8wekyb3d8bbwe")]
    [InlineData("Microsoft.ZuneMusic_8wekyb3d8bbwe")]
    [InlineData("Clipchamp.Clipchamp_yxz26nhyzhsrt")]
    [InlineData("Microsoft.WindowsCamera_8wekyb3d8bbwe")]
    [InlineData("Microsoft.MinecraftUWP_8wekyb3d8bbwe")]
    public void No_default_Package_Rule_for_the_Store_Xbox_video_or_games(string family) =>
        Assert.DoesNotContain(CategoryDefaults.PackageRules(), r => string.Equals(r.Pattern, family, StringComparison.OrdinalIgnoreCase));

    [Fact]
    public void Package_seed_on_an_empty_database_gives_all_defaults() =>
        Assert.Equal(CategoryDefaults.PackageRules().Select(r => r.Pattern), CategoryDefaults.PlanPackageSeed([]).Select(r => r.Pattern));

    [Fact]
    public void Package_seed_skips_an_existing_family_name_and_changes_nothing()
    {
        var existing = new[]
        {
            new AppRule(10, RuleMatchType.Package, "microsoft.windowsnotepad_8WEKYB3D8BBWE", AppCategory.Games),
            new AppRule(11, RuleMatchType.Package, "Microsoft.Paint_8wekyb3d8bbwe", AppCategory.System),
            // A file rule or a folder rule with a similar text does not count as the Package Rule.
            new AppRule(12, RuleMatchType.File, "Microsoft.WindowsTerminal_8wekyb3d8bbwe", AppCategory.Games),
        };
        var plan = CategoryDefaults.PlanPackageSeed(existing);
        Assert.Equal(5, plan.Count);
        Assert.DoesNotContain(plan, r => r.Pattern.StartsWith("Microsoft.WindowsNotepad", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(plan, r => r.Pattern.StartsWith("Microsoft.Paint", StringComparison.Ordinal));
        Assert.Contains(plan, r => r.Pattern == "Microsoft.WindowsTerminal_8wekyb3d8bbwe");
        Assert.All(plan, r => Assert.Equal(0, r.Id));
    }
}

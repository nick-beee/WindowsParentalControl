using ParentalControl.Domain.Categories;

namespace ParentalControl.Domain.Tests;

/// <summary>The Category Mode, the Rule Exception and the Effective Block (category-allow-deny, design D1 to D4).</summary>
public class CategoryModeTests
{
    private static readonly ProtectedPrograms Protected = new(@"C:\Windows", [@"C:\Program Files\ParentalControl"],
        new TrustedWebView2(@"C:\Program Files (x86)", @"C:\Program Files"));

    private static Dictionary<AppCategory, CategoryMode> Blocked(params AppCategory[] categories) =>
        AppCategories.All.ToDictionary(c => c, c => categories.Contains(c) ? CategoryMode.Blocked : CategoryMode.Allowed);

    [Fact]
    public void Browser_is_the_last_category_and_its_stored_name_parses()
    {
        Assert.Equal(AppCategory.Browser, AppCategories.All[^1]);
        Assert.True(AppCategories.TryParse("Browser", out var category));
        Assert.Equal(AppCategory.Browser, category);
    }

    [Fact]
    public void Only_Browser_is_Blocked_by_default()
    {
        foreach (var category in AppCategories.All)
        {
            var expected = category == AppCategory.Browser ? CategoryMode.Blocked : CategoryMode.Allowed;
            Assert.Equal(expected, CategoryModes.Default(category));
            Assert.Equal(expected, CategoryModes.Of(null, category));
            Assert.Equal(expected, CategoryModes.Of(new Dictionary<AppCategory, CategoryMode>(), category));
        }
    }

    [Fact]
    public void Blocked_is_refused_for_System_and_Unknown_only()
    {
        foreach (var category in AppCategories.All)
        {
            var editable = category is not (AppCategory.System or AppCategory.Unknown);
            Assert.True(CategoryModes.IsAllowed(category, CategoryMode.Allowed));
            Assert.Equal(editable, CategoryModes.IsAllowed(category, CategoryMode.Blocked));
            Assert.Equal(editable, CategoryModes.IsEditable(category));
        }
    }

    [Fact]
    public void A_stored_Blocked_for_System_or_Unknown_has_no_effect()
    {
        // A wrong row in the database must never close each new program (design D2).
        var modes = new Dictionary<AppCategory, CategoryMode> { [AppCategory.Unknown] = CategoryMode.Blocked, [AppCategory.System] = CategoryMode.Blocked };
        Assert.Equal(CategoryMode.Allowed, CategoryModes.Of(modes, AppCategory.Unknown));
        Assert.Equal(CategoryMode.Allowed, CategoryModes.Of(modes, AppCategory.System));
    }

    [Theory]
    [InlineData("allowed", true)]
    [InlineData("blocked", true)]
    [InlineData("Blocked", false)]
    [InlineData("1", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Mode_names(string? text, bool valid)
    {
        Assert.Equal(valid, CategoryModes.TryParse(text, out var mode));
        if (valid)
            Assert.Equal(text, CategoryModes.ToText(mode));
    }

    [Theory]
    [InlineData("inherit", true)]
    [InlineData("allow", true)]
    [InlineData("block", true)]
    [InlineData("Block", false)]
    [InlineData("2", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Exception_names(string? text, bool valid)
    {
        Assert.Equal(valid, RuleExceptions.TryParse(text, out var exception));
        if (valid)
            Assert.Equal(text, RuleExceptions.ToText(exception));
    }

    [Theory]
    [InlineData(RuleException.Inherit, CategoryMode.Allowed, false)]
    [InlineData(RuleException.Inherit, CategoryMode.Blocked, true)]
    [InlineData(RuleException.Allow, CategoryMode.Allowed, false)]
    [InlineData(RuleException.Allow, CategoryMode.Blocked, false)]
    [InlineData(RuleException.Block, CategoryMode.Allowed, true)]
    [InlineData(RuleException.Block, CategoryMode.Blocked, true)]
    public void Effective_Block(RuleException exception, CategoryMode mode, bool expected) =>
        Assert.Equal(expected, EffectiveBlock.Of(new AppRule(1, RuleMatchType.File, "a.exe", AppCategory.Games, null, exception), mode));

    [Fact]
    public void Allow_one_game_in_a_Blocked_category()
    {
        var resolver = new CategoryResolver([
            new AppRule(1, RuleMatchType.File, "RobloxPlayerBeta.exe", AppCategory.Games),
            new AppRule(2, RuleMatchType.File, "Minecraft.Windows.exe", AppCategory.Games, null, RuleException.Allow),
        ], TestFolders.WindowsApps, Blocked(AppCategory.Games));
        Assert.True(BlockedStartDecider.IsBlockedProgram(resolver.Resolve(@"C:\Roblox\RobloxPlayerBeta.exe"), Protected));
        Assert.False(BlockedStartDecider.IsBlockedProgram(resolver.Resolve(@"C:\XboxGames\Minecraft.Windows.exe"), Protected));
        // An exe without a rule is in Unknown, which is never Blocked.
        Assert.False(BlockedStartDecider.IsBlockedProgram(resolver.Resolve(@"C:\Users\Kid\Downloads\setup.exe"), Protected));
    }

    [Fact]
    public void Allowed_game_below_a_folder_of_a_Blocked_category()
    {
        var resolver = new CategoryResolver([
            new AppRule(1, RuleMatchType.Folder, @"C:\Games\", AppCategory.Games),
            new AppRule(2, RuleMatchType.Folder, @"C:\Games\Chess\", AppCategory.Games, null, RuleException.Allow),
        ], TestFolders.WindowsApps, Blocked(AppCategory.Games));
        Assert.True(resolver.Resolve(@"C:\Games\Other\x.exe").IsBlocked);
        Assert.False(resolver.Resolve(@"C:\Games\Chess\chess.exe").IsBlocked);
    }

    [Fact]
    public void Windows_program_in_a_Blocked_category_is_never_blocked()
    {
        var resolver = new CategoryResolver([new AppRule(1, RuleMatchType.File, "mspaint.exe", AppCategory.Creative)],
            TestFolders.WindowsApps, Blocked(AppCategory.Creative));
        Assert.False(BlockedStartDecider.IsBlockedProgram(resolver.Resolve(@"C:\Windows\System32\mspaint.exe"), Protected));
        Assert.True(BlockedStartDecider.IsBlockedProgram(resolver.Resolve(@"C:\Users\Kid\mspaint.exe"), Protected));
    }

    [Fact]
    public void Package_Rule_with_a_block_blocks_the_Store_app()
    {
        const string exe = @"C:\Program Files\WindowsApps\Microsoft.MinecraftUWP_1.21.0.0_x64__8wekyb3d8bbwe\Minecraft.Windows.exe";
        var resolver = new CategoryResolver([
            new AppRule(1, RuleMatchType.Package, "Microsoft.MinecraftUWP_8wekyb3d8bbwe", AppCategory.Games, null, RuleException.Block),
        ], TestFolders.WindowsApps);
        Assert.True(BlockedStartDecider.IsBlockedProgram(resolver.Resolve(exe), Protected));
    }

    [Fact]
    public void Rule_in_a_Blocked_category_gives_no_App_Limit_and_an_allowed_rule_keeps_it()
    {
        var roblox = new AppRule(1, RuleMatchType.File, "roblox.exe", AppCategory.Games, new DailyLimit(60, 60));
        var chess = new AppRule(2, RuleMatchType.File, "chess.exe", AppCategory.Games, new DailyLimit(60, 60), RuleException.Allow);
        var day = new CategoryLimitCalculator(CategoryDefaults.Limits, [roblox, chess], Blocked(AppCategory.Games))
            .Evaluate(new DateOnly(2026, 11, 24), new Dictionary<AppCategory, int> { [AppCategory.Games] = 57 }, 0);
        var limit = Assert.Single(day.All, s => s.IsAppLimit);
        Assert.Equal(chess, limit.Rule);
    }
}

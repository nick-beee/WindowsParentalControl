using ParentalControl.Domain.Categories;
using ParentalControl.Domain.PolicySync;

namespace ParentalControl.Domain.Tests.PolicySync;

/// <summary>The Legacy Shape for a PC with v1.7.4 (category-allow-deny, design D7). The check of v1.7.4 runs on each result.</summary>
public class LegacyShapeTests
{
    private const string Minecraft = "Microsoft.MinecraftUWP_8wekyb3d8bbwe";

    private static readonly ProtectedPrograms Protected =
        new(@"C:\Windows", [@"C:\Program Files\Parental Control"], new TrustedWebView2(@"C:\Program Files (x86)", @"C:\Program Files"));

    private static PolicyAppRule Rule(string pattern, string category, string exception = "inherit", string type = "file", int? weekday = null) =>
        new(type, pattern, category, weekday, null, IsDefault: false, IsBlocked: false, exception);

    private static PolicyContent Policy(IReadOnlyList<PolicyAppRule> rules, IReadOnlyDictionary<string, string>? modes = null,
        IReadOnlyList<PolicyCategoryBreakRule>? breaks = null, bool removed = false) =>
        new([new PolicyUser("S-1-5-21-1-2-3-1001", "Kid", true, new PolicyLimit(120, "08:00", "20:00"), [], [], null, removed, breaks)],
            AppCategories.All.Select(c => new PolicyAppCategory(c.ToString(), c == AppCategory.System ? null : 60, null,
                modes?.GetValueOrDefault(c.ToString()) ?? CategoryModes.ToText(CategoryModes.Default(c)))).ToList(),
            rules, new Dictionary<string, string>(), []);

    private static LegacyShapeResult Project(PolicyContent policy)
    {
        Assert.Null(PolicyContentValidator.Validate(policy, Protected).Error);
        var result = LegacyShape.Project(policy, Protected);
        // v1.7.4 accepts each exact Legacy Shape. A Package Rule with a block is never exact.
        if (result.Exact)
            Assert.Null(Legacy174.PolicyContentValidator.Validate(result.Content, Protected).Error);
        Assert.DoesNotContain(result.Content.AppCategories, c => c.Category == "Browser" || c.Mode is not null);
        Assert.DoesNotContain(result.Content.AppRules, r => r.Category == "Browser" || r.Exception is not null);
        return result;
    }

    [Fact]
    public void Version_1_7_4_refuses_the_full_shape()
    {
        // The reason for the Legacy Shape: one unknown category refuses the whole revision.
        Assert.NotNull(Legacy174.PolicyContentValidator.Validate(Policy([]), Protected).Error);
    }

    [Fact]
    public void Default_browsers_to_an_older_PC()
    {
        var result = Project(Policy(CategoryDefaults.BlockedBrowsers.Select(b => Rule(b, "Browser")).ToList()));
        Assert.True(result.Exact);
        Assert.Equal(15, result.Content.AppRules.Count);
        Assert.All(result.Content.AppRules, r => Assert.Equal(("Unknown", true), (r.Category, r.IsBlocked)));
        Assert.Equal(7, result.Content.AppCategories.Count);
    }

    [Fact]
    public void Blocked_Games_to_an_older_PC()
    {
        var result = Project(Policy(
            [Rule("RobloxPlayerBeta.exe", "Games", weekday: 30), Rule("Minecraft.Windows.exe", "Games", "allow"), Rule("vlc.exe", "Video", "block")],
            new Dictionary<string, string> { ["Games"] = "blocked" }));
        Assert.True(result.Exact);
        Assert.Equal([("Games", true), ("Games", false), ("Video", true)], result.Content.AppRules.Select(r => (r.Category, r.IsBlocked)));
        Assert.Equal(30, result.Content.AppRules[0].WeekdayMinutes); // the App Limit stays
    }

    [Theory]
    [InlineData("allow", "blocked")]
    [InlineData("inherit", "allowed")]
    public void Browser_rule_without_the_block_is_not_exact(string exception, string mode) =>
        Assert.False(Project(Policy([Rule("firefox.exe", "Browser", exception)], new Dictionary<string, string> { ["Browser"] = mode })).Exact);

    [Fact]
    public void Browser_rule_with_block_in_Allowed_is_exact() =>
        Assert.True(Project(Policy([Rule("firefox.exe", "Browser", "block")], new Dictionary<string, string> { ["Browser"] = "allowed" })).Exact);

    [Fact]
    public void Blocked_Store_game_is_not_exact()
    {
        var games = new Dictionary<string, string> { ["Games"] = "blocked" };
        Assert.False(Project(Policy([Rule(Minecraft, "Games", type: "package")], games)).Exact);
        Assert.False(Project(Policy([Rule(Minecraft, "Games", "block", type: "package")])).Exact);
        Assert.True(Project(Policy([Rule(Minecraft, "Games", "allow", type: "package")], games)).Exact);
        Assert.True(Project(Policy([Rule(Minecraft, "Games", type: "package")])).Exact);
    }

    [Fact]
    public void Game_folder_below_the_Windows_folder_in_a_Blocked_category()
    {
        var result = Project(Policy([Rule(@"C:\Windows\Games\", "Games", type: "folder")], new Dictionary<string, string> { ["Games"] = "blocked" }));
        Assert.True(result.Exact);
        Assert.All(result.Content.AppRules, r => Assert.False(r.IsBlocked));
    }

    [Theory]
    [InlineData("msedgewebview2.exe")]
    [InlineData("ParentalControl.Agent.exe")]
    public void File_rule_for_a_protected_name_in_a_Blocked_category_is_not_exact(string name)
    {
        // This version blocks a game with this name outside the trusted folder; v1.7.4 refuses a rule with this block.
        var result = Project(Policy([Rule(name, "Games")], new Dictionary<string, string> { ["Games"] = "blocked" }));
        Assert.False(result.Exact);
        Assert.True(result.Content.AppRules.Single().IsBlocked); // the stored row: v1.7.4 blocks it after a rollback
        Assert.False(Legacy174.PolicyContentValidator.Validate(result.Content, Protected).IsValid);
        Assert.True(Project(Policy([Rule(name, "Games")])).Exact);
    }

    [Fact]
    public void Category_Break_Rule_of_Browser()
    {
        PolicyCategoryBreakRule games = new("Games", true, 60, 15);
        var on = Project(Policy([], breaks: [new PolicyCategoryBreakRule("Browser", true, 60, 15), games]));
        Assert.False(on.Exact);
        Assert.Equal([games], on.Content.Users[0].CategoryBreakRules);
        var off = Project(Policy([], breaks: [new PolicyCategoryBreakRule("Browser", false, 60, 15), games]));
        Assert.True(off.Exact);
        Assert.Equal([games], off.Content.Users[0].CategoryBreakRules);
        Assert.True(Project(Policy([], breaks: [new PolicyCategoryBreakRule("Browser", true, 60, 15)], removed: true)).Exact);
    }

    [Fact]
    public void A_null_list_of_Category_Break_Rules_stays_null() =>
        Assert.Null(Project(Policy([])).Content.Users[0].CategoryBreakRules);

    [Fact]
    public void Exact_shape_gives_the_same_block_of_each_exe_in_v1_7_4()
    {
        // The Effective Block of this version is the block switch of v1.7.4, for each rule set whose shape is exact.
        var random = new Random(42);
        string[] exceptions = ["inherit", "allow", "block"];
        for (var run = 0; run < 500; run++)
        {
            var modes = AppCategories.All.Where(CategoryModes.IsEditable).ToDictionary(c => c.ToString(), _ => random.Next(2) == 0 ? "allowed" : "blocked");
            var rules = Enumerable.Range(0, 6).Select(i =>
            {
                var category = AppCategories.All[random.Next(AppCategories.All.Count)];
                return Rule(i == 5 ? "msedgewebview2.exe" : $"a{i}.exe", category.ToString(), category == AppCategory.System ? "inherit" : exceptions[random.Next(i == 5 ? 2 : 3)]);
            }).ToList();
            var policy = Policy(rules, modes);
            var result = Project(policy);
            if (!result.Exact)
                continue;
            var parsedModes = modes.ToDictionary(m => Enum.Parse<AppCategory>(m.Key), m => m.Value == "blocked" ? CategoryMode.Blocked : CategoryMode.Allowed);
            var now = PolicyContentValidator.Validate(policy, Protected).Rules;
            var older = Legacy174.PolicyContentValidator.Validate(result.Content, Protected).Rules;
            foreach (var (n, o) in now.Zip(older))
            {
                var blocked = EffectiveBlock.Of(new AppRule(0, n.MatchType, n.Pattern, n.Category, n.AppLimit, n.Exception), parsedModes);
                Assert.Equal(blocked, o.IsBlocked);
                if (!blocked)
                    Assert.Equal(n.Category.ToString(), o.Category.ToString());
            }
        }
    }

    // Design D8: a row that an older version wrote after a rollback.

    [Fact]
    public void Stored_rule_reads_the_truth_columns_if_they_match()
    {
        var truth = new AppRule(3, RuleMatchType.File, "chrome.exe", AppCategory.Browser);
        var legacy = truth with { Category = AppCategory.Unknown };
        Assert.Equal(truth, LegacyShape.ReadStored(truth, legacy, true, null, Protected));
        // The parent removed the block in v1.7.4, or moved the rule: the legacy columns win.
        Assert.Equal(legacy, LegacyShape.ReadStored(truth, legacy, false, null, Protected));
        Assert.Equal(legacy with { Category = AppCategory.Video, Exception = RuleException.Block },
            LegacyShape.ReadStored(truth, legacy with { Category = AppCategory.Video }, true, null, Protected));
        // A row that an older version inserted has no truth columns.
        Assert.Equal(legacy with { Exception = RuleException.Block }, LegacyShape.ReadStored(null, legacy, true, null, Protected));
    }

    [Fact]
    public void Stored_rule_with_allow_reads_allow_in_a_Blocked_category()
    {
        var modes = new Dictionary<AppCategory, CategoryMode> { [AppCategory.Games] = CategoryMode.Blocked };
        var truth = new AppRule(3, RuleMatchType.File, "chess.exe", AppCategory.Games, null, RuleException.Allow);
        Assert.Equal(truth, LegacyShape.ReadStored(truth, truth, false, modes, Protected));
        Assert.Equal(RuleException.Block, LegacyShape.ReadStored(truth, truth, true, modes, Protected).Exception);
    }

    // Design D14: the usage upload to an older server.

    [Fact]
    public void Usage_upload_to_an_older_server_adds_Browser_to_Unknown()
    {
        var usage = new Dictionary<string, int> { ["Browser"] = 30, ["Unknown"] = 10, ["Games"] = 5 };
        Assert.Equal(new Dictionary<string, int> { ["Unknown"] = 40, ["Games"] = 5 }, LegacyShape.CategoryUsage(usage));
        Assert.Equal(new Dictionary<string, int> { ["Unknown"] = 30 }, LegacyShape.CategoryUsage(new Dictionary<string, int> { ["Browser"] = 30 }));
        Assert.Equal(1440, LegacyShape.CategoryUsage(new Dictionary<string, int> { ["Browser"] = 1000, ["Unknown"] = 1000 })["Unknown"]);
        var games = new Dictionary<string, int> { ["Games"] = 5 };
        Assert.Same(games, LegacyShape.CategoryUsage(games));
    }
}

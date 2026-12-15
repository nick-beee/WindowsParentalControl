using ParentalControl.Domain.Categories;

namespace ParentalControl.Domain.Tests;

/// <summary>The migration of the block switch (category-allow-deny, design D6). It must change no block and no limit.</summary>
public class CategoryModeMigrationTests
{
    private static AppRule File(string name, AppCategory category, bool blocked, DailyLimit? limit = null, long id = 1) =>
        new(id, RuleMatchType.File, name, category, limit, RuleExceptions.FromBlockSwitch(blocked));

    private static AppRule Migrate(AppRule rule) => Assert.Single(CategoryDefaults.PlanCategoryModeMigration([rule]));

    [Fact]
    public void Untouched_default_browser_moves_to_Browser()
    {
        Assert.Equal(new AppRule(1, RuleMatchType.File, "chrome.exe", AppCategory.Browser), Migrate(File("chrome.exe", AppCategory.Unknown, true)));
        Assert.Equal(AppCategory.Browser, Migrate(File("CHROME.EXE", AppCategory.Unknown, true)).Category);
    }

    [Theory]
    [InlineData("firefox.exe", AppCategory.Unknown, false)] // the parent unblocked it
    [InlineData("chrome.exe", AppCategory.Video, true)] // the parent moved it
    [InlineData("game2.exe", AppCategory.Games, true)] // a blocked game
    [InlineData("tool.exe", AppCategory.Unknown, true)] // blocked, but no default browser
    public void Rule_that_the_parent_changed_stays(string name, AppCategory category, bool blocked)
    {
        var rule = File(name, category, blocked);
        Assert.Equal(rule, Migrate(rule));
    }

    [Fact]
    public void Browser_with_an_App_Limit_stays()
    {
        var rule = File("chrome.exe", AppCategory.Unknown, true, new DailyLimit(30, null));
        Assert.Equal(rule, Migrate(rule));
    }

    [Fact]
    public void Folder_rule_with_a_browser_name_stays()
    {
        var rule = new AppRule(1, RuleMatchType.Folder, @"C:\chrome.exe\", AppCategory.Unknown, null, RuleException.Block);
        Assert.Equal(rule, Migrate(rule));
    }

    [Fact]
    public void With_Browser_Allowed_no_rule_moves()
    {
        // A PC before this change pairs with a server on which the parent allowed the browsers: the move would end the block.
        var rule = File("chrome.exe", AppCategory.Unknown, true);
        Assert.Equal(rule, Assert.Single(CategoryDefaults.PlanCategoryModeMigration([rule], CategoryMode.Allowed)));
    }

    [Fact]
    public void Each_rule_keeps_its_Effective_Block_and_its_limit()
    {
        var random = new Random(20261215);
        var names = CategoryDefaults.BlockedBrowsers.Concat(["game.exe", "tool.exe", "vlc.exe", "Chrome.EXE"]).ToArray();
        for (var run = 0; run < 500; run++)
        {
            var rules = Enumerable.Range(1, 20).Select(id =>
            {
                var category = AppCategories.All[random.Next(7)]; // the seven categories before this change
                DailyLimit? limit = category == AppCategory.System || random.Next(2) == 0 ? null : new DailyLimit(random.Next(0, 200), null);
                return File(names[random.Next(names.Length)], category, category != AppCategory.System && random.Next(2) == 0, limit, id);
            }).ToList();

            foreach (var mode in new[] { CategoryMode.Blocked, CategoryMode.Allowed })
            {
                var modes = new Dictionary<AppCategory, CategoryMode> { [AppCategory.Browser] = mode };
                var after = CategoryDefaults.PlanCategoryModeMigration(rules, mode);
                Assert.Equal(rules.Count, after.Count);
                foreach (var (before, now) in rules.Zip(after))
                {
                    Assert.Equal((before.Id, before.MatchType, before.Pattern, before.AppLimit), (now.Id, now.MatchType, now.Pattern, now.AppLimit));
                    var blocked = before.Exception == RuleException.Block; // the old block switch
                    Assert.Equal(blocked, EffectiveBlock.Of(now, modes));
                    Assert.NotEqual(RuleException.Allow, now.Exception);
                    if (!blocked)
                        Assert.Equal(before.Category, now.Category); // the category decides the Category Limit
                }
            }
        }
    }
}

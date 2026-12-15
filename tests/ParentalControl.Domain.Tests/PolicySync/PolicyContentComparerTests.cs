using ParentalControl.Domain.PolicySync;

namespace ParentalControl.Domain.Tests.PolicySync;

/// <summary>Design D7: the first revision of a Pairing must have the policy that the PC sent.</summary>
public class PolicyContentComparerTests
{
    private const string Sid = "S-1-5-21-1-2-3-1001";

    private static PolicyContent Policy(int limit = 90, string pattern = "game.exe", string alerts = "15,5,1") => new(
        [
            new PolicyUser(Sid, "Kid", true, new PolicyLimit(limit, "08:00", "20:00"),
                [new PolicyScheduleDay(6, 150, "09:00", "21:00"), new PolicyScheduleDay(1, 60, "14:00", "19:00")],
                [new PolicyScheduleException(new DateOnly(2031, 3, 12), 240, "07:00", "22:00")],
                new PolicyBreakRule(true, 30, 10)),
            new PolicyUser("S-1-5-21-1-2-3-1002", "Adult", false, null, [], [], null),
        ],
        [new PolicyAppCategory("Games", 60, 90), new PolicyAppCategory("System", null, null)],
        [new PolicyAppRule("file", pattern, "Games", 20, null, false, false), new PolicyAppRule("folder", @"C:\Games", "Games", null, null, true, false)],
        new Dictionary<string, string> { ["alert_intervals"] = alerts },
        []);

    [Fact]
    public void Same_policy_is_equal()
    {
        Assert.Null(PolicyContentComparer.FirstDifference(Policy(), Policy()));
    }

    [Fact]
    public void Order_letter_case_names_and_grants_do_not_count()
    {
        var p = Policy();
        var reordered = p with
        {
            Users = p.Users.Reverse().Select(u => u with
            {
                Sid = u.Sid.ToLowerInvariant(),
                DisplayName = "Other name",
                ScheduleDays = u.ScheduleDays.Reverse().ToList(),
            }).ToList(),
            AppCategories = [new PolicyAppCategory("Games", 60, 90)], // no entry: no limit
            AppRules = p.AppRules.Reverse().Select(r => r with { Pattern = r.Pattern.ToUpperInvariant() }).ToList(),
            BonusGrants = [new PolicyBonusGrant("G1", Sid, new DateOnly(2031, 3, 10), 30)],
        };

        Assert.Null(PolicyContentComparer.FirstDifference(p, reordered));
    }

    [Fact]
    public void Modes_and_exceptions_count_only_if_both_sides_have_them()
    {
        // category-allow-deny, design D9: a null field is a side that does not know it.
        var p = Policy();
        var full = p with
        {
            AppCategories = p.AppCategories.Select(c => c with { Mode = "allowed" }).ToList(),
            AppRules = p.AppRules.Select(r => r with { Exception = "inherit" }).ToList(),
        };
        Assert.Null(PolicyContentComparer.FirstDifference(p, full));
        Assert.Null(PolicyContentComparer.FirstDifference(full, p));
        Assert.Null(PolicyContentComparer.FirstDifference(full, full));
        Assert.Contains("mode of the App Category Games", PolicyContentComparer.FirstDifference(full,
            full with { AppCategories = [new PolicyAppCategory("Games", 60, 90, "blocked"), full.AppCategories[1]] }));
        Assert.Contains("App Rule", PolicyContentComparer.FirstDifference(full,
            full with { AppRules = [full.AppRules[0] with { Exception = "allow" }, full.AppRules[1]] }));
        Assert.Contains("App Rule", PolicyContentComparer.FirstDifference(p,
            full with { AppRules = [full.AppRules[0] with { Exception = "block" }, full.AppRules[1]] }));
        // isBlocked is the Effective Block in a full revision; the exception decides.
        Assert.Null(PolicyContentComparer.FirstDifference(full,
            full with { AppRules = [full.AppRules[0] with { IsBlocked = true }, full.AppRules[1]] }));
    }

    [Fact]
    public void Changed_limit_is_a_difference()
    {
        Assert.Contains("daily limit", PolicyContentComparer.FirstDifference(Policy(), Policy(limit: 91)));
    }

    [Fact]
    public void Changed_rule_setting_category_or_user_is_a_difference()
    {
        var p = Policy();
        Assert.Contains("App Rule", PolicyContentComparer.FirstDifference(p, Policy(pattern: "other.exe")));
        Assert.Contains("alert_intervals", PolicyContentComparer.FirstDifference(p, Policy(alerts: "10")));
        Assert.Contains("Games", PolicyContentComparer.FirstDifference(p, p with { AppCategories = [new PolicyAppCategory("Games", 61, 90)] }));
        Assert.Contains("missing", PolicyContentComparer.FirstDifference(p, p with { Users = [p.Users[0]] }));
        Assert.Contains("restriction", PolicyContentComparer.FirstDifference(p,
            p with { Users = [p.Users[0] with { IsRestricted = false }, p.Users[1]] }));
        Assert.Contains("Break Rule", PolicyContentComparer.FirstDifference(p,
            p with { Users = [p.Users[0] with { BreakRule = null }, p.Users[1]] }));
    }
}

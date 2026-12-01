using System.Text;
using System.Text.Json;
using ParentalControl.Domain.PolicySync;

namespace ParentalControl.Domain.Tests.PolicySync;

/// <summary>Change category-breaks, task 3.1: the field categoryBreakRules of a policy user.</summary>
public class CategoryBreakPolicyTests
{
    private const string Sid = "S-1-5-21-1-2-3-1001";

    private static PolicyUser Kid(IReadOnlyList<PolicyCategoryBreakRule>? rules) =>
        new(Sid, "Kid", true, new PolicyLimit(120, "08:00", "20:00"), [], [], null, CategoryBreakRules: rules);

    private static PolicyContent Policy(params PolicyUser[] users) =>
        new(users, [new PolicyAppCategory("Games", 60, 120)], [], new Dictionary<string, string>(), []);

    private static string? Error(IReadOnlyList<PolicyCategoryBreakRule>? rules) =>
        PolicyContentValidator.Validate(Policy(Kid(rules)), null).Error;

    [Fact]
    public void Rules_round_trip_with_fixed_wire_names()
    {
        var user = Kid([new PolicyCategoryBreakRule("Games", true, 60, 15), new PolicyCategoryBreakRule("Video", false, 45, 10)]);
        var json = Encoding.UTF8.GetString(PolicyJson.Serialize(user));
        Assert.Contains("""
            "categoryBreakRules":[{"category":"Games","enabled":true,"useMinutes":60,"breakMinutes":15},{"category":"Video","enabled":false,"useMinutes":45,"breakMinutes":10}]
            """.Trim(), json);
        var back = PolicyJson.Deserialize<PolicyUser>(Encoding.UTF8.GetBytes(json));
        Assert.Equal(user.CategoryBreakRules, back.CategoryBreakRules);
    }

    [Fact]
    public void Revision_of_an_older_server_without_the_field_parses_as_null()
    {
        var json = """{"sid":"S-1","displayName":"Kid","isRestricted":true,"limit":null,"scheduleDays":[],"scheduleExceptions":[],"breakRule":null,"removed":false}""";
        Assert.Null(PolicyJson.Deserialize<PolicyUser>(Encoding.UTF8.GetBytes(json)).CategoryBreakRules);
    }

    [Fact]
    public void Pairing_request_of_an_older_PC_without_the_field_parses()
    {
        var policy = """{"users":[{"sid":"S-1","displayName":"Kid","isRestricted":true,"limit":null,"scheduleDays":[],"scheduleExceptions":[],"breakRule":null}],"appCategories":[],"appRules":[],"settings":{},"bonusGrants":[]}""";
        var parsed = PolicyJson.Deserialize<PolicyContent>(Encoding.UTF8.GetBytes(policy));
        Assert.Null(Assert.Single(parsed.Users).CategoryBreakRules);
    }

    [Fact]
    public void Null_list_is_not_written()
    {
        // A document without rules has the same bytes as before the change, so an older reader sees no new field.
        Assert.DoesNotContain("categoryBreakRules", Encoding.UTF8.GetString(PolicyJson.Serialize(Kid(null))));
    }

    [Fact]
    public void Empty_list_is_written_and_read()
    {
        var json = Encoding.UTF8.GetString(PolicyJson.Serialize(Kid([])));
        Assert.Contains("\"categoryBreakRules\":[]", json);
        Assert.Empty(PolicyJson.Deserialize<PolicyUser>(Encoding.UTF8.GetBytes(json)).CategoryBreakRules!);
    }

    [Fact]
    public void Valid_rules_pass_the_check()
    {
        Assert.Null(Error([new PolicyCategoryBreakRule("Games", true, 60, 15), new PolicyCategoryBreakRule("unknown", false, 240, 120)]));
        Assert.Null(Error([]));
        Assert.Null(Error(null));
    }

    [Theory]
    [InlineData("System", 60, 15, "System cannot have a Category Break Rule.")]
    [InlineData("School", 60, 15, "is not known")]
    [InlineData("6", 60, 15, "is not known")]
    [InlineData("Games", 9, 15, "10 to 240")]
    [InlineData("Games", 241, 15, "10 to 240")]
    [InlineData("Games", 60, 4, "5 to 120")]
    [InlineData("Games", 60, 121, "5 to 120")]
    public void Bad_rule_refuses_the_revision(string category, int use, int brk, string expected)
    {
        // Spec scenario "Rule out of range" (server-mode): also a rule that is off must be in range.
        var error = Error([new PolicyCategoryBreakRule(category, false, use, brk)]);
        Assert.NotNull(error);
        Assert.Contains(expected, error);
    }

    [Fact]
    public void Category_two_times_refuses_the_revision()
    {
        var error = Error([new PolicyCategoryBreakRule("Games", true, 60, 15), new PolicyCategoryBreakRule("games", false, 60, 15)]);
        Assert.Contains("two Category Break Rules", error);
    }

    [Fact]
    public void Null_rule_refuses_the_revision()
    {
        Assert.Contains("is null", Error([null!]));
    }

    [Fact]
    public void Comparer_finds_a_different_rule()
    {
        var a = Policy(Kid([new PolicyCategoryBreakRule("Games", true, 60, 15)]));
        var b = Policy(Kid([new PolicyCategoryBreakRule("Games", true, 60, 20)]));
        Assert.Equal($"user {Sid.ToUpperInvariant()}: the Category Break Rules differ", PolicyContentComparer.FirstDifference(a, b));
    }

    [Fact]
    public void Comparer_ignores_the_order_and_the_letter_case_of_the_category()
    {
        var a = Policy(Kid([new PolicyCategoryBreakRule("Games", true, 60, 15), new PolicyCategoryBreakRule("Video", false, 45, 10)]));
        var b = Policy(Kid([new PolicyCategoryBreakRule("video", false, 45, 10), new PolicyCategoryBreakRule("GAMES", true, 60, 15)]));
        Assert.Null(PolicyContentComparer.FirstDifference(a, b));
    }

    [Fact]
    public void Comparer_ignores_a_side_without_the_field()
    {
        // An older server (or PC) does not know the field: the Pairing must not fail because of it (ADR 0017).
        var a = Policy(Kid([new PolicyCategoryBreakRule("Games", true, 60, 15)]));
        Assert.Null(PolicyContentComparer.FirstDifference(a, Policy(Kid(null))));
        Assert.Null(PolicyContentComparer.FirstDifference(Policy(Kid(null)), a));
    }

    [Fact]
    public void Comparer_ignores_the_guard_key()
    {
        var a = Policy(Kid([new PolicyCategoryBreakRule("Games", true, 60, 15)]));
        Assert.Null(PolicyContentComparer.FirstDifference(a, PolicyFeatures.WithGuard(a)));
    }

    [Fact]
    public void Empty_list_and_a_rule_differ()
    {
        var a = Policy(Kid([new PolicyCategoryBreakRule("Games", true, 60, 15)]));
        Assert.NotNull(PolicyContentComparer.FirstDifference(a, Policy(Kid([]))));
    }

    [Fact]
    public void Unknown_property_in_a_rule_is_ignored()
    {
        var json = """{"category":"Games","enabled":true,"useMinutes":60,"breakMinutes":15,"later":1}""";
        Assert.Equal(new PolicyCategoryBreakRule("Games", true, 60, 15), PolicyJson.Deserialize<PolicyCategoryBreakRule>(Encoding.UTF8.GetBytes(json)));
    }

    [Fact]
    public void Rule_without_a_required_value_is_refused()
    {
        Assert.Throws<JsonException>(() => PolicyJson.Deserialize<PolicyCategoryBreakRule>(Encoding.UTF8.GetBytes("""{"category":"Games","enabled":true,"useMinutes":60}""")));
    }
}

using System.Text;
using ParentalControl.Domain.PolicySync;

namespace ParentalControl.Domain.Tests.PolicySync;

/// <summary>Change bedtime-extension, task 1.3: the field breaksOffDate of a policy user and the feature breaks_off_today.</summary>
public class BreaksOffPolicyTests
{
    private const string Sid = "S-1-5-21-1-2-3-1001";

    private static PolicyUser Kid(DateOnly? off) =>
        new(Sid, "Kid", true, new PolicyLimit(120, "08:00", "20:00"), [], [], new PolicyBreakRule(true, 45, 10), BreaksOffDate: off);

    private static PolicyContent Policy(params PolicyUser[] users) =>
        new(users, [], [], new Dictionary<string, string>(), []);

    [Fact]
    public void Date_round_trips_with_a_fixed_wire_name()
    {
        var user = Kid(new DateOnly(2026, 12, 8));
        var json = Encoding.UTF8.GetString(PolicyJson.Serialize(user));
        Assert.Contains("\"breaksOffDate\":\"2026-12-08\"", json);
        Assert.Equal(new DateOnly(2026, 12, 8), PolicyJson.Deserialize<PolicyUser>(Encoding.UTF8.GetBytes(json)).BreaksOffDate);
    }

    [Fact]
    public void Null_date_is_not_written()
    {
        var json = Encoding.UTF8.GetString(PolicyJson.Serialize(Kid(null)));
        Assert.DoesNotContain("breaksOffDate", json);
    }

    [Fact]
    public void Document_without_the_field_parses_as_null()
    {
        var json = """{"sid":"S-1","displayName":"Kid","isRestricted":true,"limit":null,"scheduleDays":[],"scheduleExceptions":[],"breakRule":null,"removed":false}""";
        Assert.Null(PolicyJson.Deserialize<PolicyUser>(Encoding.UTF8.GetBytes(json)).BreaksOffDate);
    }

    [Fact]
    public void Bad_date_does_not_parse()
    {
        var json = """{"sid":"S-1","displayName":"Kid","isRestricted":true,"limit":null,"scheduleDays":[],"scheduleExceptions":[],"breakRule":null,"removed":false,"breaksOffDate":"08.12.2026"}""";
        Assert.ThrowsAny<Exception>(() => PolicyJson.Deserialize<PolicyUser>(Encoding.UTF8.GetBytes(json)));
    }

    [Fact]
    public void Policy_with_a_date_is_valid() =>
        Assert.Null(PolicyContentValidator.Validate(Policy(Kid(new DateOnly(2026, 12, 8))), null).Error);

    [Fact]
    public void Day_off_needs_no_guard_key()
    {
        var policy = Policy(Kid(new DateOnly(2026, 12, 8)));
        Assert.Empty(PolicyFeatures.Required(policy));
        Assert.False(PolicyFeatures.WithGuard(policy).Settings.ContainsKey(PolicySettings.RequiresKey));
    }

    [Fact]
    public void This_PC_reports_the_feature()
    {
        Assert.Contains(PolicyFeatures.BreaksOffToday, PolicyFeatures.Known);
        Assert.Contains("breaks_off_today", PolicyFeatures.PollQueryValue.Split(','));
    }

    [Fact]
    public void Comparer_ignores_the_day_off()
    {
        // An older server drops the field at the Pairing; the day off only relaxes, so the Pairing goes on.
        Assert.Null(PolicyContentComparer.FirstDifference(Policy(Kid(new DateOnly(2026, 12, 8))), Policy(Kid(null))));
    }
}

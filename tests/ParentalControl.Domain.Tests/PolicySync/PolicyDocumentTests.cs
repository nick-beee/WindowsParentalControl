using System.Text;
using System.Text.Json;
using ParentalControl.Domain.PolicySync;
using static ParentalControl.Domain.Tests.PolicySync.PolicySyncTestData;

namespace ParentalControl.Domain.Tests.PolicySync;

public class PolicyDocumentTests
{
    [Fact]
    public void Round_trip_keeps_each_value()
    {
        var original = Revision(8);

        var bytes = PolicyJson.Serialize(original);
        var parsed = PolicyJson.Deserialize<PolicyRevisionDocument>(bytes);

        Assert.Equal(bytes, PolicyJson.Serialize(parsed));
        Assert.Equal(DeviceId, parsed.DeviceId);
        Assert.Equal(8, parsed.Revision);
        Assert.Equal(original.CreatedUtc, parsed.CreatedUtc);

        var kid = parsed.Policy.Users[0];
        Assert.Equal("S-1-5-21-1-2-3-1001", kid.Sid);
        Assert.True(kid.IsRestricted);
        Assert.False(kid.Removed);
        Assert.Equal(new PolicyLimit(120, "08:00", "20:00"), kid.Limit);
        Assert.Equal(new PolicyScheduleDay(6, 180, "09:00", "21:00"), Assert.Single(kid.ScheduleDays));
        Assert.Equal(new DateOnly(2026, 12, 24), Assert.Single(kid.ScheduleExceptions).Date);
        Assert.Equal(new PolicyBreakRule(true, 45, 10), kid.BreakRule);
        Assert.True(parsed.Policy.Users[1].Removed);
        Assert.Null(parsed.Policy.Users[1].Limit);

        Assert.Equal(original.Policy.AppCategories, parsed.Policy.AppCategories);
        Assert.Equal(original.Policy.AppRules, parsed.Policy.AppRules);
        Assert.Equal(original.Policy.Settings, parsed.Policy.Settings);
        Assert.Equal(original.Policy.BonusGrants, parsed.Policy.BonusGrants);
    }

    [Fact]
    public void Wire_names_are_fixed()
    {
        var document = new PolicyRevisionDocument("d1", 3, new DateTimeOffset(2026, 11, 30, 0, 0, 0, TimeSpan.Zero), new PolicyContent(
            [new PolicyUser("S-1", "Kid", true, new PolicyLimit(90, "08:00", "20:00"),
                [new PolicyScheduleDay(0, 60, "09:00", "18:00")],
                [new PolicyScheduleException(new DateOnly(2026, 12, 1), 30, "10:00", "11:00")],
                new PolicyBreakRule(true, 45, 10))],
            [new PolicyAppCategory("Games", 60, null)],
            [new PolicyAppRule("file", "a.exe", "Games", null, 15, false, true)],
            new Dictionary<string, string> { ["language_preset"] = "de" },
            [new PolicyBonusGrant("G1", "S-1", new DateOnly(2026, 11, 30), 30)]));

        var json = Encoding.UTF8.GetString(PolicyJson.Serialize(document));

        Assert.Equal(
            """{"deviceId":"d1","revision":3,"createdUtc":"2026-11-30T00:00:00+00:00","policy":{"users":[{"sid":"S-1","displayName":"Kid","isRestricted":true,"limit":{"dailyMinutes":90,"scheduleStart":"08:00","scheduleEnd":"20:00"},"scheduleDays":[{"dayOfWeek":0,"dailyMinutes":60,"scheduleStart":"09:00","scheduleEnd":"18:00"}],"scheduleExceptions":[{"date":"2026-12-01","dailyMinutes":30,"scheduleStart":"10:00","scheduleEnd":"11:00"}],"breakRule":{"enabled":true,"useMinutes":45,"breakMinutes":10},"removed":false}],"appCategories":[{"category":"Games","weekdayMinutes":60,"weekendMinutes":null}],"appRules":[{"matchType":"file","pattern":"a.exe","category":"Games","weekdayMinutes":null,"weekendMinutes":15,"isDefault":false,"isBlocked":true}],"settings":{"language_preset":"de"},"bonusGrants":[{"id":"G1","sid":"S-1","date":"2026-11-30","minutes":30}]}}""",
            json);
    }

    [Fact]
    public void Missing_removed_flag_means_not_removed()
    {
        var json = """{"sid":"S-1","displayName":"Kid","isRestricted":true,"limit":null,"scheduleDays":[],"scheduleExceptions":[],"breakRule":null}""";

        var user = PolicyJson.Deserialize<PolicyUser>(Encoding.UTF8.GetBytes(json));

        Assert.False(user.Removed);
    }

    [Fact]
    public void Unknown_property_is_ignored()
    {
        var json = """{"enabled":true,"useMinutes":45,"breakMinutes":10,"future":"x"}""";

        Assert.Equal(new PolicyBreakRule(true, 45, 10), PolicyJson.Deserialize<PolicyBreakRule>(Encoding.UTF8.GetBytes(json)));
    }

    [Theory]
    [InlineData("""{"enabled":true,"useMinutes":45}""")] // a required value is missing
    [InlineData("""{"category":null,"weekdayMinutes":1,"weekendMinutes":2}""")] // null for a value that is not nullable
    [InlineData("""{"enabled":true,"useMinutes":45,"breakMinutes":10,"breakMinutes":120}""")] // a duplicate property
    public void Strict_parse_refuses_a_bad_document(string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);

        Assert.ThrowsAny<JsonException>(() =>
            json.Contains("category") ? PolicyJson.Deserialize<PolicyAppCategory>(bytes) : (object)PolicyJson.Deserialize<PolicyBreakRule>(bytes));
    }
}

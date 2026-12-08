using System.Text.Json;
using ParentalControl.Domain.Categories;

namespace ParentalControl.Domain.PolicySync;

/// <summary>
/// Compares two policies by their meaning (central-policy-server, design D7, spec "The first policy comes from the PC").
/// The Pairing uses it: the first revision of the server must have the policy that the PC sent, so a server error never
/// changes the enforcement at the Pairing. The compare ignores the order of each list, the letter case of SIDs and App
/// Rule patterns, the display names, the Bonus Grants, a missing App Category (no limit, as the apply reads it), the
/// guard key <see cref="PolicySettings.RequiresKey"/>, a null list of Category Break Rules on one side (ADR 0017), and the day of Breaks Off Today (change
/// <c>bedtime-extension</c>: it only relaxes, and an older server drops it).
/// </summary>
public static class PolicyContentComparer
{
    /// <summary>A short English text that names the first difference, or null if the two policies are equal.</summary>
    public static string? FirstDifference(PolicyContent expected, PolicyContent actual)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(actual);

        var expectedUsers = Users(expected);
        var actualUsers = Users(actual);
        foreach (var sid in expectedUsers.Keys.Union(actualUsers.Keys).Order(StringComparer.Ordinal))
        {
            if (!expectedUsers.TryGetValue(sid, out var e))
                return $"user {sid} is new";
            if (!actualUsers.TryGetValue(sid, out var a))
                return $"user {sid} is missing";
            if (e.IsRestricted != a.IsRestricted || e.Removed != a.Removed)
                return $"user {sid}: the restriction differs";
            if (!Same(e.Limit, a.Limit))
                return $"user {sid}: the daily limit differs";
            if (!Same(e.ScheduleDays.OrderBy(d => d.DayOfWeek), a.ScheduleDays.OrderBy(d => d.DayOfWeek)))
                return $"user {sid}: the day schedules differ";
            if (!Same(e.ScheduleExceptions.OrderBy(x => x.Date), a.ScheduleExceptions.OrderBy(x => x.Date)))
                return $"user {sid}: the schedule exceptions differ";
            if (!Same(e.BreakRule, a.BreakRule))
                return $"user {sid}: the Break Rule differs";
            // A null list is a side that does not know the field (an older PC or server): no difference (ADR 0017).
            if (e.CategoryBreakRules is { } eRules && a.CategoryBreakRules is { } aRules
                && !CategoryBreakRules(eRules).SequenceEqual(CategoryBreakRules(aRules)))
                return $"user {sid}: the Category Break Rules differ";
        }

        var expectedCategories = Categories(expected);
        var actualCategories = Categories(actual);
        foreach (var name in expectedCategories.Keys.Union(actualCategories.Keys).Order(StringComparer.Ordinal))
        {
            var e = expectedCategories.GetValueOrDefault(name, (null, null));
            var a = actualCategories.GetValueOrDefault(name, (null, null));
            if (e != a)
                return $"the limit of the App Category {name} differs";
        }

        var expectedRules = Rules(expected);
        var actualRules = Rules(actual);
        foreach (var key in expectedRules.Keys.Union(actualRules.Keys).Order(StringComparer.Ordinal))
        {
            if (!expectedRules.TryGetValue(key, out var e))
                return $"the App Rule {key} is new";
            if (!actualRules.TryGetValue(key, out var a))
                return $"the App Rule {key} is missing";
            if (e != a)
                return $"the App Rule {key} differs";
        }

        foreach (var key in expected.Settings.Keys.Union(actual.Settings.Keys).Order(StringComparer.Ordinal))
        {
            // The guard key is never stored on the PC; the server adds it to a revision (ADR 0017).
            if (key == PolicySettings.RequiresKey)
                continue;
            if (!expected.Settings.TryGetValue(key, out var e) || !actual.Settings.TryGetValue(key, out var a) || e != a)
                return $"the setting {key} differs";
        }
        return null;
    }

    private static Dictionary<string, PolicyUser> Users(PolicyContent policy)
    {
        var map = new Dictionary<string, PolicyUser>(StringComparer.Ordinal);
        foreach (var user in policy.Users)
            map[user.Sid.ToUpperInvariant()] = user;
        return map;
    }

    /// <summary>The limit of each App Category by its canonical name; a category without an entry has no limit.</summary>
    private static Dictionary<string, (int?, int?)> Categories(PolicyContent policy)
    {
        var map = new Dictionary<string, (int?, int?)>(StringComparer.Ordinal);
        foreach (var item in policy.AppCategories)
        {
            var name = AppCategories.TryParse(item.Category, out var category) ? category.ToString() : item.Category;
            map[name] = (item.WeekdayMinutes, item.WeekendMinutes);
        }
        return map;
    }

    /// <summary>The App Rules by (match type, pattern without letter case), with the values that the apply writes.</summary>
    private static Dictionary<string, (string, int?, int?, bool, bool)> Rules(PolicyContent policy)
    {
        var map = new Dictionary<string, (string, int?, int?, bool, bool)>(StringComparer.Ordinal);
        foreach (var rule in policy.AppRules)
        {
            var category = AppCategories.TryParse(rule.Category, out var parsed) ? parsed.ToString() : rule.Category;
            map[rule.MatchType + ":" + rule.Pattern.ToUpperInvariant()] =
                (category, rule.WeekdayMinutes, rule.WeekendMinutes, rule.IsDefault, rule.IsBlocked);
        }
        return map;
    }

    /// <summary>The Category Break Rules by canonical category name, in order.</summary>
    private static List<(string, bool, int, int)> CategoryBreakRules(IEnumerable<PolicyCategoryBreakRule> rules) =>
        rules.Where(r => r is not null).Select(r => (AppCategories.TryParse(r.Category, out var c) ? c.ToString() : r.Category, r.Enabled, r.UseMinutes, r.BreakMinutes))
            .OrderBy(r => r.Item1, StringComparer.Ordinal).ToList();

    private static bool Same<T>(T expected, T actual) =>
        JsonSerializer.Serialize(expected).Equals(JsonSerializer.Serialize(actual), StringComparison.Ordinal);
}

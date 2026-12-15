using System.Globalization;
using ParentalControl.Domain.Breaks;
using ParentalControl.Domain.Categories;

namespace ParentalControl.Domain.PolicySync;

/// <summary>An App Rule of a Policy Revision after the check: the parsed match type and category, the stored pattern.</summary>
/// <param name="Pattern">The pattern in the stored form of <see cref="AppRule.NormalizePattern"/>.</param>
/// <param name="AppLimit">The App Limit, or null if the rule has no App Limit.</param>
/// <param name="Exception">The Rule Exception. A rule without the field gets it from <c>isBlocked</c> (category-allow-deny, design D9).</param>
public sealed record ValidPolicyRule(RuleMatchType MatchType, string Pattern, AppCategory Category, DailyLimit? AppLimit,
    bool IsDefault, RuleException Exception);

/// <summary>The result of <see cref="PolicyContentValidator.Validate"/>. The lists are set only if <see cref="Error"/> is null.</summary>
/// <param name="CategoryLimits">
/// A limit for each value of <see cref="AppCategories.All"/>; a category that the revision does not name has no limit. The
/// one exception is Browser: without it in the revision (an older server), this map has no Browser, and the PC keeps its
/// stored limit (category-allow-deny, design D9).
/// </param>
/// <param name="CategoryModes">Only the modes that the revision names. The PC keeps the stored mode of each other category.</param>
public sealed record PolicyValidationResult(string? Error, IReadOnlyDictionary<AppCategory, DailyLimit> CategoryLimits,
    IReadOnlyDictionary<AppCategory, CategoryMode> CategoryModes, IReadOnlyList<ValidPolicyRule> Rules)
{
    public bool IsValid => Error is null;
}

/// <summary>
/// The value check of the policy of a Policy Revision before the apply (design D8, D9). The apply writes the tables with
/// SQL and skips the checks of the repositories, so this check refuses each value that the repositories and the
/// readers of the enforcement refuse: a time that is not "HH:mm", minutes out of range, a weekday outside 0 to 6, a
/// Break Rule out of range, a Category Break Rule for System, for an unknown category, two times for one category or out of
/// range, an unknown App Category, a Category Mode or a Rule Exception that is not known or not allowed, an App Rule that <see cref="AppRule.Validate"/> refuses, and two
/// rows with the same key. One bad value makes the whole revision invalid: the PC keeps the applied policy.
/// </summary>
public static class PolicyContentValidator
{
    public const int MaxBonusGrantMinutes = DailyLimit.MaxMinutes;

    /// <param name="protectedPrograms">The protected programs of this PC, for the block check of a folder rule.</param>
    public static PolicyValidationResult Validate(PolicyContent policy, ProtectedPrograms? protectedPrograms)
    {
        ArgumentNullException.ThrowIfNull(policy);
        var empty = new Dictionary<AppCategory, DailyLimit>();

        var sids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var user in policy.Users)
        {
            if (!sids.Add(user.Sid))
                return Refused($"The user {user.Sid} is two times in the revision.");
            if (UserError(user) is { } error)
                return Refused($"User {user.Sid}: {error}");
        }

        var limits = AppCategories.All.ToDictionary(c => c, _ => DailyLimit.None);
        var modes = new Dictionary<AppCategory, CategoryMode>();
        var namedCategories = new HashSet<AppCategory>();
        foreach (var item in policy.AppCategories)
        {
            if (!AppCategories.TryParse(item.Category, out var category))
                return Refused($"The App Category '{item.Category}' is not known.");
            if (!namedCategories.Add(category))
                return Refused($"The App Category {category} is two times in the revision.");
            var limit = new DailyLimit(item.WeekdayMinutes, item.WeekendMinutes);
            if (!limit.IsValid)
                return Refused($"The limit of {category} must be from 0 to {DailyLimit.MaxMinutes} minutes.");
            if (category == AppCategory.System && !limit.IsNone)
                return Refused("System cannot have a limit.");
            limits[category] = limit;
            if (item.Mode is not null)
            {
                if (!CategoryModes.TryParse(item.Mode, out var mode))
                    return Refused($"The Category Mode '{item.Mode}' of {category} is not known.");
                if (!CategoryModes.IsAllowed(category, mode))
                    return Refused($"{category} cannot be blocked.");
                modes[category] = mode;
            }
        }
        if (!namedCategories.Contains(AppCategory.Browser))
            limits.Remove(AppCategory.Browser);

        var rules = new List<ValidPolicyRule>();
        var ruleKeys = new HashSet<(RuleMatchType, string)>(new RuleKeyComparer());
        foreach (var item in policy.AppRules)
        {
            RuleMatchType type;
            switch (item.MatchType)
            {
                case "file": type = RuleMatchType.File; break;
                case "folder": type = RuleMatchType.Folder; break;
                case "package": type = RuleMatchType.Package; break;
                default: return Refused($"The match type '{item.MatchType}' of an App Rule is not known.");
            }
            if (!AppCategories.TryParse(item.Category, out var category))
                return Refused($"The App Category '{item.Category}' of an App Rule is not known.");
            DailyLimit? appLimit = item.WeekdayMinutes is null && item.WeekendMinutes is null
                ? null
                : new DailyLimit(item.WeekdayMinutes, item.WeekendMinutes);
            if (!RuleExceptions.TryParse(item.Exception, out var exception))
            {
                if (item.Exception is not null)
                    return Refused($"The Rule Exception '{item.Exception}' of the App Rule '{item.Pattern}' is not known.");
                exception = RuleExceptions.FromBlockSwitch(item.IsBlocked);
            }
            if (AppRule.Validate(type, item.Pattern, category, appLimit, exception, protectedPrograms) is { } error)
                return Refused($"The App Rule '{item.Pattern}' is not valid: {error}");
            var pattern = AppRule.NormalizePattern(type, item.Pattern)!;
            if (!ruleKeys.Add((type, pattern)))
                return Refused($"The App Rule '{pattern}' is two times in the revision.");
            rules.Add(new ValidPolicyRule(type, pattern, category, appLimit, item.IsDefault, exception));
        }

        var grantIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var grant in policy.BonusGrants)
        {
            if (!grantIds.Add(grant.Id))
                return Refused($"The Bonus Grant {grant.Id} is two times in the revision.");
            if (grant.Minutes is < 1 or > MaxBonusGrantMinutes)
                return Refused($"The Bonus Grant {grant.Id} must have 1 to {MaxBonusGrantMinutes} minutes.");
        }

        return new PolicyValidationResult(null, limits, modes, rules);

        PolicyValidationResult Refused(string error) => new(error, empty, new Dictionary<AppCategory, CategoryMode>(), []);
    }

    /// <summary>True if the text is a time of day in the stored form "HH:mm" (00:00 to 23:59).</summary>
    public static bool IsTimeOfDay(string? text) =>
        text is { Length: 5 } && text[2] == ':'
        && int.TryParse(text.AsSpan(0, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var hour) && hour < 24
        && int.TryParse(text.AsSpan(3, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var minute) && minute < 60;

    private static string? UserError(PolicyUser user)
    {
        if (user.Limit is { } limit && WindowError(limit.DailyMinutes, limit.ScheduleStart, limit.ScheduleEnd) is { } limitError)
            return "limit: " + limitError;

        var days = new HashSet<int>();
        foreach (var day in user.ScheduleDays)
        {
            if (day.DayOfWeek is < 0 or > 6)
                return $"the weekday {day.DayOfWeek} is not 0 (Sunday) to 6 (Saturday).";
            if (!days.Add(day.DayOfWeek))
                return $"the weekday {day.DayOfWeek} has two day schedules.";
            if (WindowError(day.DailyMinutes, day.ScheduleStart, day.ScheduleEnd) is { } dayError)
                return $"day schedule {day.DayOfWeek}: {dayError}";
        }

        var dates = new HashSet<DateOnly>();
        foreach (var exception in user.ScheduleExceptions)
        {
            if (!dates.Add(exception.Date))
                return $"the date {exception.Date:yyyy-MM-dd} has two schedule exceptions.";
            if (WindowError(exception.DailyMinutes, exception.ScheduleStart, exception.ScheduleEnd) is { } excError)
                return $"schedule exception {exception.Date:yyyy-MM-dd}: {excError}";
        }

        if (user.BreakRule is { } rule && !new BreakRule(rule.Enabled, rule.UseMinutes, rule.BreakMinutes).IsValid)
            return $"the Break Rule must have {BreakRule.MinUseMinutes} to {BreakRule.MaxUseMinutes} minutes of use and " +
                   $"{BreakRule.MinBreakMinutes} to {BreakRule.MaxBreakMinutes} minutes of break.";

        if (user.CategoryBreakRules is { } categoryRules)
        {
            var categories = new HashSet<AppCategory>();
            foreach (var item in categoryRules)
            {
                if (item is null)
                    return "a Category Break Rule is null.";
                if (!AppCategories.TryParse(item.Category, out var category))
                    return $"the App Category '{item.Category}' of a Category Break Rule is not known.";
                if (CategoryBreakRule.Error(category, item.UseMinutes, item.BreakMinutes) is { } error)
                    return $"Category Break Rule {category}: {error}";
                if (!categories.Add(category))
                    return $"the App Category {category} has two Category Break Rules.";
            }
        }
        return null;
    }

    private static string? WindowError(int dailyMinutes, string start, string end)
    {
        if (dailyMinutes is < 0 or > DailyLimit.MaxMinutes)
            return $"the daily minutes must be from 0 to {DailyLimit.MaxMinutes}.";
        if (!IsTimeOfDay(start) || !IsTimeOfDay(end))
            return "the times must have the form HH:mm.";
        return null;
    }

    /// <summary>The key of an App Rule: the match type and the pattern without letter case, as the UNIQUE of <c>app_rules</c>.</summary>
    private sealed class RuleKeyComparer : IEqualityComparer<(RuleMatchType Type, string Pattern)>
    {
        public bool Equals((RuleMatchType Type, string Pattern) x, (RuleMatchType Type, string Pattern) y) =>
            x.Type == y.Type && string.Equals(x.Pattern, y.Pattern, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode((RuleMatchType Type, string Pattern) obj) =>
            HashCode.Combine(obj.Type, StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Pattern));
    }
}

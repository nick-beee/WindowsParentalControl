using ParentalControl.Domain.Categories;

namespace ParentalControl.Domain.Breaks;

/// <summary>
/// The Category Break Rule of a Restricted User for one App Category (change <c>category-breaks</c>, design D1): after
/// <see cref="UseMinutes"/> minutes of Category Play Time, a Category Break of <see cref="BreakMinutes"/> minutes starts.
/// A category without a stored rule has no Category Break; there is no default rule. System never has a rule.
/// </summary>
public sealed record CategoryBreakRule(bool Enabled, int UseMinutes, int BreakMinutes)
{
    public const int MinUseMinutes = BreakRule.MinUseMinutes;
    public const int MaxUseMinutes = BreakRule.MaxUseMinutes;
    public const int MinBreakMinutes = BreakRule.MinBreakMinutes;
    public const int MaxBreakMinutes = BreakRule.MaxBreakMinutes;

    /// <summary>The minutes of Category Play Time before a Category Break at which the first warning comes.</summary>
    public const int FirstWarningMinutes = 5;

    /// <summary>The minutes of Category Play Time before a Category Break at which the last warning comes.</summary>
    public const int LastWarningMinutes = 1;

    /// <summary>The values of the form for a category without a stored rule: off, 45 minutes of play, 10 minutes of break.</summary>
    public static CategoryBreakRule FormDefault { get; } = new(false, 45, 10);

    /// <summary>The categories that can have a rule: each App Category except System.</summary>
    public static IReadOnlyList<AppCategory> AllowedCategories { get; } =
        AppCategories.All.Where(c => c != AppCategory.System).ToList();

    public static bool IsAllowedCategory(AppCategory category) =>
        Enum.IsDefined(category) && category != AppCategory.System;

    public static bool IsValidUseMinutes(int minutes) => minutes is >= MinUseMinutes and <= MaxUseMinutes;

    public static bool IsValidBreakMinutes(int minutes) => minutes is >= MinBreakMinutes and <= MaxBreakMinutes;

    /// <summary>True if both values are in range. The range check does not depend on <see cref="Enabled"/>.</summary>
    public bool IsValid => IsValidUseMinutes(UseMinutes) && IsValidBreakMinutes(BreakMinutes);

    /// <summary>A short English text of the range error for a category, or null if the rule is valid.</summary>
    public static string? Error(AppCategory category, int useMinutes, int breakMinutes)
    {
        if (!IsAllowedCategory(category))
            return category == AppCategory.System ? "System cannot have a Category Break Rule." : "The App Category is not known.";
        if (!IsValidUseMinutes(useMinutes) || !IsValidBreakMinutes(breakMinutes))
            return $"A Category Break Rule must have {MinUseMinutes} to {MaxUseMinutes} minutes of play and " +
                   $"{MinBreakMinutes} to {MaxBreakMinutes} minutes of break.";
        return null;
    }
}

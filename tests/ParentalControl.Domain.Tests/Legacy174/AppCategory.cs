// A copy of the code of v1.7.4 (Categories/AppCategory.cs), for the tests of the Legacy Shape (category-allow-deny, task 1.6).
// Do not change it: it is the check that a PC with v1.7.4 runs on a Policy Revision.
using ParentalControl.Domain.Categories;

namespace ParentalControl.Domain.Tests.Legacy174;

/// <summary>
/// The fixed set of App Categories. An exe that no App Rule matches is in <see cref="Unknown"/>.
/// The service never counts and never suspends <see cref="System"/>.
/// </summary>
public enum AppCategory
{
    Games,
    Video,
    Social,
    Study,
    Creative,
    System,
    Unknown,
}

public static class AppCategories
{
    public static IReadOnlyList<AppCategory> All { get; } = Enum.GetValues<AppCategory>();

    /// <summary>Parses the stored name of a category. The parse ignores letter case.</summary>
    public static bool TryParse(string? text, out AppCategory category)
    {
        category = AppCategory.Unknown;
        if (string.IsNullOrWhiteSpace(text) || text.Trim().All(char.IsDigit))
            return false; // Enum.TryParse accepts numbers. A stored category is always a name.
        return Enum.TryParse(text.Trim(), ignoreCase: true, out category) && Enum.IsDefined(category);
    }
}

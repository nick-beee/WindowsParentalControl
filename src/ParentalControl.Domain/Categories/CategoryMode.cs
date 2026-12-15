namespace ParentalControl.Domain.Categories;

/// <summary>
/// The Category Mode of an App Category (category-allow-deny, design D1). It is global, as the Category Limit: column
/// <c>app_categories.mode</c>, field <c>mode</c> of a Policy Revision.
/// </summary>
public enum CategoryMode
{
    /// <summary>The limits of the category apply.</summary>
    Allowed,

    /// <summary>Each exe whose App Rule puts it into the category and has <see cref="RuleException.Inherit"/> is a Blocked Program.</summary>
    Blocked,
}

/// <summary>The rules and the stored names of the Category Modes.</summary>
public static class CategoryModes
{
    public const string AllowedName = "allowed";
    public const string BlockedName = "blocked";

    /// <summary>The mode of each category when the system creates it: Browser is Blocked, each other category is Allowed.</summary>
    public static IReadOnlyDictionary<AppCategory, CategoryMode> Defaults { get; } =
        AppCategories.All.ToDictionary(c => c, Default);

    public static CategoryMode Default(AppCategory category) =>
        category == AppCategory.Browser ? CategoryMode.Blocked : CategoryMode.Allowed;

    /// <summary>
    /// False for Blocked on System (the service never counts or suspends System) and on Unknown (it would be an allow-list:
    /// each installer and helper exe without a rule would close at its start, design D2).
    /// </summary>
    public static bool IsAllowed(AppCategory category, CategoryMode mode) =>
        mode == CategoryMode.Allowed || category is not (AppCategory.System or AppCategory.Unknown);

    /// <summary>True if the parent can change the mode of the category.</summary>
    public static bool IsEditable(AppCategory category) => IsAllowed(category, CategoryMode.Blocked);

    /// <summary>
    /// The mode of the category in <paramref name="modes"/>. A missing category has its default, and a mode that
    /// <see cref="IsAllowed"/> refuses (a changed database) counts as Allowed, so System and Unknown are never Blocked.
    /// </summary>
    public static CategoryMode Of(IReadOnlyDictionary<AppCategory, CategoryMode>? modes, AppCategory category)
    {
        var mode = modes is not null && modes.TryGetValue(category, out var stored) ? stored : Default(category);
        return IsAllowed(category, mode) ? mode : CategoryMode.Allowed;
    }

    public static string ToText(CategoryMode mode) => mode switch
    {
        CategoryMode.Allowed => AllowedName,
        CategoryMode.Blocked => BlockedName,
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
    };

    /// <summary>Parses the stored name. Only the two exact names are valid.</summary>
    public static bool TryParse(string? text, out CategoryMode mode)
    {
        mode = text == BlockedName ? CategoryMode.Blocked : CategoryMode.Allowed;
        return text is AllowedName or BlockedName;
    }
}

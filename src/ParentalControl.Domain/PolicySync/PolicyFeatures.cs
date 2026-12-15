using System.Collections.Frozen;

namespace ParentalControl.Domain.PolicySync;

/// <summary>
/// The policy features between the PC and the Policy Server (ADR 0017, change <c>category-breaks</c>, design D10).
/// <list type="bullet">
/// <item>The settings key <see cref="PolicySettings.RequiresKey"/> of a Policy Revision names the features that the PC
/// must know to enforce the revision, as a list with commas. The PC refuses the whole revision if it does not know one
/// of them (<see cref="PolicyRevisionCheck"/>), and never stores the key.</item>
/// <item>The PC names the features that it knows in the query parameter <see cref="QueryParameter"/> of each signed poll
/// (<see cref="PollQueryValue"/>), so the server can trust the list as the statement of that device.</item>
/// </list>
/// </summary>
public static class PolicyFeatures
{
    /// <summary>The Category Break Rules of a Policy Revision (field <c>categoryBreakRules</c>).</summary>
    public const string CategoryBreaks = "category_breaks";

    /// <summary>
    /// The day of Breaks Off Today of a user (field <c>breaksOffDate</c>, change <c>bedtime-extension</c>, design D4). It
    /// is never in <see cref="Required"/>: it only relaxes, so a PC that drops it restricts more. The server uses the
    /// feature only to refuse the day off for a PC that would not apply it.
    /// </summary>
    public const string BreaksOffToday = "breaks_off_today";

    /// <summary>
    /// The Category Modes, the Rule Exceptions and the category Browser (fields <c>mode</c> and <c>exception</c>, change
    /// <c>category-allow-deny</c>, design D9). A PC without it gets each revision in the Legacy Shape
    /// (<see cref="LegacyShape"/>, ADR 0020). Only if that shape is not exact, the server writes the full shape with this
    /// feature in the guard key.
    /// </summary>
    public const string CategoryModes = "category_modes";

    /// <summary>The query parameter of the poll target with the features of the PC.</summary>
    public const string QueryParameter = "features";

    /// <summary>The longest name of a feature.</summary>
    public const int MaxNameLength = 32;

    /// <summary>
    /// The features that this PC enforces. A name joins the set only in the change that makes the PC apply and enforce
    /// it, so that a revision with the guard key never applies on a PC that would drop the item (fail closed).
    /// </summary>
    public static IReadOnlySet<string> Known { get; } = new[] { CategoryBreaks, BreaksOffToday, CategoryModes }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>The value of <see cref="QueryParameter"/> for this PC: the known features with commas, in order.</summary>
    public static string PollQueryValue => string.Join(',', Known.Order(StringComparer.Ordinal));

    /// <summary>
    /// The names in a list with commas. Null if a name is not a valid feature name (letters, digits and '_', at most
    /// <see cref="MaxNameLength"/> characters): such a list is refused as a whole.
    /// </summary>
    public static IReadOnlyList<string>? Parse(string? value)
    {
        if (value is null) return null;
        var names = new List<string>();
        foreach (var part in value.Split(',', StringSplitOptions.TrimEntries))
        {
            if (!IsName(part)) return null;
            if (!names.Contains(part, StringComparer.Ordinal)) names.Add(part);
        }
        return names;
    }

    /// <summary>
    /// The features of the list that the PC does not know; an empty list if each is known. An invalid or empty list gives
    /// its whole text as the one unknown entry, so it is refused too.
    /// </summary>
    public static IReadOnlyList<string> Unknown(string? value, IReadOnlySet<string>? known = null)
    {
        var names = Parse(value);
        if (names is null || names.Count == 0) return [value ?? ""];
        var set = known ?? Known;
        return names.Where(n => !set.Contains(n)).ToList();
    }

    /// <summary>The features in the value of a poll query parameter. Invalid names are left out; null gives none.</summary>
    public static IReadOnlyList<string> ParseReported(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? []
            : value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(IsName).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();

    /// <summary>
    /// The features that a PC must know to enforce the policy: <see cref="CategoryBreaks"/> if a user has a Category Break
    /// Rule that is on. A rule that is off restricts nothing, so an older PC can drop it; a removed user is not restricted.
    /// </summary>
    public static IReadOnlyList<string> Required(PolicyContent policy) =>
        policy.Users.Any(u => !u.Removed && u.CategoryBreakRules?.Any(r => r is not null && r.Enabled) == true) ? [CategoryBreaks] : [];

    /// <summary>
    /// The policy with the guard key <see cref="PolicySettings.RequiresKey"/> when it needs a feature, and without the key
    /// otherwise (ADR 0017, decision 1). The Policy Server builds each revision through it.
    /// </summary>
    /// <param name="requireCategoryModes">True adds <see cref="CategoryModes"/>: the full shape for a PC that does not know
    /// it, because the Legacy Shape is not exact (ADR 0020, decision 3).</param>
    public static PolicyContent WithGuard(PolicyContent policy, bool requireCategoryModes = false)
    {
        var settings = policy.Settings.Where(kv => kv.Key != PolicySettings.RequiresKey)
            .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
        IReadOnlyList<string> required = requireCategoryModes ? [.. Required(policy), CategoryModes] : Required(policy);
        if (required.Count > 0)
            settings[PolicySettings.RequiresKey] = string.Join(',', required);
        return policy with { Settings = settings };
    }

    private static bool IsName(string name) =>
        name.Length is > 0 and <= MaxNameLength && name.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '_');
}

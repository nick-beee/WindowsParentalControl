using ParentalControl.Domain.Categories;

namespace ParentalControl.Domain.PolicySync;

/// <summary>The category and the block switch of an App Rule as a version before category-allow-deny reads them.</summary>
public readonly record struct LegacyRule(AppCategory Category, bool IsBlocked);

/// <summary>The result of <see cref="LegacyShape.Project"/>.</summary>
/// <param name="Content">The policy for a PC without the Policy Feature <see cref="PolicyFeatures.CategoryModes"/>.</param>
/// <param name="Exact">True if such a PC makes the same block, limit and break decision for each exe.</param>
public sealed record LegacyShapeResult(PolicyContent Content, bool Exact);

/// <summary>
/// The Legacy Shape (category-allow-deny, design D7; ADR 0020): the projection of the Category Modes, the Rule Exceptions
/// and the category Browser into the form that a version before this change reads. One function serves the old columns of
/// <c>app_rules</c> on the PC, the revision of the Policy Server for an older PC, and the 409 check of the server, so they
/// cannot disagree.
/// </summary>
public static class LegacyShape
{
    /// <summary>
    /// The legacy form of one rule: Browser as Unknown, and the Effective Block as the block switch. A folder rule that cannot
    /// carry a block (<see cref="AppRule.CanCarryBlock"/>) has no block: an older PC refuses a revision with it, and the
    /// programs below these folders are never blocked, so the enforcement does not change. A file rule keeps its block, also
    /// for <c>msedgewebview2.exe</c>: such an exe outside the trusted folder is an ordinary exe. An older PC refuses a
    /// revision with this block, so the shape is then not exact (<see cref="Project"/>).
    /// </summary>
    /// <param name="modes">The Category Modes; null gives the defaults.</param>
    public static LegacyRule OfRule(AppRule rule, IReadOnlyDictionary<AppCategory, CategoryMode>? modes, ProtectedPrograms? protectedPrograms) =>
        new(rule.Category == AppCategory.Browser ? AppCategory.Unknown : rule.Category,
            EffectiveBlock.Of(rule, modes)
            && (rule.MatchType != RuleMatchType.Folder || CanCarryBlock(rule, protectedPrograms)));

    private static bool CanCarryBlock(AppRule rule, ProtectedPrograms? protectedPrograms) =>
        AppRule.CanCarryBlock(rule.MatchType, AppRule.NormalizePattern(rule.MatchType, rule.Pattern) ?? rule.Pattern, protectedPrograms);

    /// <summary>
    /// Reads a stored rule of the PC (design D8). <paramref name="stored"/> has the category and the exception of the truth
    /// columns, or is null if they are empty. If they are empty, or if their Legacy Shape is not the stored one, an older
    /// version wrote the row last (after a rollback). Then the legacy columns are the truth.
    /// </summary>
    /// <param name="legacyRule">The rule with the legacy category; its exception is not used.</param>
    public static AppRule ReadStored(AppRule? stored, AppRule legacyRule, bool legacyBlocked,
        IReadOnlyDictionary<AppCategory, CategoryMode>? modes, ProtectedPrograms? protectedPrograms) =>
        stored is not null && OfRule(stored, modes, protectedPrograms) == new LegacyRule(legacyRule.Category, legacyBlocked)
            ? stored
            : legacyRule with { Exception = RuleExceptions.FromBlockSwitch(legacyBlocked) };

    /// <summary>
    /// The Legacy Shape of a full policy: no category Browser, no field <c>mode</c>, no field <c>exception</c>, no Category
    /// Break Rule of Browser, and each rule as <see cref="OfRule"/> gives it. It is exact only if each rule of Browser has
    /// the Effective Block, no Package Rule and no file rule for a protected file name has the Effective Block, and no
    /// Category Break Rule of Browser is on (a removed user has no rules on the PC).
    /// </summary>
    /// <param name="policy">A policy that <see cref="PolicyContentValidator"/> accepts.</param>
    public static LegacyShapeResult Project(PolicyContent policy, ProtectedPrograms? protectedPrograms)
    {
        ArgumentNullException.ThrowIfNull(policy);
        var modes = ModesOf(policy);
        var exact = true;

        var rules = new List<PolicyAppRule>();
        foreach (var item in policy.AppRules)
        {
            var rule = RuleOf(item);
            var blocked = EffectiveBlock.Of(rule, modes);
            if ((rule.Category == AppCategory.Browser && !blocked)
                || (blocked && rule.MatchType == RuleMatchType.Package)
                || (blocked && rule.MatchType == RuleMatchType.File && !CanCarryBlock(rule, protectedPrograms)))
                exact = false;
            var legacy = OfRule(rule, modes, protectedPrograms);
            rules.Add(item with { Category = legacy.Category.ToString(), IsBlocked = legacy.IsBlocked, Exception = null });
        }

        var users = policy.Users.Select(u =>
        {
            if (u.CategoryBreakRules is not { } breaks)
                return u;
            if (!u.Removed && breaks.Any(b => b.Enabled && IsBrowser(b.Category)))
                exact = false;
            return u with { CategoryBreakRules = breaks.Where(b => !IsBrowser(b.Category)).ToList() };
        }).ToList();

        var categories = policy.AppCategories.Where(c => !IsBrowser(c.Category)).Select(c => c with { Mode = null }).ToList();
        return new LegacyShapeResult(policy with { Users = users, AppCategories = categories, AppRules = rules }, exact);
    }

    /// <summary>
    /// The Category Usage for a server without the feature <see cref="PolicyFeatures.CategoryModes"/> (design D14): the
    /// minutes of Browser go to Unknown, and there is no row for Browser. The sum is at most one day, because the server
    /// refuses the whole upload for a larger value.
    /// </summary>
    public static IReadOnlyDictionary<string, int> CategoryUsage(IReadOnlyDictionary<string, int> usage)
    {
        if (!usage.Keys.Any(IsBrowser))
            return usage;
        var result = usage.Where(kv => !IsBrowser(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
        var unknown = nameof(AppCategory.Unknown);
        result[unknown] = Math.Min(DailyLimit.MaxMinutes,
            result.GetValueOrDefault(unknown) + usage.Where(kv => IsBrowser(kv.Key)).Sum(kv => kv.Value));
        return result;
    }

    /// <summary>The Category Modes of a policy; a missing mode is the default.</summary>
    private static Dictionary<AppCategory, CategoryMode> ModesOf(PolicyContent policy)
    {
        var modes = new Dictionary<AppCategory, CategoryMode>();
        foreach (var item in policy.AppCategories)
        {
            if (AppCategories.TryParse(item.Category, out var category) && CategoryModes.TryParse(item.Mode, out var mode))
                modes[category] = mode;
        }
        return modes;
    }

    private static AppRule RuleOf(PolicyAppRule item)
    {
        if (!AppCategories.TryParse(item.Category, out var category))
            throw new ArgumentException($"The App Category '{item.Category}' is not known.");
        var type = item.MatchType switch
        {
            "file" => RuleMatchType.File,
            "folder" => RuleMatchType.Folder,
            "package" => RuleMatchType.Package,
            _ => throw new ArgumentException($"The match type '{item.MatchType}' is not known."),
        };
        return new AppRule(0, type, item.Pattern, category, null,
            RuleExceptions.TryParse(item.Exception, out var exception) ? exception : RuleExceptions.FromBlockSwitch(item.IsBlocked));
    }

    private static bool IsBrowser(string category) => AppCategories.TryParse(category, out var parsed) && parsed == AppCategory.Browser;
}

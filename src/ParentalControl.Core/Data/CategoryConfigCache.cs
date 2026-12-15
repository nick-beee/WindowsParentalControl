using ParentalControl.Domain.Categories;

namespace ParentalControl.Core.Data;

/// <summary>
/// An in-memory copy of the Category Limits, the Category Modes and the App Rules, with a resolver and a calculator.
/// The category and rule repositories reset it on each write in this process.
/// </summary>
public static class CategoryConfigCache
{
    /// <param name="BuiltUtc">
    /// The time after the read of the rules and the modes. A change of a rule or of a Category Mode that the snapshot contains was committed before this time,
    /// so the block enforcer uses it as the earliest possible time of the block.
    /// </param>
    public sealed record Snapshot(
        IReadOnlyDictionary<AppCategory, DailyLimit> Limits,
        IReadOnlyList<AppRule> Rules,
        IReadOnlyDictionary<AppCategory, CategoryMode> Modes,
        CategoryResolver Resolver,
        CategoryLimitCalculator Calculator,
        DateTime BuiltUtc);

    private static readonly object Gate = new();
    private static Snapshot? _current;

    public static Snapshot Current
    {
        get
        {
            lock (Gate)
            {
                if (_current is not null)
                    return _current;
                var limits = CategoryRepository.GetLimits();
                var modes = CategoryRepository.GetModes();
                var rules = AppRuleRepository.GetAll();
                _current = Create(limits, modes, rules);
                return _current;
            }
        }
    }

    /// <summary>
    /// The snapshot for a reader that never got a good read of <see cref="Current"/> (a database failure since the
    /// service start): the default rules of this computer, the default Package Rules and no limits. So System stays
    /// System, and no category or app is exhausted, because its usage and its limit are unknown (session-probe-and-agent-channel, design D14).
    /// </summary>
    public static Snapshot Fallback()
    {
        var rules = CategoryDefaults.Rules(CategoryRepository.LocalDefaultRuleFolders()).Concat(CategoryDefaults.PackageRules()).ToList();
        var limits = new Dictionary<AppCategory, DailyLimit>();
        return Create(limits, CategoryModes.Defaults, rules);
    }

    private static Snapshot Create(IReadOnlyDictionary<AppCategory, DailyLimit> limits, IReadOnlyDictionary<AppCategory, CategoryMode> modes,
        IReadOnlyList<AppRule> rules) =>
        new(limits, rules, modes, new CategoryResolver(rules, CategoryRepository.LocalWindowsAppsFolder(), modes),
            new CategoryLimitCalculator(limits, rules, modes), DateTime.UtcNow);

    /// <summary>Raised after a change of a Category Limit, a Category Mode or an App Rule. The Category enforcer listens.</summary>
    public static event Action? Changed;

    public static void Invalidate()
    {
        lock (Gate)
            _current = null;
        Changed?.Invoke();
    }
}

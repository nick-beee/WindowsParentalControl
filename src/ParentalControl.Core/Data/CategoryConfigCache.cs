using ParentalControl.Domain.Categories;

namespace ParentalControl.Core.Data;

/// <summary>
/// An in-memory copy of the Category Limits and the App Rules, with a resolver and a calculator.
/// The category and rule repositories reset it on each write in this process.
/// </summary>
public static class CategoryConfigCache
{
    /// <param name="BuiltUtc">
    /// The time after the read of the rules. A rule change that the snapshot contains was committed before this time,
    /// so the block enforcer uses it as the earliest possible time of the block.
    /// </param>
    public sealed record Snapshot(
        IReadOnlyDictionary<AppCategory, DailyLimit> Limits,
        IReadOnlyList<AppRule> Rules,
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
                var rules = AppRuleRepository.GetAll();
                _current = new Snapshot(limits, rules, new CategoryResolver(rules, CategoryRepository.LocalWindowsAppsFolder()), new CategoryLimitCalculator(limits, rules), DateTime.UtcNow);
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
        return new Snapshot(limits, rules, new CategoryResolver(rules, CategoryRepository.LocalWindowsAppsFolder()), new CategoryLimitCalculator(limits, rules), DateTime.UtcNow);
    }

    /// <summary>Raised after a change of a Category Limit or an App Rule. The Category enforcer listens.</summary>
    public static event Action? Changed;

    public static void Invalidate()
    {
        lock (Gate)
            _current = null;
        Changed?.Invoke();
    }
}

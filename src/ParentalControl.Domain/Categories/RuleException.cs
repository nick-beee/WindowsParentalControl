namespace ParentalControl.Domain.Categories;

/// <summary>
/// The Rule Exception of an App Rule (category-allow-deny, design D3): how the rule differs from the Category Mode of its
/// category. Column <c>app_rules.exception</c>, field <c>exception</c> of a Policy Revision.
/// </summary>
public enum RuleException
{
    /// <summary>The rule follows the Category Mode. The default.</summary>
    Inherit,

    /// <summary>The exes of the rule are not blocked, also in a Blocked category.</summary>
    Allow,

    /// <summary>The exes of the rule are blocked, also in an Allowed category.</summary>
    Block,
}

/// <summary>The stored names of the Rule Exceptions.</summary>
public static class RuleExceptions
{
    public const string InheritName = "inherit";
    public const string AllowName = "allow";
    public const string BlockName = "block";

    public static string ToText(RuleException exception) => exception switch
    {
        RuleException.Inherit => InheritName,
        RuleException.Allow => AllowName,
        RuleException.Block => BlockName,
        _ => throw new ArgumentOutOfRangeException(nameof(exception), exception, null),
    };

    /// <summary>Parses the stored name. Only the three exact names are valid.</summary>
    public static bool TryParse(string? text, out RuleException exception)
    {
        exception = text switch { AllowName => RuleException.Allow, BlockName => RuleException.Block, _ => RuleException.Inherit };
        return text is InheritName or AllowName or BlockName;
    }

    /// <summary>
    /// The exception of a rule of a version before category-allow-deny, which has only a block switch (design D6). No block
    /// gives <see cref="RuleException.Inherit"/>, never <see cref="RuleException.Allow"/>: an "always allow" that no
    /// parent set would beat a later block of the category.
    /// </summary>
    public static RuleException FromBlockSwitch(bool isBlocked) => isBlocked ? RuleException.Block : RuleException.Inherit;
}

/// <summary>
/// The Effective Block (design D4): the one function that decides if an App Rule blocks its exes. The resolver, the App
/// Limits, the Legacy Shape and the admin routes use it.
/// </summary>
public static class EffectiveBlock
{
    public static bool Of(AppRule rule, CategoryMode mode) =>
        rule.Exception == RuleException.Block || (rule.Exception == RuleException.Inherit && mode == CategoryMode.Blocked);

    /// <param name="modes">The Category Modes; null gives <see cref="CategoryModes.Defaults"/>.</param>
    public static bool Of(AppRule rule, IReadOnlyDictionary<AppCategory, CategoryMode>? modes) =>
        Of(rule, CategoryModes.Of(modes, rule.Category));
}

namespace ParentalControl.Domain.Categories;

public enum RuleMatchType
{
    /// <summary>The exact exe file name, for example "RobloxPlayerBeta.exe".</summary>
    File,

    /// <summary>A folder prefix of the full exe path, on a whole folder boundary.</summary>
    Folder,

    /// <summary>
    /// A Package Rule: the Package Family Name of a Store package, for example "Microsoft.WindowsNotepad_8wekyb3d8bbwe".
    /// It matches only an exe below a package folder in the real WindowsApps folder (<see cref="StorePackage"/>).
    /// </summary>
    Package,
}

/// <summary>
/// An App Rule: it maps an exe to one App Category. <see cref="AppLimit"/> is the optional App Limit.
/// With the Effective Block (<see cref="EffectiveBlock"/>: the <see cref="Exception"/> and the Category Mode), each exe that
/// the rule resolves is a Blocked Program. The rule then keeps its category and App Limit, and they apply again when the
/// block ends.
/// </summary>
public sealed record AppRule(long Id, RuleMatchType MatchType, string Pattern, AppCategory Category, DailyLimit? AppLimit = null,
    RuleException Exception = RuleException.Inherit)
{
    /// <summary>
    /// The name of the app in a child message: the file name without ".exe" for a file rule, the last folder name
    /// for a folder rule, the package name without the PublisherId for a Package Rule.
    /// </summary>
    public string DisplayName
    {
        get
        {
            if (MatchType == RuleMatchType.Package)
                return StorePackage.NameOf(Pattern);
            var name = WindowsPath.GetFileName(Pattern.TrimEnd('\\'));
            return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
        }
    }

    /// <summary>
    /// The stored form of a pattern: a trimmed file name, a canonical folder with a trailing "\", or a Package Family
    /// Name with the PublisherId in lower case. Returns null if the pattern is not valid for the match type.
    /// </summary>
    public static string? NormalizePattern(RuleMatchType matchType, string? pattern)
    {
        if (string.IsNullOrWhiteSpace(pattern))
            return null;

        switch (matchType)
        {
            case RuleMatchType.Folder:
                return WindowsPath.CanonicalizeFolder(pattern);
            case RuleMatchType.Package:
                return StorePackage.NormalizeFamilyName(pattern);
            case RuleMatchType.File:
                var name = pattern.Trim().Trim('"');
                if (name.Length == 0 || name.IndexOfAny(['\\', '/', ':', '\0', '*', '?']) >= 0 || name is "." or "..")
                    return null;
                return name;
            default:
                throw new ArgumentOutOfRangeException(nameof(matchType), matchType, null);
        }
    }

    /// <summary>
    /// Returns an error text, or null if the rule is valid. A System rule accepts only <see cref="RuleException.Inherit"/>.
    /// <see cref="RuleException.Block"/> is refused on a rule that cannot carry a block (<see cref="CanCarryBlock"/>). A
    /// Package Rule accepts each exception (category-allow-deny, design D4). Without <paramref name="protectedPrograms"/>, only the file names are checked.
    /// </summary>
    public static string? Validate(RuleMatchType matchType, string? pattern, AppCategory category, DailyLimit? appLimit,
        RuleException exception = RuleException.Inherit, ProtectedPrograms? protectedPrograms = null)
    {
        var normalized = NormalizePattern(matchType, pattern);
        if (normalized is null)
            return matchType switch
            {
                RuleMatchType.Folder => "The folder must be an absolute path, for example C:\\Games\\.",
                RuleMatchType.Package => "The Store app must be a package family name, for example Microsoft.WindowsNotepad_8wekyb3d8bbwe.",
                RuleMatchType.File => "The file name must be a name without a folder, for example game.exe.",
                _ => throw new ArgumentOutOfRangeException(nameof(matchType), matchType, null),
            };
        if (appLimit is not null && !appLimit.IsValid)
            return $"An App Limit must be from 0 to {DailyLimit.MaxMinutes} minutes.";
        if (category == AppCategory.System && appLimit is { IsNone: false })
            return "A rule for System cannot have an App Limit.";
        if (category == AppCategory.System && exception != RuleException.Inherit)
            return exception == RuleException.Block ? "A rule for System cannot have a block." : "A rule for System cannot have an exception.";
        if (exception == RuleException.Block && !CanCarryBlock(matchType, normalized, protectedPrograms))
            return matchType == RuleMatchType.Folder
                ? "The Windows folder and the Parental Control folder cannot have a block."
                : $"{normalized} cannot have a block.";
        return null;
    }

    /// <summary>
    /// False for a folder rule for a protected folder or a folder below one, and for a file rule for a protected file name
    /// (<see cref="ProtectedPrograms"/>). The exception <c>block</c> on such a rule is refused. For the Legacy Shape see
    /// <see cref="PolicySync.LegacyShape"/>. Without <paramref name="protectedPrograms"/>, only the file names are checked.
    /// </summary>
    /// <param name="normalizedPattern">The pattern in the form of <see cref="NormalizePattern"/>.</param>
    public static bool CanCarryBlock(RuleMatchType matchType, string normalizedPattern, ProtectedPrograms? protectedPrograms) => matchType switch
    {
        RuleMatchType.Folder => protectedPrograms is null || !protectedPrograms.IsProtectedFolder(normalizedPattern),
        RuleMatchType.File => !ProtectedPrograms.IsProtectedFileName(normalizedPattern),
        RuleMatchType.Package => true,
        _ => throw new ArgumentOutOfRangeException(nameof(matchType), matchType, null),
    };
}

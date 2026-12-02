namespace ParentalControl.Domain.Categories;

/// <summary>
/// The App Rule that the web admin makes or changes when the parent assigns a category to a row of the App Usage table
/// (app-identity, design D6): the file-name rule that decides the category of the exe if one exists, else the rule that
/// matches the app of the row most narrowly. The App Name never takes part, because it is cosmetic and untrusted.
/// </summary>
/// <param name="MatchType">Package, folder or file.</param>
/// <param name="Pattern">The pattern in its stored form (<see cref="AppRule.NormalizePattern"/>).</param>
public sealed record AppRuleTarget(RuleMatchType MatchType, string Pattern)
{
    /// <summary>
    /// The rule target of a row. <see cref="CategoryResolver"/> applies a file-name rule before a Package Rule and before
    /// a folder rule, so an existing file-name rule for the exe name decides the category: the target is that rule (its
    /// pattern in the stored form; of two rules with the same pattern, the lowest id, as in the resolver). Without such a
    /// rule, the target is a Package Rule for the Package Family Name if <paramref name="exePath"/> is below the
    /// WindowsApps folder, a folder rule for the game folder (with a trailing "\") if it is below a game library folder,
    /// else a file rule for the exe name (with ".exe" added if it has none). A null or relative path gives the file rule.
    /// </summary>
    /// <param name="rules">The App Rules of the PC. Required, so that a caller cannot skip the deciding file rule.</param>
    public static AppRuleTarget For(string processName, string? exePath, AppFolders folders, IEnumerable<AppRule> rules)
    {
        ArgumentNullException.ThrowIfNull(folders);
        ArgumentNullException.ThrowIfNull(rules);
        var fileName = FileName(processName, exePath);
        if (FileRuleFor(fileName, rules) is { } decidingPattern)
            return new AppRuleTarget(RuleMatchType.File, decidingPattern);
        if (StorePackage.TryGetFamilyName(exePath, folders.WindowsAppsFolder, out var family))
            return new AppRuleTarget(RuleMatchType.Package, family);
        if (GameLibrary.TryGetGameFolder(exePath, folders, out var gameFolder, out _)
            && AppRule.NormalizePattern(RuleMatchType.Folder, gameFolder) is { } folder)
            return new AppRuleTarget(RuleMatchType.Folder, folder);
        return new AppRuleTarget(RuleMatchType.File, fileName);
    }

    /// <summary>The name of the match type in the JSON of the admin API: "package", "folder" or "file".</summary>
    public string MatchTypeName => MatchType switch
    {
        RuleMatchType.Package => "package",
        RuleMatchType.Folder => "folder",
        _ => "file",
    };

    /// <summary>
    /// The existing rule with exactly this match type and pattern (patterns compared in their stored form, ignoring
    /// case; of two such rules, the lowest id), or null. Its category is the category that the App Usage row shows.
    /// </summary>
    public AppRule? FindRule(IEnumerable<AppRule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        return rules.OrderBy(r => r.Id).FirstOrDefault(r => r.MatchType == MatchType
            && string.Equals(AppRule.NormalizePattern(r.MatchType, r.Pattern) ?? r.Pattern, Pattern, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The stored pattern of the file-name rule that <see cref="CategoryResolver"/> applies to the exe name, or null.</summary>
    private static string? FileRuleFor(string fileName, IEnumerable<AppRule> rules)
    {
        if (fileName.Length == 0)
            return null;
        return rules.Where(r => r.MatchType == RuleMatchType.File)
            .OrderBy(r => r.Id)
            .Select(r => AppRule.NormalizePattern(RuleMatchType.File, r.Pattern))
            .FirstOrDefault(p => p is not null && string.Equals(p, fileName, StringComparison.OrdinalIgnoreCase));
    }

    private static string FileName(string processName, string? exePath)
    {
        var name = WindowsPath.GetFileName(string.IsNullOrWhiteSpace(processName) ? exePath ?? "" : processName);
        return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || name.Length == 0 ? name : name + ".exe";
    }
}

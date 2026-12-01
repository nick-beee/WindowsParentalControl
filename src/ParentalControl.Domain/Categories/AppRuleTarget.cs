namespace ParentalControl.Domain.Categories;

/// <summary>
/// The App Rule that the web admin makes when the parent assigns a category to a row of the App Usage table
/// (app-identity, design D6): the rule that matches the app of the row most narrowly. The App Name never takes part,
/// because it is cosmetic and untrusted.
/// </summary>
/// <param name="MatchType">Package, folder or file.</param>
/// <param name="Pattern">The pattern in its stored form (<see cref="AppRule.NormalizePattern"/>).</param>
public sealed record AppRuleTarget(RuleMatchType MatchType, string Pattern)
{
    /// <summary>
    /// The rule target of a row: a Package Rule for the Package Family Name if <paramref name="exePath"/> is below the
    /// WindowsApps folder, a folder rule for the game folder (with a trailing "\") if it is below a game library
    /// folder, else a file rule for the exe name (with ".exe" added if it has none). A null or relative path gives the
    /// file rule.
    /// </summary>
    public static AppRuleTarget For(string processName, string? exePath, AppFolders folders)
    {
        ArgumentNullException.ThrowIfNull(folders);
        if (StorePackage.TryGetFamilyName(exePath, folders.WindowsAppsFolder, out var family))
            return new AppRuleTarget(RuleMatchType.Package, family);
        if (GameLibrary.TryGetGameFolder(exePath, folders, out var gameFolder, out _)
            && AppRule.NormalizePattern(RuleMatchType.Folder, gameFolder) is { } folder)
            return new AppRuleTarget(RuleMatchType.Folder, folder);
        return new AppRuleTarget(RuleMatchType.File, FileName(processName, exePath));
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
    /// case), or null. Its category is the category that the App Usage row shows.
    /// </summary>
    public AppRule? FindRule(IEnumerable<AppRule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        return rules.FirstOrDefault(r => r.MatchType == MatchType
            && string.Equals(AppRule.NormalizePattern(r.MatchType, r.Pattern) ?? r.Pattern, Pattern, StringComparison.OrdinalIgnoreCase));
    }

    private static string FileName(string processName, string? exePath)
    {
        var name = WindowsPath.GetFileName(string.IsNullOrWhiteSpace(processName) ? exePath ?? "" : processName);
        return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || name.Length == 0 ? name : name + ".exe";
    }
}

namespace ParentalControl.Domain.Categories;

/// <summary>The category of an exe and the App Rule that gave it (null for Unknown without a rule).</summary>
/// <param name="IsBlocked">The Effective Block of <paramref name="Rule"/> (<see cref="EffectiveBlock"/>). False without a
/// rule: Unknown is never Blocked. <see cref="BlockedStartDecider.IsBlockedProgram"/> adds the protected programs.</param>
public sealed record CategoryResolution(AppCategory Category, AppRule? Rule, string? CanonicalPath, string FileName, bool IsBlocked = false);

/// <summary>
/// Finds the App Category of an exe. A file-name rule wins over a Package Rule, and a Package Rule wins over each
/// folder rule (store-package-rules, design D4: a System Package Rule must never lift a blocked file rule). Of the folder rules, the longest matching folder wins. An exe without a
/// matching rule is in Unknown.
/// </summary>
public sealed class CategoryResolver
{
    private readonly Dictionary<string, AppRule> _fileRules = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, AppRule> _packageRules = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(string Folder, AppRule Rule)> _folderRules = [];
    private readonly string? _windowsAppsFolder;
    private readonly IReadOnlyDictionary<AppCategory, CategoryMode> _modes;

    /// <param name="rules">The App Rules.</param>
    /// <param name="windowsAppsFolder">The real WindowsApps folder (<c>%ProgramFiles%\WindowsApps</c>). A Package Rule
    /// matches only an exe below it. Without a valid folder, no Package Rule matches (fail closed). It is required, so
    /// that a caller cannot turn off the Package Rules without a sign.</param>
    /// <param name="modes">The Category Modes for the Effective Block; null gives the defaults (Browser is Blocked).</param>
    public CategoryResolver(IEnumerable<AppRule> rules, string? windowsAppsFolder, IReadOnlyDictionary<AppCategory, CategoryMode>? modes = null)
    {
        _modes = modes ?? CategoryModes.Defaults;
        _windowsAppsFolder = WindowsPath.CanonicalizeFolder(windowsAppsFolder);

        // Lowest id first, so that a duplicate pattern gives the same result each time.
        foreach (var rule in rules.OrderBy(r => r.Id))
        {
            var pattern = AppRule.NormalizePattern(rule.MatchType, rule.Pattern);
            if (pattern is null)
                continue;

            switch (rule.MatchType)
            {
                case RuleMatchType.File:
                    _fileRules.TryAdd(pattern, rule);
                    break;
                case RuleMatchType.Package:
                    _packageRules.TryAdd(pattern, rule);
                    break;
                case RuleMatchType.Folder:
                    if (!_folderRules.Any(f => string.Equals(f.Folder, pattern, StringComparison.OrdinalIgnoreCase)))
                        _folderRules.Add((pattern, rule));
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(rules), rule.MatchType, null);
            }
        }

        _folderRules.Sort((a, b) => b.Folder.Length.CompareTo(a.Folder.Length));
    }

    /// <summary>
    /// Resolves a full exe path. If the path is not absolute, only the file-name rules apply.
    /// </summary>
    public CategoryResolution Resolve(string? exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath))
            return new CategoryResolution(AppCategory.Unknown, null, null, "");

        var canonical = WindowsPath.Canonicalize(exePath);
        var fileName = WindowsPath.GetFileName(canonical ?? exePath);

        if (_fileRules.TryGetValue(fileName, out var fileRule))
            return ByRule(fileRule, canonical, fileName);

        if (canonical is not null)
        {
            if (_packageRules.Count > 0
                && StorePackage.TryGetFamilyName(canonical, _windowsAppsFolder, out var family)
                && _packageRules.TryGetValue(family, out var packageRule))
                return ByRule(packageRule, canonical, fileName);

            foreach (var (folder, rule) in _folderRules)
            {
                if (WindowsPath.IsBelow(canonical, folder))
                    return ByRule(rule, canonical, fileName);
            }
        }

        return new CategoryResolution(AppCategory.Unknown, null, canonical, fileName);
    }

    private CategoryResolution ByRule(AppRule rule, string? canonicalPath, string fileName) =>
        new(rule.Category, rule, canonicalPath, fileName, EffectiveBlock.Of(rule, _modes));

    /// <summary>
    /// Resolves a process name of an old Session Agent that sends no path. Only the file-name rules apply.
    /// The old agent sends the name without ".exe"; this method adds it.
    /// </summary>
    public CategoryResolution ResolveFileName(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName))
            return new CategoryResolution(AppCategory.Unknown, null, null, "");

        var name = WindowsPath.GetFileName(processName);
        if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            name += ".exe";

        return _fileRules.TryGetValue(name, out var rule)
            ? ByRule(rule, null, name)
            : new CategoryResolution(AppCategory.Unknown, null, null, name);
    }
}

namespace ParentalControl.Domain.Categories;

/// <summary>The two texts of the version information of an exe that can give an App Name.</summary>
public sealed record ExeVersionNames(string? ProductName, string? FileDescription);

/// <summary>
/// Finds the App Name of a counted exe from its path (app-identity, design D2). The App Name is cosmetic: no rule,
/// limit, break or block reads it. It is untrusted text. The I/O comes in as two callbacks, so this class has no
/// WinAPI call. The sources, in this order:
/// <list type="number">
/// <item>The display name of the Store package, for an exe below the WindowsApps folder.</item>
/// <item>The game folder, for an exe below a game library folder (<see cref="GameLibrary"/>).</item>
/// <item>The ProductName, then the FileDescription of the version information of the exe.</item>
/// <item>Else <c>""</c> (no App Name).</item>
/// </list>
/// </summary>
public static class AppNameResolver
{
    /// <summary>The longest App Name, in UTF-16 code units.</summary>
    public const int MaxLength = 128;

    /// <summary>
    /// The App Name of <paramref name="exePath"/>, or <c>""</c>. A callback that throws or gives no usable value only
    /// skips its source.
    /// </summary>
    /// <param name="packageDisplayName">
    /// Reads the display name of the package in the given package folder (canonical, with a trailing "\"). The second
    /// argument is the Package Family Name. Null if there is none.
    /// </param>
    /// <param name="versionNames">Reads the version information of the exe at the given canonical path. Null if there is none.</param>
    public static string Resolve(string? exePath, AppFolders folders,
        Func<string, string, string?> packageDisplayName, Func<string, ExeVersionNames?> versionNames)
    {
        ArgumentNullException.ThrowIfNull(folders);
        ArgumentNullException.ThrowIfNull(packageDisplayName);
        ArgumentNullException.ThrowIfNull(versionNames);

        var path = WindowsPath.Canonicalize(exePath);
        if (path is null)
            return "";
        var fileStem = FileStem(path);

        if (StorePackage.TryGetPackageFolder(path, folders.WindowsAppsFolder, out var packageFolder, out var family)
            && Usable(Try(() => packageDisplayName(packageFolder, family)), fileStem) is { } packageName)
            return packageName;

        if (GameLibrary.TryGetGameFolder(path, folders, out _, out var gameName) && Usable(gameName, fileStem) is { } folderName)
            return folderName;

        var names = Try(() => versionNames(path));
        if (names is not null)
        {
            if (Usable(names.ProductName, fileStem) is { } product)
                return product;
            if (Usable(names.FileDescription, fileStem) is { } description)
                return description;
        }
        return "";
    }

    /// <summary>
    /// The cleaned form of a candidate: without control characters and bidi controls, trimmed, and cut to
    /// <see cref="MaxLength"/>. Null if the result is empty or equal (ignoring case) to <paramref name="fileStem"/>.
    /// </summary>
    public static string? Usable(string? candidate, string fileStem)
    {
        var clean = Clean(candidate);
        if (clean.Length == 0 || string.Equals(clean, fileStem, StringComparison.OrdinalIgnoreCase))
            return null;
        return clean;
    }

    /// <summary>Removes control characters and bidi controls, trims, and cuts to <see cref="MaxLength"/>.</summary>
    public static string Clean(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return "";
        var kept = new System.Text.StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (char.IsControl(c) || IsBidiControl(c))
                continue;
            kept.Append(c);
        }
        var result = kept.ToString().Trim();
        if (result.Length > MaxLength)
        {
            // Do not cut a surrogate pair in two.
            var cut = char.IsHighSurrogate(result[MaxLength - 1]) ? MaxLength - 1 : MaxLength;
            result = result[..cut].TrimEnd();
        }
        return result;
    }

    /// <summary>The file name of a path without ".exe".</summary>
    private static string FileStem(string path)
    {
        var name = WindowsPath.GetFileName(path);
        return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }

    // U+202A to U+202E (embeddings and overrides) and U+2066 to U+2069 (isolates).
    private static bool IsBidiControl(char c) => c is >= '‪' and <= '‮' or >= '⁦' and <= '⁩';

    private static T? Try<T>(Func<T?> read) where T : class
    {
        try { return read(); }
        catch (Exception) { return null; }
    }
}

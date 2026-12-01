namespace ParentalControl.Domain.Categories;

/// <summary>
/// The Package Family Name of a Store package (<c>&lt;Name&gt;_&lt;PublisherId&gt;</c>), as pure string logic
/// (store-package-rules, design D1). A Package Rule matches it. The name comes only from the name of a package folder
/// directly below the real WindowsApps folder: <c>&lt;Name&gt;_&lt;Version&gt;_&lt;Arch&gt;_&lt;ResourceId&gt;_&lt;PublisherId&gt;</c>,
/// where ResourceId can be empty (<c>_x64__8wekyb3d8bbwe</c>). Only the AppX deployment service makes such a folder,
/// and the PublisherId comes from the signing certificate of the package (design D3).
/// </summary>
public static class StorePackage
{
    private const int MinNameLength = 3;
    private const int MaxNameLength = 50;
    private const int PublisherIdLength = 13;
    private const int MaxResourceIdLength = 30;

    private static readonly string[] Architectures = ["x86", "x64", "arm", "arm64", "neutral"];

    /// <summary>
    /// Gets the Package Family Name of an exe. True only if <paramref name="exePath"/> is at least one segment
    /// below a valid package folder that is directly below <paramref name="windowsAppsFolder"/>. The family name has
    /// the PublisherId in lower case. Both inputs are compared after <see cref="WindowsPath.Canonicalize"/>; a null
    /// or relative folder gives false (fail closed).
    /// </summary>
    public static bool TryGetFamilyName(string? exePath, string? windowsAppsFolder, out string familyName) =>
        TryGetPackageFolder(exePath, windowsAppsFolder, out _, out familyName);

    /// <summary>
    /// As <see cref="TryGetFamilyName"/>, and also gives the canonical package folder (with a trailing ""). The name of
    /// that folder is the package full name. The App Name lookup reads the package manifest in it (app-identity, design D2).
    /// </summary>
    public static bool TryGetPackageFolder(string? exePath, string? windowsAppsFolder, out string packageFolder, out string familyName)
    {
        familyName = "";
        packageFolder = "";
        var path = WindowsPath.Canonicalize(exePath);
        var folder = WindowsPath.CanonicalizeFolder(windowsAppsFolder);
        if (path is null || folder is null || !WindowsPath.IsBelow(path, folder))
            return false;

        var rest = path[folder.Length..];
        var separator = rest.IndexOf('\\');
        if (separator <= 0 || separator == rest.Length - 1)
            return false; // an exe directly in WindowsApps, or no segment below the package folder

        var parts = rest[..separator].Split('_');
        if (parts.Length != 5)
            return false;

        var (name, version, arch, resourceId, publisherId) = (parts[0], parts[1], parts[2], parts[3], parts[4]);
        if (!IsName(name) || !IsVersion(version) || !Architectures.Contains(arch, StringComparer.OrdinalIgnoreCase)
            || !IsResourceId(resourceId) || !IsPublisherId(publisherId))
            return false;

        familyName = name + "_" + publisherId.ToLowerInvariant();
        packageFolder = folder + rest[..separator] + @"\";
        return true;
    }

    /// <summary>
    /// The stored form of a Package Family Name: trimmed, with the PublisherId in lower case. Null if the value is not
    /// <c>&lt;Name&gt;_&lt;PublisherId&gt;</c> (Name: 3 to 50 of <c>A-Z a-z 0-9 . -</c>; PublisherId: 13 of <c>a-z 0-9</c>).
    /// </summary>
    public static string? NormalizeFamilyName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        var parts = value.Trim().Split('_');
        if (parts.Length != 2 || !IsName(parts[0]) || !IsPublisherId(parts[1]))
            return null;
        return parts[0] + "_" + parts[1].ToLowerInvariant();
    }

    /// <summary>The Name part of a Package Family Name (the text before the last "_"), for a child message.</summary>
    public static string NameOf(string familyName)
    {
        var i = familyName.LastIndexOf('_');
        return i <= 0 ? familyName : familyName[..i];
    }

    private static bool IsName(string s) =>
        s.Length is >= MinNameLength and <= MaxNameLength && s.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-');

    private static bool IsPublisherId(string s) =>
        s.Length == PublisherIdLength && s.All(char.IsAsciiLetterOrDigit);

    private static bool IsResourceId(string s) =>
        s.Length <= MaxResourceIdLength && s.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '~');

    private static bool IsVersion(string s)
    {
        var numbers = s.Split('.');
        return numbers.Length == 4 && numbers.All(n =>
            n.Length is >= 1 and <= 5 && n.All(char.IsAsciiDigit) && int.Parse(n) <= ushort.MaxValue);
    }
}

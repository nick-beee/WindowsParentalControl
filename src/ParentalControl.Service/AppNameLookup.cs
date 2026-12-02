using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using ParentalControl.Core.Data;
using ParentalControl.Domain.Categories;

namespace ParentalControl.Service;

/// <summary>
/// The App Name of a counted exe (app-identity, design D2 and D4): the I/O of <see cref="AppNameResolver"/> and the
/// cache <see cref="AppNameCache"/>. It reads the display name of a Store package from its <c>AppxManifest.xml</c> and
/// the version information of an exe (<see cref="FileVersionInfo"/>). The App Name is cosmetic: a failed read only
/// loses it, writes one warning for the path, and never calls <see cref="StorageHealth"/>. <see cref="Get"/> never throws.
/// </summary>
public static class AppNameLookup
{
    private const string ManifestFileName = "AppxManifest.xml";
    private const string ResourcePrefix = "ms-resource:";

    // SHLoadIndirectString writes at most this many characters; an App Name has at most 128.
    private const int MaxIndirectLength = 1024;

    private static readonly Lazy<AppFolders> Folders = new(CategoryRepository.LocalAppFolders);

    private static Serilog.ILogger _logger = Serilog.Log.Logger;

    private static readonly AppNameCache Cache = new(Stat, Lookup, (path, error) =>
        _logger.Warning("The App Name of {ExePath} could not be read ({Error}); the row has no App Name for 10 minutes", path, error.Message));

    /// <summary>Sets the logger of the service (the default is the static Serilog logger).</summary>
    public static void UseLogger(Serilog.ILogger logger) => _logger = logger ?? Serilog.Log.Logger;

    /// <summary>The App Name of the exe at <paramref name="exePath"/>, or <c>""</c>. Never throws.</summary>
    public static string Get(string? exePath)
    {
        try { return Cache.Get(exePath); }
        catch (Exception) { return ""; }
    }

    /// <summary>The lookup without the cache, for the tests: the App Name and the first read error.</summary>
    internal static AppNameLookupResult Lookup(string canonicalPath)
    {
        Exception? error = null;
        var watch = Stopwatch.StartNew();
        var name = AppNameResolver.Resolve(canonicalPath, Folders.Value,
            (folder, family) => Remember(() => PackageDisplayName(folder, family), ref error),
            path => Remember(() => VersionNames(path), ref error));
        watch.Stop();
        // design D4: the first lookup of a path runs on the sample thread; a measurement on the VM checks the 50 ms limit.
        // The service logs at Information and up, and a lookup runs only for a new or changed exe, so the line is rare.
        _logger.Information("App Name lookup of {ExePath}: {AppName} in {Milliseconds:F1} ms", canonicalPath, name, watch.Elapsed.TotalMilliseconds);
        return new AppNameLookupResult(name, error);
    }

    // The resolver skips a source that throws; this keeps the first error for the log.
    private static T? Remember<T>(Func<T?> read, ref Exception? error) where T : class
    {
        try { return read(); }
        catch (Exception ex)
        {
            error ??= ex;
            throw;
        }
    }

    private static FileStamp? Stat(string path)
    {
        var info = new FileInfo(path);
        return info.Exists ? new FileStamp(info.LastWriteTimeUtc, info.Length) : null;
    }

    private static ExeVersionNames VersionNames(string path)
    {
        var info = FileVersionInfo.GetVersionInfo(path);
        return new ExeVersionNames(info.ProductName, info.FileDescription);
    }

    /// <summary>
    /// The display name of a Store package: <c>Package/Properties/DisplayName</c> of its manifest. A value
    /// <c>ms-resource:…</c> goes through <c>SHLoadIndirectString</c>; if that fails, the Name part of the family name.
    /// </summary>
    private static string? PackageDisplayName(string packageFolder, string familyName)
    {
        var (displayName, identityName) = ReadManifest(Path.Combine(packageFolder, ManifestFileName));
        if (string.IsNullOrWhiteSpace(displayName))
            return null;
        if (!displayName.StartsWith(ResourcePrefix, StringComparison.OrdinalIgnoreCase))
            return displayName;

        foreach (var source in IndirectSources(packageFolder, displayName, identityName, File.Exists))
        {
            if (LoadIndirectString(source) is { } resolved && !resolved.StartsWith(ResourcePrefix, StringComparison.OrdinalIgnoreCase))
                return resolved;
        }
        return StorePackage.NameOf(familyName);
    }

    /// <summary>
    /// The sources for <c>SHLoadIndirectString</c>, in order: the full package name with each resource URI (the
    /// language of the user, but it fails as SYSTEM with 0x80073B37), then the <c>resources.pri</c> file of the
    /// package folder with each resource URI (it works as SYSTEM and gives the default language of the package).
    /// </summary>
    internal static IEnumerable<string> IndirectSources(string packageFolder, string displayName, string? identityName, Func<string, bool> fileExists)
    {
        var folder = packageFolder.TrimEnd('\\');
        var fullName = Path.GetFileName(folder);
        var uris = ResourceUris(displayName, identityName).ToList();
        foreach (var uri in uris)
            yield return $"@{{{fullName}?{uri}}}";
        var pri = folder + "\\resources.pri";
        if (!fileExists(pri))
            yield break;
        foreach (var uri in uris)
            yield return $"@{{{pri}?{uri}}}";
    }

    /// <summary>
    /// The resource URIs to try: the value as it is, then the full form <c>ms-resource://&lt;Name&gt;/Resources/&lt;key&gt;</c>.
    /// A bare key (for example <c>ms-resource:AppStoreName</c>) often resolves only in the full form.
    /// </summary>
    internal static IEnumerable<string> ResourceUris(string value, string? identityName)
    {
        yield return value;
        var rest = value[ResourcePrefix.Length..];
        if (string.IsNullOrWhiteSpace(identityName) || rest.StartsWith("//", StringComparison.Ordinal))
            yield break;
        if (rest.StartsWith('/'))
            yield return $"{ResourcePrefix}//{identityName}{rest}";
        else if (rest.Contains('/'))
            yield return $"{ResourcePrefix}//{identityName}/{rest}";
        else
            yield return $"{ResourcePrefix}//{identityName}/Resources/{rest}";
    }

    /// <summary>Reads the manifest with DTD processing off and no resolver: the display name and the identity name.</summary>
    private static (string? DisplayName, string? IdentityName) ReadManifest(string manifestPath)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreComments = true,
            MaxCharactersInDocument = 4 * 1024 * 1024,
        };
        using var reader = XmlReader.Create(manifestPath, settings);
        var root = XDocument.Load(reader).Root;
        if (root is null || root.Name.LocalName != "Package")
            return (null, null);
        var displayName = root.Elements().FirstOrDefault(e => e.Name.LocalName == "Properties")?
            .Elements().FirstOrDefault(e => e.Name.LocalName == "DisplayName")?.Value;
        var identityName = root.Elements().FirstOrDefault(e => e.Name.LocalName == "Identity")?.Attribute("Name")?.Value;
        return (displayName?.Trim(), identityName?.Trim());
    }

    internal static string? LoadIndirectString(string source)
    {
        var buffer = new StringBuilder(MaxIndirectLength);
        var hr = SHLoadIndirectString(source, buffer, buffer.Capacity, IntPtr.Zero);
        return hr == 0 && buffer.Length > 0 ? buffer.ToString() : null;
    }

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHLoadIndirectString(string pszSource, StringBuilder pszOutBuf, int cchOutBuf, IntPtr ppvReserved);
}

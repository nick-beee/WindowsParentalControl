namespace ParentalControl.Domain.Categories;

/// <summary>
/// The known folders of a computer that the App Name and the rule target of an App Usage row use (app-identity,
/// design D2 and D6). The service reads them from the computer. The Policy Server does not know the folders of a PC,
/// so it uses <see cref="Defaults"/>.
/// </summary>
/// <param name="WindowsAppsFolder">The real WindowsApps folder (<c>%ProgramFiles%\WindowsApps</c>).</param>
/// <param name="ProgramFiles">The 64-bit Program Files folder.</param>
/// <param name="ProgramFilesX86">The 32-bit Program Files folder.</param>
/// <param name="SystemDrive">The drive of Windows, for example <c>C:</c>.</param>
public sealed record AppFolders(string? WindowsAppsFolder, string? ProgramFiles, string? ProgramFilesX86, string? SystemDrive)
{
    /// <summary>The folders of a 64-bit Windows on drive C:, as the Policy Server uses them.</summary>
    public static AppFolders Defaults { get; } =
        new(@"C:\Program Files\WindowsApps", @"C:\Program Files", @"C:\Program Files (x86)", "C:");
}

/// <summary>
/// The game library folders of the store clients (app-identity, design D2 source 2): any <c>\steamapps\common\</c>
/// folder (a Steam library on any drive), <c>Epic Games</c> in both Program Files folders, <c>Riot Games</c> at the root
/// of the system drive, and <c>XboxGames</c> at the root of any drive. The game folder is the first folder below the
/// library folder. An exe directly in the library folder has no game folder.
/// </summary>
public static class GameLibrary
{
    private const string SteamCommon = @"\steamapps\common\";

    /// <summary>
    /// Gets the game folder of an exe: the canonical folder with a trailing "\" and its name. False if the path is not
    /// absolute or is not at least one segment below a game folder.
    /// </summary>
    public static bool TryGetGameFolder(string? exePath, AppFolders folders, out string gameFolder, out string gameName)
    {
        gameFolder = "";
        gameName = "";
        var path = WindowsPath.Canonicalize(exePath);
        if (path is null)
            return false;

        foreach (var library in Libraries(path, folders))
        {
            if (!WindowsPath.IsBelow(path, library))
                continue;
            var rest = path[library.Length..];
            var separator = rest.IndexOf('\\');
            if (separator <= 0 || separator == rest.Length - 1)
                continue; // an exe directly in the library folder
            gameName = rest[..separator];
            gameFolder = library + gameName + @"\";
            return true;
        }
        return false;
    }

    /// <summary>The library folders that can hold <paramref name="path"/>, each canonical with a trailing "\".</summary>
    private static IEnumerable<string> Libraries(string path, AppFolders folders)
    {
        // Steam: the first "\steamapps\common\" segment, on any drive and below any folder.
        var steam = path.IndexOf(SteamCommon, StringComparison.OrdinalIgnoreCase);
        if (steam > 0)
            yield return path[..(steam + SteamCommon.Length)];

        foreach (var library in new[]
                 {
                     Join(folders.ProgramFiles, "Epic Games"),
                     Join(folders.ProgramFilesX86, "Epic Games"),
                     Join(folders.SystemDrive, "Riot Games"),
                 })
        {
            if (library is not null)
                yield return library;
        }

        // Xbox: "<drive>:\XboxGames\" at the root of the drive of the exe.
        if (path.Length >= 2 && path[1] == ':')
            yield return path[..2] + @"\XboxGames\";
    }

    private static string? Join(string? folder, string name)
    {
        if (string.IsNullOrWhiteSpace(folder))
            return null;
        var trimmed = folder.Trim().TrimEnd('\\', '/');
        // "C:" alone is a drive: add the root separator.
        return WindowsPath.CanonicalizeFolder(trimmed + @"\" + name);
    }
}

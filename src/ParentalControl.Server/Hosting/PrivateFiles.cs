using System.Text;

namespace ParentalControl.Server;

/// <summary>
/// Files and folders that only the user of the server can read: the database, the keys and the certificate.
/// On Linux and macOS a new folder gets mode 0700 and a new file gets mode 0600 when it is made, never after a write.
/// On Windows (only the CI build and a local test) the modes do not apply.
/// </summary>
public static class PrivateFiles
{
    public const UnixFileMode PrivateFolderMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    public const UnixFileMode PrivateFileMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    public static void EnsureDirectory(string path)
    {
        if (Directory.Exists(path))
            return;
        if (OperatingSystem.IsWindows())
            Directory.CreateDirectory(path);
        else
            Directory.CreateDirectory(path, PrivateFolderMode);
    }

    /// <summary>Makes an empty file with mode 0600 if the file does not exist. SQLite accepts an empty file as a new database.</summary>
    public static void EnsureEmptyFile(string path)
    {
        if (File.Exists(path))
            return;
        try
        {
            using var _ = new FileStream(path, CreateOptions(FileMode.CreateNew));
        }
        catch (IOException) when (File.Exists(path))
        {
            // Another process made it at the same time.
        }
    }

    /// <summary>
    /// Writes a new file with mode 0600 through a temporary file and a rename, so a reader never sees half a file.
    /// </summary>
    public static void WriteAllText(string path, string text)
    {
        var temp = path + ".tmp";
        File.Delete(temp);
        using (var stream = new FileStream(temp, CreateOptions(FileMode.CreateNew)))
        using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
            writer.Write(text);
        File.Move(temp, path, overwrite: true);
    }

    private static FileStreamOptions CreateOptions(FileMode mode)
    {
        var options = new FileStreamOptions { Mode = mode, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows())
            options.UnixCreateMode = PrivateFileMode;
        return options;
    }
}

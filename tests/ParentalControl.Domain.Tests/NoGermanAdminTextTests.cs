using System.Text.RegularExpressions;

namespace ParentalControl.Domain.Tests;

/// <summary>
/// The Admin app is English; the texts for the child, the local web admin and Telegram are German. This static scan
/// fails if a string literal of the Admin app looks German: it has an umlaut or ß, or a typical German word. It reads
/// each .cs and .xaml file below src/ParentalControl.Admin and the Core files whose texts only the Admin app shows.
/// It skips comment lines. A file that holds texts for both languages (for example UpdateService) is not scanned.
/// </summary>
public class NoGermanAdminTextTests
{
    private static readonly string[] Roots = { "src/ParentalControl.Admin" };

    /// <summary>Core files whose texts only the Admin app shows.</summary>
    private static readonly string[] AdminOnlyFiles =
    {
        "src/ParentalControl.Core/ServerSync/ServerLinkStatus.cs",
        "src/ParentalControl.Core/ServerSync/ServerPairing.cs",
    };

    private static readonly string[] Extensions = { ".cs", ".xaml" };
    private static readonly string[] SkippedFolders = { "bin", "obj" };

    /// <summary>Typical German words. The match ignores letter case and finds whole words only.</summary>
    private static readonly string[] Words =
    {
        "der", "die", "das", "und", "oder", "nicht", "sie", "ist", "wird", "wurde", "dieser", "dieses", "keine", "bitte",
        "vom", "zum", "noch", "jetzt", "neu", "gespeichert", "speichern", "abbrechen", "fehler", "verbinden", "verbunden",
        "trennen", "getrennt", "einstellungen", "benutzer", "modus",
    };

    /// <summary>
    /// Permitted German text: a path relative to the repository root and a part of the string literal. Each entry needs
    /// a reason in a comment.
    /// </summary>
    private static readonly (string File, string Fragment)[] Allowed =
    {
        // The test message goes to the parent in Telegram, and Telegram texts are German.
        ("src/ParentalControl.Admin/ViewModels/SettingsViewModel.cs", "Testnachricht"),
        // An example of the placeholder syntax of the child messages, which are German.
        ("src/ParentalControl.Admin/Views/SettingsView.xaml", "{minutes|Minute|Minuten}"),
        // The German label of the button in the web admin of the Policy Server, which the parent must find there.
        ("src/ParentalControl.Admin/Views/ServerConnectWindow.xaml", "PC hinzufügen"),
        // The German label of the button that confirms a bot offer in the web admin of the server (server-telegram, D11).
        ("src/ParentalControl.Core/ServerSync/ServerLinkStatus.cs", "Übernehmen"),
    };

    private static readonly Regex Literal = new(@"""(?:[^""\\\r\n]|\\.)*""", RegexOptions.CultureInvariant);

    private static readonly Regex German = new(
        @"[äöüÄÖÜß]|(?<![\p{L}\p{Nd}_])(" + string.Join("|", Words.OrderByDescending(w => w.Length)) + @")(?![\p{L}\p{Nd}_])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    [Fact]
    public void AdminAppTextsAreNotGerman()
    {
        var findings = new List<string>();
        foreach (var (file, lineNo, line) in SourceLines())
        {
            foreach (Match literal in Literal.Matches(line))
            {
                if (!LooksGerman(literal.Value) || Allowed.Any(a => a.File == file && literal.Value.Contains(a.Fragment, StringComparison.Ordinal)))
                    continue;
                findings.Add($"{file}:{lineNo}: {literal.Value}");
            }
        }
        Assert.True(findings.Count == 0, "German text in the Admin app (it is English):" + Environment.NewLine + string.Join(Environment.NewLine, findings));
    }

    [Fact]
    public void TheScanFindsTheSources()
    {
        var files = SourceLines().Select(l => l.File).Distinct().ToList();
        Assert.True(files.Count >= 20, $"The scan found only {files.Count} files.");
        Assert.Contains("src/ParentalControl.Admin/ViewModels/SettingsViewModel.cs", files);
        Assert.Contains("src/ParentalControl.Admin/Views/ServerConnectWindow.xaml", files);
        Assert.Contains("src/ParentalControl.Core/ServerSync/ServerLinkStatus.cs", files);
        Assert.Contains("src/ParentalControl.Core/ServerSync/ServerPairing.cs", files);
    }

    [Theory]
    [InlineData("MessageBox.Show(\"Der Server antwortet nicht.\");")]
    [InlineData("<Button Content=\"Schließen\" />")]
    [InlineData("<Button Content=\"Vom Server trennen\" />")]
    [InlineData("status = \"Gespeichert\";")]
    [InlineData("text = $\"Modus: lokal ({url})\";")]
    public void TheScanFindsPlantedGerman(string line) =>
        Assert.Contains(Literal.Matches(line), m => LooksGerman(m.Value));

    [Theory]
    [InlineData("MessageBox.Show(\"The server does not answer.\");")]
    [InlineData("<Button Content=\"Disconnect from server\" />")]
    [InlineData("text = $\"Mode: Local Mode ({url})\";")]
    [InlineData("var dieser = 1; // Der Kommentar zählt nicht")]
    public void TheScanIgnoresEnglishTextAndCode(string line) =>
        Assert.DoesNotContain(Literal.Matches(line), m => LooksGerman(m.Value));

    private static bool LooksGerman(string literal) => German.IsMatch(literal);

    private static IEnumerable<(string File, int LineNo, string Line)> SourceLines()
    {
        var root = RepoRoot();
        var files = new List<string>();
        foreach (var top in Roots)
        {
            var dir = Path.Combine(root, top);
            files.AddRange(Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories)
                .Where(p => Extensions.Contains(Path.GetExtension(p), StringComparer.OrdinalIgnoreCase))
                .Where(p => !Path.GetRelativePath(dir, p).Split('/', '\\').Any(part => SkippedFolders.Contains(part, StringComparer.OrdinalIgnoreCase))));
        }
        files.AddRange(AdminOnlyFiles.Select(f => Path.Combine(root, f)));

        foreach (var path in files.OrderBy(p => p, StringComparer.Ordinal))
        {
            var relative = Path.GetRelativePath(root, path).Replace('\\', '/');
            var lines = File.ReadAllLines(path);
            for (var i = 0; i < lines.Length; i++)
            {
                var trimmed = lines[i].TrimStart();
                if (trimmed.StartsWith("//", StringComparison.Ordinal) || trimmed.StartsWith("<!--", StringComparison.Ordinal))
                    continue;
                yield return (relative, i + 1, lines[i]);
            }
        }
    }

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ParentalControl.slnx")) && Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException($"Cannot find the repository root above {AppContext.BaseDirectory}.");
    }
}

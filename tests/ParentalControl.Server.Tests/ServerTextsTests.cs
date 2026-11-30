using System.Reflection;
using ParentalControl.Server.Admin;
using ParentalControl.Server.Web;

namespace ParentalControl.Server.Tests;

/// <summary>The texts of the server for the parent: the Setup Token block and the German words of the Pairing.</summary>
public class ServerTextsTests
{
    [Theory]
    [InlineData(8443)]
    [InlineData(9443)]
    public void The_Setup_Token_block_names_the_HTTPS_port_and_the_proxy_address(int httpsPort)
    {
        var token = SetupToken.Generate();
        var text = ConsoleSetupTokenSink.Text(token, new DateTimeOffset(2026, 12, 1, 11, 34, 0, TimeSpan.Zero), httpsPort);

        Assert.Contains(SetupToken.Display(token), text);
        Assert.Contains($"https://<server>:{httpsPort}/admin", text);
        Assert.Contains("https://<proxy address>/admin", text);
        Assert.Contains("until 2026-12-01 11:34 UTC", text);
        Assert.Contains("pcserver reset-admin", text);
    }

    /// <summary>
    /// One German word for each thing in all UIs of the Policy Server and of Server Mode: "Pairing-Code" (never
    /// "Kopplungscode"), "Web-Verwaltung" (the name of the web admin in de.ts; never "Web-Admin") and "Parental Control
    /// Admin" (never "Admin-Programm").
    /// </summary>
    [Fact]
    public void The_server_texts_use_the_German_words_of_the_web_admin()
    {
        var texts = typeof(ServerTexts).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => (string)f.GetRawConstantValue()!)
            .ToList();

        Assert.NotEmpty(texts);
        Assert.Contains("Pairing-Code", ServerTexts.PairingCodeRefused);
        Assert.DoesNotContain(texts, t => t.Contains("Kopplungscode", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(texts, t => t.Contains("Web-Admin", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("src/ParentalControl.Admin")]
    [InlineData("src/ParentalControl.Core/ServerSync")]
    [InlineData("src/ParentalControl.Domain/PolicySync")]
    [InlineData("src/ParentalControl.Server")]
    [InlineData("web/admin/src/i18n")]
    public void The_sources_of_the_Server_Mode_texts_use_the_same_German_words(string folder)
    {
        var root = Path.Combine(RepoRoot(), folder);
        var files = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".xaml", StringComparison.Ordinal) || f.EndsWith(".ts", StringComparison.Ordinal))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .ToList();
        Assert.NotEmpty(files);

        foreach (var file in files)
        {
            var source = File.ReadAllText(file);
            Assert.False(source.Contains("Kopplungscode", StringComparison.OrdinalIgnoreCase), $"{file} says \"Kopplungscode\"; use \"Pairing-Code\".");
            Assert.False(source.Contains("Web-Admin", StringComparison.Ordinal), $"{file} says \"Web-Admin\"; use \"Web-Verwaltung\".");
            Assert.False(source.Contains("Admin-Programm", StringComparison.Ordinal), $"{file} says \"Admin-Programm\"; use \"Parental Control Admin\".");
        }
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "ParentalControl.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("The repository root is not found.");
    }
}

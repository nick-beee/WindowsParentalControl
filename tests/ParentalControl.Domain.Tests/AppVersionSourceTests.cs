using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ParentalControl.Domain.DataFolder;

namespace ParentalControl.Domain.Tests;

/// <summary>
/// Issue #83: the file version of each shipped exe must be the app version. The app version is in four places:
/// <c>AppVersion.Current</c> and <c>AppVersion.DisplayName</c> (Core), <c>Version</c> in <c>Directory.Build.props</c>
/// (the assembly and file version of each project), and <c>MyAppVersion</c> in the installer script. They must be equal.
/// </summary>
public class AppVersionSourceTests
{
    [Fact]
    public void All_places_of_the_app_version_are_equal()
    {
        var root = RepoRoot();
        var appVersion = File.ReadAllText(Path.Combine(root, "src", "ParentalControl.Core", "AppVersion.cs"));
        var current = Regex.Match(appVersion, "Current\\s*=\\s*\"(?<v>[^\"]+)\"").Groups["v"].Value;
        var display = Regex.Match(appVersion, "DisplayName\\s*=\\s*\"(?<v>[^\"]+)\"").Groups["v"].Value;
        var iss = File.ReadAllText(Path.Combine(root, "installer", "ParentalControl.iss"));
        var installer = Regex.Match(iss, "#define\\s+MyAppVersion\\s+\"(?<v>[^\"]+)\"").Groups["v"].Value;

        Assert.Matches("^\\d+\\.\\d+\\.\\d+$", current);
        Assert.Equal("v" + current, display);
        Assert.Equal(current, PropsVersion(root));
        Assert.Equal(current, installer);
    }

    [Fact]
    public void The_props_version_applies_to_each_project_except_the_Policy_Server()
    {
        var props = XDocument.Load(Path.Combine(RepoRoot(), "Directory.Build.props"));
        var group = props.Root!.Elements("PropertyGroup").Single(g => g.Element("Version") is not null);
        Assert.Equal("'$(MSBuildProjectName)' != 'ParentalControl.Server'", (string?)group.Attribute("Condition"));
    }

    [Fact]
    public void The_Domain_assembly_has_the_app_version_as_its_file_version()
    {
        // The build reads Directory.Build.props, so a Domain type shows that the version reaches the built assemblies.
        var assembly = typeof(AdminSignInStatus).Assembly;
        var expected = PropsVersion(RepoRoot());
        Assert.Equal(Version.Parse(expected + ".0"), assembly.GetName().Version);
        Assert.Equal(expected + ".0", assembly.GetCustomAttribute<AssemblyFileVersionAttribute>()?.Version);
        Assert.StartsWith(expected, assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);
    }

    private static string PropsVersion(string root)
    {
        var props = XDocument.Load(Path.Combine(root, "Directory.Build.props"));
        return props.Descendants("Version").Single().Value;
    }

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Directory.Build.props"))
                && File.Exists(Path.Combine(dir.FullName, "installer", "ParentalControl.iss")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException($"Cannot find the repository root above {AppContext.BaseDirectory}.");
    }
}

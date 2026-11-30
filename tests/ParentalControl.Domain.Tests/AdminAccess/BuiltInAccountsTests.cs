using ParentalControl.Domain.AdminAccess;

namespace ParentalControl.Domain.Tests.AdminAccess;

public class BuiltInAccountsTests
{
    [Theory]
    [InlineData("S-1-5-21-1111111111-2222222222-3333333333-501")] // Guest ("Gast" on a German Windows)
    [InlineData("S-1-5-21-1111111111-2222222222-3333333333-503")] // DefaultAccount
    [InlineData("S-1-5-21-1111111111-2222222222-3333333333-504")] // WDAGUtilityAccount
    public void Built_in_accounts_are_hidden_by_their_RID(string sid)
    {
        Assert.True(BuiltInAccounts.IsHidden(sid));
    }

    [Theory]
    [InlineData("S-1-5-21-1111111111-2222222222-3333333333-500")]  // the built-in Administrator
    [InlineData("S-1-5-21-1111111111-2222222222-3333333333-1001")] // a user account
    [InlineData("S-1-5-21-1111111111-2222222222-3333333333-1501")]
    [InlineData("S-1-5-21-1111111111-2222222222-501")]             // not a machine SID
    [InlineData("S-1-5-32-544")]                                   // the Administrators group
    [InlineData("S-1-5-18")]
    [InlineData("")]
    [InlineData(null)]
    public void Other_SIDs_are_not_hidden(string? sid)
    {
        Assert.False(BuiltInAccounts.IsHidden(sid));
    }

    [Fact]
    public void No_product_source_finds_the_admin_group_by_its_name()
    {
        // A lookup or a compare by the English name fails on a German Windows ("Administratoren", "Gast"); use the SID (#101).
        var root = RepoRoot();
        var offenders = Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Where(f => System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(f), "FindByIdentity\\(\\s*\\w+\\s*,\\s*\"|Equals\\(\"(Guest|Administrators)\""))
            .ToList();
        Assert.Empty(offenders);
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

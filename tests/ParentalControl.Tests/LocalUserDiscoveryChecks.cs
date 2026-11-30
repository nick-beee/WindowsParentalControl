using System.Diagnostics;
using System.DirectoryServices.AccountManagement;
using System.Security.Principal;
using ParentalControl.Core.Platform;
using ParentalControl.Domain.AdminAccess;

/// <summary>
/// Issue #101: the Admin app finds the administrators by the SID of the Administrators group, not by its English name.
/// On test VM 102 the administrator "nick" must be an administrator and "Kid" must not. On CI these accounts do not
/// exist; there the checks use the account of the test, an elevated administrator.
/// </summary>
static class LocalUserDiscoveryChecks
{
    public static void Run()
    {
        Console.WriteLine("Testing the local user list (issue #101)...");

        using (var context = new PrincipalContext(ContextType.Machine))
        using (var group = LocalUserDiscovery.FindAdministratorsGroup(context))
        {
            Debug.Assert(group is not null, "#101: the Administrators group should be found by its SID");
            Debug.Assert(group!.Sid?.Value == BuiltInAccounts.AdministratorsGroupSid, $"#101: the group SID should be S-1-5-32-544, not {group.Sid}");
            Console.WriteLine($"   The Administrators group of this Windows is named \"{group.Name}\".");
            // The fallback for a member that Windows cannot resolve gives the same SIDs as GetMembers.
            var resolved = LocalUserDiscovery.MemberSids(group);
            var raw = LocalUserDiscovery.MemberSidsWithoutNames(group);
            Debug.Assert(raw.SetEquals(resolved), $"#101: the raw member SIDs ({string.Join(", ", raw)}) should equal the resolved ones ({string.Join(", ", resolved)})");
        }

        var users = LocalUserDiscovery.GetAllLocalUsers();
        foreach (var user in users)
            Console.WriteLine($"   {user.Username} ({user.Sid}): {(user.IsAdmin ? "administrator" : "standard user")}");

        Debug.Assert(users.All(u => !BuiltInAccounts.IsHidden(u.Sid)), "#101: Guest, DefaultAccount and WDAGUtilityAccount should not be listed");

        var nick = users.FirstOrDefault(u => string.Equals(u.Username, "nick", StringComparison.OrdinalIgnoreCase));
        if (nick is not null)
            Debug.Assert(nick.IsAdmin, "#101: the administrator nick should be listed as an administrator");
        var kid = users.FirstOrDefault(u => string.Equals(u.Username, "Kid", StringComparison.OrdinalIgnoreCase));
        if (kid is not null)
            Debug.Assert(!kid.IsAdmin, "#101: the standard user Kid should not be listed as an administrator");

        // The test account is an elevated administrator (CI, SSH as nick). If it is a local account, it must be in the list
        // as an administrator.
        using var identity = WindowsIdentity.GetCurrent();
        if (new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator) && identity.User is { } self
            && users.FirstOrDefault(u => string.Equals(u.Sid, self.Value, StringComparison.OrdinalIgnoreCase)) is { } me)
        {
            Debug.Assert(me.IsAdmin, $"#101: the elevated test account {me.Username} should be listed as an administrator");
        }

        Console.WriteLine("✅ Local user list (issue #101) Passed.");
    }
}

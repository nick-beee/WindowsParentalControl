using System.Collections;
using System.DirectoryServices;
using System.DirectoryServices.AccountManagement;
using System.Security.Principal;
using ParentalControl.Domain.AdminAccess;

namespace ParentalControl.Core.Platform;

/// <summary>A local user account of this PC for the user lists of the Admin app.</summary>
public sealed record LocalUser(string Sid, string Username, bool IsAdmin);

/// <summary>
/// Lists the enabled local user accounts of this PC and marks the members of the Administrators group (issue #101).
/// The group is found by its well-known SID S-1-5-32-544, never by its name: the name changes with the language of
/// Windows ("Administratoren" on a German Windows). The built-in Guest, DefaultAccount and WDAGUtilityAccount are
/// skipped by their RID (<see cref="BuiltInAccounts"/>), for the same reason.
/// </summary>
public static class LocalUserDiscovery
{
    public static List<LocalUser> GetAllLocalUsers()
    {
        var results = new List<LocalUser>();

        using var context = new PrincipalContext(ContextType.Machine);
        using var searcher = new PrincipalSearcher(new UserPrincipal(context));
        using var adminGroup = FindAdministratorsGroup(context);

        var adminSids = adminGroup is null ? new HashSet<string>(StringComparer.OrdinalIgnoreCase) : MemberSids(adminGroup);

        foreach (var principal in searcher.FindAll())
        {
            if (principal is not UserPrincipal user) continue;
            if (user.Sid is null) continue;
            if (user.Enabled == false) continue;

            var username = user.SamAccountName;
            if (string.IsNullOrEmpty(username)) continue;
            if (BuiltInAccounts.IsHidden(user.Sid.Value)) continue;

            results.Add(new LocalUser(user.Sid.Value, username, adminSids.Contains(user.Sid.Value)));
        }

        return results;
    }

    /// <summary>
    /// The SIDs of the direct members of the group. <c>GetMembers</c> resolves the name of each member and throws for a
    /// member that Windows cannot resolve (error 1332), for example a deleted account or an Azure AD SID. Then the SIDs
    /// come from the WinNT provider without a name lookup.
    /// </summary>
    public static HashSet<string> MemberSids(GroupPrincipal group)
    {
        try
        {
            return group.GetMembers()
                .Select(m => m.Sid?.Value)
                .OfType<string>()
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        catch (PrincipalOperationException)
        {
            return MemberSidsWithoutNames(group);
        }
    }

    /// <summary>The SIDs of the direct members from the WinNT provider, without a name lookup.</summary>
    public static HashSet<string> MemberSidsWithoutNames(GroupPrincipal group)
    {
        var sids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (group.GetUnderlyingObject() is not DirectoryEntry entry || entry.Invoke("Members") is not IEnumerable members)
            return sids;
        foreach (var member in members)
        {
            using var memberEntry = new DirectoryEntry(member);
            if (memberEntry.Properties["objectSid"].Value is byte[] bytes)
                sids.Add(new SecurityIdentifier(bytes, 0).Value);
        }
        return sids;
    }

    /// <summary>The local group BUILTIN\Administrators, found by its SID, or null if Windows does not give it.</summary>
    public static GroupPrincipal? FindAdministratorsGroup(PrincipalContext context) =>
        GroupPrincipal.FindByIdentity(context, IdentityType.Sid, BuiltInAccounts.AdministratorsGroupSid);
}

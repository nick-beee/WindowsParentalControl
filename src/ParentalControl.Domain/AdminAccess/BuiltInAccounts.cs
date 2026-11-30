using System.Globalization;

namespace ParentalControl.Domain.AdminAccess;

/// <summary>
/// The local accounts of Windows that the Admin app never lists (issue #101). The check uses the relative ID (RID) of
/// the SID, because the names of these accounts change with the language of Windows ("Guest" is "Gast" on a German
/// Windows).
/// </summary>
public static class BuiltInAccounts
{
    /// <summary>The well-known SID of the group BUILTIN\Administrators ("Administratoren" on a German Windows).</summary>
    public const string AdministratorsGroupSid = "S-1-5-32-544";

    public const int GuestRid = 501;
    public const int DefaultAccountRid = 503;
    public const int WdagUtilityAccountRid = 504;

    /// <summary>
    /// True for the built-in Guest, DefaultAccount and WDAGUtilityAccount of the local machine: a SID of the form
    /// <c>S-1-5-21-a-b-c-RID</c> with the RID 501, 503 or 504. The built-in Administrator (RID 500) is not in the list.
    /// </summary>
    public static bool IsHidden(string? sid)
    {
        if (sid is null || !sid.StartsWith("S-1-5-21-", StringComparison.OrdinalIgnoreCase))
            return false;
        var parts = sid.Split('-');
        // S, 1, 5, 21, three sub-authorities of the machine, RID.
        if (parts.Length != 8)
            return false;
        return int.TryParse(parts[^1], NumberStyles.None, CultureInfo.InvariantCulture, out var rid)
            && rid is GuestRid or DefaultAccountRid or WdagUtilityAccountRid;
    }
}

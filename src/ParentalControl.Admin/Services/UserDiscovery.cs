using ParentalControl.Core.Platform;

namespace ParentalControl.Admin.Services;

/// <summary>The local users for the dashboard. <see cref="LocalUserDiscovery"/> finds the administrators by SID (#101).</summary>
public static class UserDiscovery
{
    public static List<(string Sid, string Username)> GetNonAdminLocalUsers()
    {
        return GetAllLocalUsers()
            .Where(u => !u.IsAdmin)
            .Select(u => (u.Sid, u.Username))
            .ToList();
    }

    public static List<(string Sid, string Username, bool IsAdmin)> GetAllLocalUsers()
    {
        return LocalUserDiscovery.GetAllLocalUsers()
            .Select(u => (u.Sid, u.Username, u.IsAdmin))
            .ToList();
    }
}

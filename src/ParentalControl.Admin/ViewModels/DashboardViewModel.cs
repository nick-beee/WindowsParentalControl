using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ParentalControl.Admin.Services;
using ParentalControl.Core.Data;
using ParentalControl.Core.Models;

namespace ParentalControl.Admin.ViewModels;

public partial class DashboardViewModel : ObservableObject
{
    private readonly Action<UserRow> _navigateToDetail;

    [ObservableProperty]
    private ObservableCollection<UserRow> _standardUsers = [];

    [ObservableProperty]
    private ObservableCollection<UserRow> _adminUsers = [];

    [ObservableProperty]
    private ObservableCollection<EventRecord> _eventRecords = [];

    public Dictionary<string, string> SidToUsername { get; private set; } = new();

    /// <summary>
    /// True while the dashboard shows the web admin banner: in Local Mode while the web admin does not work (sign-in
    /// not set up or data folder not secured), in Server Mode always (issue #107).
    /// </summary>
    [ObservableProperty]
    private bool _isWebAdminBannerVisible;

    /// <summary>The headline of the banner.</summary>
    [ObservableProperty]
    private string _webAdminBannerTitle = string.Empty;

    /// <summary>The second line of the banner: what the parent must do.</summary>
    [ObservableProperty]
    private string _webAdminBannerHint = string.Empty;

    /// <summary>True for the amber warning style, false for the blue note of Server Mode.</summary>
    [ObservableProperty]
    private bool _isWebAdminBannerWarning;

    /// <summary>
    /// True while the setup lock after a move of the data folder is on (require-admin-sign-in S2): the service locks
    /// each session of a user who is not an administrator until a Restricted User exists or the parent finishes the setup.
    /// </summary>
    [ObservableProperty]
    private bool _isSetupLockActive;

    /// <summary>A warning while the Windows time zone differs from the Control Time Zone (control-clock).</summary>
    [ObservableProperty]
    private bool _hasTimeZoneWarning;

    [ObservableProperty]
    private string _timeZoneWarningText = string.Empty;

    public DashboardViewModel(Action<UserRow> navigateToDetail)
    {
        _navigateToDetail = navigateToDetail;
    }

    public void LoadAll()
    {
        var credentialSetUp = AdminAccessRepository.IsCredentialSetUp();
        var folder = ParentalControl.Core.Platform.DataFolderStatusStore.Read();
        var serviceRunning = ServiceState.IsRunning();
        // Read the mode before the banner: in Server Mode the local web admin is off (issue #107).
        ServerLink? serverLink;
        try { serverLink = ServerMode.Refresh(); }
        catch { serverLink = ServerMode.Link; }
        var banner = ParentalControl.Domain.DataFolder.AdminSignInStatus.WebAdminBanner(
            credentialSetUp, folder, serviceRunning, serverLink?.ServerUrl, TimeZoneInfo.Local);
        IsWebAdminBannerVisible = banner is not null;
        WebAdminBannerTitle = banner?.Title ?? string.Empty;
        WebAdminBannerHint = banner?.Hint ?? string.Empty;
        IsWebAdminBannerWarning = banner?.IsWarning ?? false;
        RefreshTimeZone();
        RefreshUsers();
        RefreshEvents();
        RefreshSetupLock();
    }

    private void RefreshTimeZone()
    {
        try
        {
            var control = ParentalControl.Core.ControlTime.ReadZone(ParentalControl.Core.Platform.DataFolderRegistry.Default);
            ParentalControl.Core.ControlTime.Use(control);
            var system = ParentalControl.Core.Platform.SystemTimeZone.CurrentZone();
            HasTimeZoneWarning = !string.Equals(control.Id, system.Id, StringComparison.OrdinalIgnoreCase);
            TimeZoneWarningText = HasTimeZoneWarning
                ? $"🕒 The limits use the Control Time Zone \"{control.DisplayName}\", but Windows now uses \"{system.DisplayName}\". " +
                  "If the family did not move or travel, a user changed the Windows time zone. Change the Control Time Zone in Settings."
                : string.Empty;
        }
        catch
        {
            HasTimeZoneWarning = false;
        }
    }

    private void RefreshSetupLock()
    {
        try
        {
            IsSetupLockActive = !string.IsNullOrEmpty(SettingsRepository.Get(SettingsRepository.KeyDataFolderSetupLock))
                                && !UserRepository.GetAll().Any(u => u.IsRestricted);
        }
        catch
        {
            IsSetupLockActive = false;
        }
    }

    /// <summary>Ends the setup lock without a Restricted User (S2). The service reads the setting every 2 seconds.</summary>
    [RelayCommand]
    private void FinishSetup()
    {
        var answer = MessageBox.Show(
            "No user is marked as restricted. If you finish the setup now, Parental Control enforces no limit until you mark the child as restricted. Finish the setup?",
            "Finish setup", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes)
            return;
        // SF1: delete the registry value too, so the next start of the service does not set the lock again.
        ParentalControl.Core.Platform.DataFolderRegistry.Default.TryClearSetupLockPending();
        SettingsRepository.Set(SettingsRepository.KeyDataFolderSetupLock, string.Empty);
        RefreshSetupLock();
    }

    [RelayCommand]
    private void RefreshUsers()
    {
        try
        {
            var systemUsers = UserDiscovery.GetAllLocalUsers();

            // central-policy-server D12: in Server Mode the users table is policy of the server (the Policy Revisions
            // write it), so the Admin app only reads it.
            ServerLink? serverLink;
            try { serverLink = ServerMode.Refresh(); }
            catch { serverLink = ServerMode.Link; }
            if (serverLink is null)
            {
                foreach (var (sid, username, isAdmin) in systemUsers)
                {
                    if (isAdmin) continue;
                    var existing = UserRepository.GetBySid(sid);
                    UserRepository.Upsert(sid, username, existing?.IsRestricted ?? false);
                }

                // Remove users who have been promoted to admin from the DB
                foreach (var (sid, username, isAdmin) in systemUsers)
                {
                    if (!isAdmin) continue;
                    UserRepository.DeleteBySid(sid);
                }
            }

            // In Server Mode the service can write a row for an administrator session, and the app does not delete it
            // (#96). So the standard list never shows an administrator account.
            var adminSids = new HashSet<string>(
                systemUsers.Where(u => u.IsAdmin).Select(u => u.Sid), StringComparer.OrdinalIgnoreCase);
            var dbUsers = UserRepository.GetAll();
            var standard = dbUsers
                .Where(u => !adminSids.Contains(u.Sid))
                .Select(UserRow.FromDatabase)
                .ToList();
            var admins = systemUsers
                .Where(u => u.IsAdmin)
                .Select(u => UserRow.ForAdmin(u.Sid, u.Username))
                .ToList();

            StandardUsers = new ObservableCollection<UserRow>(standard);
            AdminUsers = new ObservableCollection<UserRow>(admins);

            SidToUsername = standard.Concat(admins)
                .GroupBy(u => u.Sid, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().Username, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Error loading users: {ex.Message}", "Error",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    [RelayCommand]
    private void RefreshEvents()
    {
        var events = EventRepository.GetEvents();
        foreach (var evt in events)
        {
            evt.Username = SidToUsername.TryGetValue(evt.UserSid, out var name) ? name : evt.UserSid;
        }
        EventRecords = new ObservableCollection<EventRecord>(events);
    }

    [RelayCommand]
    private void NavigateToUser(UserRow user)
    {
        _navigateToDetail(user);
    }
}

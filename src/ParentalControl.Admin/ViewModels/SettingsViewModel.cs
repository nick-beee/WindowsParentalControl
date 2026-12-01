using System.IO;
using System.Windows.Media.Imaging;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ParentalControl.Core.Data;
using ParentalControl.Core.Security;
using ParentalControl.Core.Services;
using ParentalControl.Core;
using ParentalControl.Core.ServerSync;
using ParentalControl.Domain.AdminAccess;
using ParentalControl.Domain.PolicySync;
using ParentalControl.Domain.DataFolder;

namespace ParentalControl.Admin.ViewModels;

public partial class SettingsViewModel : ObservableObject
{
    private readonly Action _navigateBack;

    [ObservableProperty]
    private string _telegramBotToken = string.Empty;

    [ObservableProperty]
    private string _telegramChatId = string.Empty;

    [ObservableProperty]
    private string _alertIntervals = "15,5,1";

    [ObservableProperty]
    private int _maxDailyRequests = 1;

    // Web admin sign-in (require-admin-sign-in D11). The secret shows only during a setup, never after it.
    [ObservableProperty]
    private bool _isSignInSetUp;

    [ObservableProperty]
    private string _signInStatusText = string.Empty;

    /// <summary>The warning about a data folder that the service moved away, or empty (finding B2).</summary>
    [ObservableProperty]
    private string _dataFolderWarningText = string.Empty;

    [ObservableProperty]
    private bool _hasDataFolderWarning;

    [ObservableProperty]
    private string _setupButtonText = "Set up sign-in";

    [ObservableProperty]
    private bool _isSetupInProgress;

    [ObservableProperty]
    private string _pendingSecretText = string.Empty;

    [ObservableProperty]
    private BitmapSource? _totpQrImage;

    [ObservableProperty]
    private bool _hasQrCode;

    [ObservableProperty]
    private string _setupCode = string.Empty;

    [ObservableProperty]
    private string _setupError = string.Empty;

    [ObservableProperty]
    private string _signInActionStatus = string.Empty;

    private string _pendingSecret = string.Empty;

    [ObservableProperty]
    private string _testStatus = string.Empty;

    // Application Version & Built-in Updater
    [ObservableProperty]
    private string _currentVersion = AppVersion.DisplayName;

    [ObservableProperty]
    private string _updateStatus = string.Empty;

    [ObservableProperty]
    private bool _hasUpdate;

    [ObservableProperty]
    private string _latestVersion = string.Empty;

    [ObservableProperty]
    private string _releaseTitle = string.Empty;

    [ObservableProperty]
    private string _releaseNotes = string.Empty;

    [ObservableProperty]
    private string? _downloadUrl;

    [ObservableProperty]
    private bool _isCheckingUpdate;
    [ObservableProperty]
    private bool _isInstallingUpdate;

    [ObservableProperty]
    private int _downloadProgress;

    [ObservableProperty]
    private bool _isProgressIndeterminate;

    [ObservableProperty]
    private bool _isChangelogExpanded;

    [ObservableProperty]
    private bool _hasMoreChangelog;

    [ObservableProperty]
    private string _displayedReleaseNotes = string.Empty;

    [ObservableProperty]
    private string _changelogToggleText = string.Empty;

    private readonly List<string> _parsedChangelog = new();
    // Customizable User Notification Messages
    [ObservableProperty]
    private string _languagePreset = "de";

    [ObservableProperty]
    private string _msgLimitWarn = string.Empty;

    [ObservableProperty]
    private string _msgCurfewWarn = string.Empty;

    [ObservableProperty]
    private string _msgLimitReached = string.Empty;

    [ObservableProperty]
    private string _msgCurfewReached = string.Empty;

    [ObservableProperty]
    private string _msgLoginDeniedLimit = string.Empty;

    [ObservableProperty]
    private string _msgLoginDeniedCurfew = string.Empty;

    [ObservableProperty]
    private string _msgRemoteLock = string.Empty;

    [ObservableProperty]
    private string _msgBonusGranted = string.Empty;

    [ObservableProperty]
    private bool _telegramNotifySignIn = true;

    [ObservableProperty]
    private bool _telegramNotifySignOut = true;

    [ObservableProperty]
    private bool _telegramNotifyAdminLogon = true;

    // Control Time Zone (control-clock): the limits use this zone, not the system time zone.
    public IReadOnlyList<TimeZoneInfo> TimeZones { get; } = TimeZoneInfo.GetSystemTimeZones();

    [ObservableProperty]
    private TimeZoneInfo? _selectedControlZone;

    [ObservableProperty]
    private string _timeZoneStatusText = string.Empty;

    [ObservableProperty]
    private string _timeZoneWarningText = string.Empty;

    [ObservableProperty]
    private bool _hasTimeZoneWarning;

    [ObservableProperty]
    private string _timeZoneSaveStatus = string.Empty;

    // Server Mode (central-policy-server, design D12, spec "Server status in the Admin app"). In Server Mode the policy
    // keys of this view (warning intervals, request limit, messages, Language Preset, Telegram notices) are read-only.
    // The Control Time Zone, the TOTP setup and the data folder stay editable. server-telegram (design D11): the bot
    // runs on the server, so the bot token and the chat ID are read-only too, and "Move bot to server" offers a local token.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPolicyEditable))]
    [NotifyPropertyChangedFor(nameof(IsLocalMode))]
    private bool _isServerMode;

    public bool IsPolicyEditable => !IsServerMode;

    public bool IsLocalMode => !IsServerMode;

    /// <summary>The text of the Telegram section in Server Mode.</summary>
    public string TelegramServerText => ServerLinkStatus.TelegramOnServer;

    /// <summary>The line next to "Move bot to server".</summary>
    public string LocalTokenText => ServerLinkStatus.LocalTokenUnused;

    /// <summary>True in Server Mode while the PC has a local bot token (design D11: also right after a Pairing).</summary>
    [ObservableProperty]
    private bool _canMoveBot;

    [ObservableProperty]
    private string _botMoveStatus = string.Empty;

    /// <summary>The line while the server named no Telegram support (design D14).</summary>
    [ObservableProperty]
    private string _serverTelegramWarning = string.Empty;

    [ObservableProperty]
    private string _serverStatusText = string.Empty;

    [ObservableProperty]
    private string _managedText = string.Empty;

    [ObservableProperty]
    private string _serverRemovedWarning = string.Empty;

    /// <summary>The warnings of the policy features (category-breaks, ADR 0017); empty if none.</summary>
    [ObservableProperty]
    private string _serverFeatureWarning = string.Empty;

    [ObservableProperty]
    private bool _isRemovedByServer;

    [ObservableProperty]
    private string _serverActionStatus = string.Empty;

    [ObservableProperty]
    private bool _isServerActionRunning;

    // True while ServerActionStatus shows the result of a Pairing. Only that line follows the applied revision; the
    // result of an unpair stays as it is (issue #103).
    private bool _actionShowsPairing;

    // Reads server_link again while the view is visible, because the service applies new revisions in its own process.
    private readonly DispatcherTimer _serverStatusTimer = new() { Interval = TimeSpan.FromSeconds(10) };

    public SettingsViewModel(Action navigateBack)
    {
        _navigateBack = navigateBack;
        _serverStatusTimer.Tick += (_, _) =>
        {
            if (!IsServerActionRunning)
                RefreshServerStatus();
        };
        LoadSettings();
    }

    /// <summary>Starts the periodic read of the server status. The view calls it when it is loaded.</summary>
    public void StartServerStatusPolling() => _serverStatusTimer.Start();

    /// <summary>Stops the periodic read. The view calls it when it is unloaded.</summary>
    public void StopServerStatusPolling() => _serverStatusTimer.Stop();

    /// <summary>Reads <c>server_link</c> again: the service writes the status columns from its own process.</summary>
    [RelayCommand]
    private void RefreshServerStatus()
    {
        ServerLink? link;
        try
        {
            link = ServerMode.Refresh();
        }
        catch (Exception ex)
        {
            ServerStatusText = "The status of the server could not be read: " + ex.Message;
            return;
        }
        var modeChanged = IsServerMode != (link is not null);
        IsServerMode = link is not null;
        // A Pairing or an unpair changes the line of the web admin sign-in too (issue #107).
        if (modeChanged)
            RefreshSignInState();
        ServerStatusText = ServerLinkStatus.Describe(link, DateTime.UtcNow, TimeZoneInfo.Local);
        RefreshTelegramState(link);
        ManagedText = link is null ? string.Empty : ServerLinkStatus.ReadOnlyEditors(link.ServerUrl);
        ServerRemovedWarning = ServerLinkStatus.RemovedWarning(link) ?? string.Empty;
        IsRemovedByServer = ServerRemovedWarning.Length > 0;
        RefreshFeatureWarnings(link);
        if (_actionShowsPairing)
        {
            // The line under the button follows the applied revision of the status block, or goes after an unpair.
            ServerActionStatus = link is null ? string.Empty : ServerLinkStatus.Connected(link.AppliedRevision);
            _actionShowsPairing = link is not null;
        }
    }

    /// <summary>The warnings of the policy features (category-breaks, ADR 0017): a refused revision, a server without category breaks.</summary>
    private void RefreshFeatureWarnings(ServerLink? link)
    {
        try
        {
            var hasRule = link is not null && UserRepository.GetAll().Where(u => u.IsRestricted)
                .Any(u => CategoryBreakRepository.GetRules(u.Id).Values.Any(r => r.Enabled));
            ServerFeatureWarning = ServerLinkStatus.FeatureWarnings(link, ServerLinkRepository.GetFeatures(), hasRule);
        }
        catch (Exception ex)
        {
            ServerFeatureWarning = "The policy features could not be read: " + ex.Message;
        }
    }

    /// <summary>The Telegram state of Server Mode: the move button and the warning of a server without the bot.</summary>
    private void RefreshTelegramState(ServerLink? link)
    {
        try
        {
            CanMoveBot = link is not null && !string.IsNullOrWhiteSpace(SettingsRepository.Get(SettingsRepository.KeyTelegramBotToken));
            ServerTelegramWarning = link is { LastContactUtc: not null }
                && !ServerLinkRepository.GetFeatures().Contains(Domain.PolicySync.TelegramRoutes.FeatureTelegram)
                ? ServerLinkStatus.ServerHasNoTelegram
                : string.Empty;
        }
        catch (Exception ex)
        {
            ServerTelegramWarning = "The Telegram state could not be read: " + ex.Message;
        }
    }

    /// <summary>"Move bot to server" (server-telegram, design D11): the signed offer of the local token.</summary>
    [RelayCommand]
    private async Task MoveBotToServerAsync()
    {
        IsServerActionRunning = true;
        BotMoveStatus = "The PC offers its bot to the server ...";
        try
        {
            var (outcome, error) = await new ServerPairing().OfferBotAsync(CancellationToken.None);
            BotMoveStatus = ServerLinkStatus.BotOffer(outcome, error);
            if (outcome == BotOfferOutcome.Moved)
                TelegramBotToken = string.Empty;
        }
        catch (Exception ex)
        {
            BotMoveStatus = ServerLinkStatus.BotOffer(BotOfferOutcome.Failed, ex.Message);
        }
        finally
        {
            IsServerActionRunning = false;
            RefreshServerStatus();
        }
    }

    /// <summary>Sets the line under the buttons. A Pairing line follows the applied revision at each refresh.</summary>
    private void SetServerActionStatus(string text, bool pairing = false)
    {
        ServerActionStatus = text;
        _actionShowsPairing = pairing;
    }

    /// <summary>Opens the dialog "Connect to server" (design D7).</summary>
    [RelayCommand]
    private void ConnectServer()
    {
        RefreshServerStatus();
        if (IsServerMode)
            return;
        var window = new Views.ServerConnectWindow { Owner = Application.Current?.MainWindow };
        window.ShowDialog();
        LoadSettings();
        if (window.AppliedRevision is { } revision)
            SetServerActionStatus(ServerLinkStatus.Connected(revision), pairing: true);
    }

    /// <summary>"Disconnect from server" (design D12): the PC goes back to Local Mode with the last applied policy.</summary>
    [RelayCommand]
    private async Task DisconnectServerAsync()
    {
        if (ServerMode.Refresh() is not { } link)
        {
            RefreshServerStatus();
            return;
        }
        var answer = MessageBox.Show(
            $"Disconnect this PC from the server {link.ServerUrl}?\n\n" +
            "The PC keeps the last applied policy and is then in Local Mode: you change the limits here again " +
            "and in the local web admin. The Device Key is deleted. A new connection needs a new Pairing Code.\n\n" +
            ServerLinkStatus.UnpairTelegramWarning,
            "Disconnect from server", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes)
            return;

        IsServerActionRunning = true;
        SetServerActionStatus("The PC disconnects from the server ...");
        try
        {
            var result = await new ServerPairing().UnpairAsync(CancellationToken.None);
            var lines = new List<string> { "Disconnected. The PC is in Local Mode and keeps the last policy." };
            if (!result.ServerConfirmed)
                lines.Add("The server did not confirm the disconnect (" + result.ServerError + "). Remove the device in the web admin of the Policy Server.");
            if (result.KeyError is not null)
                lines.Add("The Device Key could not be deleted: " + result.KeyError);
            lines.Add("The local web admin works again within 30 seconds.");
            ServerActionStatus = string.Join(Environment.NewLine, lines);
        }
        catch (Exception ex)
        {
            ServerActionStatus = "The disconnect failed: " + ex.Message;
        }
        finally
        {
            IsServerActionRunning = false;
            LoadSettings();
        }
    }

    /// <summary>True if the policy can change here. Else it shows the text that names the server and returns false.</summary>
    private bool EnsurePolicyEditable()
    {
        if (ServerMode.Refresh() is not { } link)
            return true;
        MessageBox.Show(ServerLinkStatus.ReadOnlyEditors(link.ServerUrl), "Managed by the server", MessageBoxButton.OK, MessageBoxImage.Information);
        RefreshServerStatus();
        return false;
    }

    /// <summary>Reads the Control Time Zone and the system time zone and shows a warning while they differ.</summary>
    private void RefreshTimeZone()
    {
        var control = ControlTime.ReadZone(Core.Platform.DataFolderRegistry.Default);
        ControlTime.Use(control);
        var system = Core.Platform.SystemTimeZone.CurrentZone();
        SelectedControlZone = TimeZones.FirstOrDefault(z => string.Equals(z.Id, control.Id, StringComparison.OrdinalIgnoreCase)) ?? control;
        TimeZoneStatusText = $"Control Time Zone: {control.DisplayName}\nWindows time zone now: {system.DisplayName}";
        var differs = !string.Equals(control.Id, system.Id, StringComparison.OrdinalIgnoreCase);
        HasTimeZoneWarning = differs;
        TimeZoneWarningText = differs
            ? "The Windows time zone differs from the Control Time Zone. The limits still use the Control Time Zone. " +
              "If the family moved or travels, select the new zone here. If not, a user changed the Windows time zone."
            : string.Empty;
    }

    /// <summary>Saves the selected zone in the registry. The service uses it within 60 seconds.</summary>
    [RelayCommand]
    private void SaveControlTimeZone()
    {
        if (SelectedControlZone is not { } zone || Core.Platform.SystemTimeZone.Find(zone.Id) is null)
        {
            TimeZoneSaveStatus = "Select a time zone of Windows.";
            return;
        }

        try
        {
            Core.Platform.DataFolderRegistry.Default.WriteControlTimeZone(zone.Id);
            RefreshTimeZone();
            TimeZoneSaveStatus = $"Saved. The service uses \"{zone.Id}\" within 60 seconds. \"Today\" is now the date in this zone.";
        }
        catch (Exception ex)
        {
            TimeZoneSaveStatus = "Could not save the time zone: " + ex.Message;
        }
    }

    public void LoadSettings()
    {
        TelegramBotToken = SettingsRepository.Get(SettingsRepository.KeyTelegramBotToken);
        TelegramChatId = SettingsRepository.Get(SettingsRepository.KeyTelegramChatId);
        TelegramNotifySignIn = SettingsRepository.IsTelegramNotifySignInEnabled();
        TelegramNotifySignOut = SettingsRepository.IsTelegramNotifySignOutEnabled();
        TelegramNotifyAdminLogon = SettingsRepository.IsTelegramNotifyAdminLogonEnabled();
        AlertIntervals = SettingsRepository.Get(SettingsRepository.KeyAlertIntervals, "15,5,1");
        MaxDailyRequests = SettingsRepository.GetMaxDailyRequests();
        RefreshSignInState();
        RefreshTimeZone();
        RefreshServerStatus();

        // Load message templates
        LanguagePreset = SettingsRepository.GetLanguagePreset();
        MsgLimitWarn = SettingsRepository.GetMessage(SettingsRepository.KeyMsgLimitWarn);
        MsgCurfewWarn = SettingsRepository.GetMessage(SettingsRepository.KeyMsgCurfewWarn);
        MsgLimitReached = SettingsRepository.GetMessage(SettingsRepository.KeyMsgLimitReached);
        MsgCurfewReached = SettingsRepository.GetMessage(SettingsRepository.KeyMsgCurfewReached);
        MsgLoginDeniedLimit = SettingsRepository.GetMessage(SettingsRepository.KeyMsgLoginDeniedLimit);
        MsgLoginDeniedCurfew = SettingsRepository.GetMessage(SettingsRepository.KeyMsgLoginDeniedCurfew);
        MsgRemoteLock = SettingsRepository.GetMessage(SettingsRepository.KeyMsgRemoteLock);
        MsgBonusGranted = SettingsRepository.GetMessage(SettingsRepository.KeyMsgBonusGranted);
    }

    [RelayCommand]
    private void ApplyPresetDe() => ApplyPreset("de", "German");

    [RelayCommand]
    private void ApplyPresetEn() => ApplyPreset("en", "English");

    /// <summary>Applies a Language Preset. The texts that the parent edited stay; the status line names them.</summary>
    private void ApplyPreset(string preset, string name)
    {
        if (!EnsurePolicyEditable())
            return;
        var kept = SettingsRepository.ApplyLanguagePreset(preset);
        LoadSettings();
        TestStatus = kept.Count == 0
            ? $"Applied {name} preset."
            : $"Applied {name} preset. {kept.Count} edited text(s) kept: {string.Join(", ", kept)}.";
    }

    [RelayCommand]
    private void GoBack()
    {
        _navigateBack();
    }

    private void RefreshSignInState()
    {
        IsSignInSetUp = AdminAccessRepository.IsCredentialSetUp();
        // The state of the data folder step comes from the service (registry), so the text shows the real state of
        // the web admin and not only the saved setup (finding S3).
        var folder = Core.Platform.DataFolderStatusStore.Read();
        // In Server Mode the local web admin is off, so the line names the Policy Server and not a lock (issue #107).
        ServerLink? link;
        try { link = ServerMode.Link; }
        catch { link = null; }
        SignInStatusText = AdminSignInStatus.Describe(IsSignInSetUp, AdminAccessRepository.GetSetupTime(), folder, TimeZoneInfo.Local,
            Services.ServiceState.IsRunning(), link?.ServerUrl);
        // A warning shows while the old folder still exists, so the parent knows what to delete.
        var warnings = new[]
        {
            folder.QuarantinedTo is { } moved && Directory.Exists(moved) ? AdminSignInStatus.QuarantineWarning(folder, TimeZoneInfo.Local) : null,
            folder.RelocatedFrom is { } old && Directory.Exists(old) ? AdminSignInStatus.RelocationWarning(folder, TimeZoneInfo.Local) : null,
            AdminSignInStatus.StepWarning(folder),
        }.Where(w => w is not null).ToList();
        DataFolderWarningText = string.Join(Environment.NewLine + Environment.NewLine, warnings);
        HasDataFolderWarning = warnings.Count > 0;
        SetupButtonText = IsSignInSetUp ? "Set up a new secret" : "Set up sign-in";
    }

    /// <summary>Starts a setup with a new secret. Nothing is saved until the parent confirms a code.</summary>
    [RelayCommand]
    private void StartSignInSetup()
    {
        _pendingSecret = TotpService.GenerateSecret();
        PendingSecretText = string.Join(" ", _pendingSecret.Chunk(4).Select(c => new string(c)));
        SetupCode = string.Empty;
        SetupError = string.Empty;
        SignInActionStatus = string.Empty;
        RefreshQrCode(TotpService.GenerateOtpauthUri("ParentalControl", Environment.MachineName, _pendingSecret));
        IsSetupInProgress = true;
    }

    /// <summary>
    /// Saves the new secret only for a valid current code. The save also ends all web sessions and clears the
    /// login limit, and the confirmation code cannot log in on the web.
    /// </summary>
    [RelayCommand]
    private void ConfirmSignInSetup()
    {
        if (!IsSetupInProgress || string.IsNullOrEmpty(_pendingSecret))
            return;

        var now = DateTimeOffset.UtcNow;
        if (!Totp.TryVerify(_pendingSecret, SetupCode, now, Totp.NoStepUsed, out var step))
        {
            SetupError = "The code does not match. Check that the time on the phone is correct and enter the current code.";
            return;
        }

        try
        {
            AdminAccessRepository.CompleteSetup(_pendingSecret, step, now);
        }
        catch (Exception ex)
        {
            SetupError = "The sign-in could not be saved: " + ex.Message;
            return;
        }

        EndSetup();
        RefreshSignInState();
        SignInActionStatus = "✅ The sign-in is set up. All earlier web sessions are signed out.";
    }

    [RelayCommand]
    private void CancelSignInSetup()
    {
        EndSetup();
    }

    private void EndSetup()
    {
        _pendingSecret = string.Empty;
        PendingSecretText = string.Empty;
        SetupCode = string.Empty;
        SetupError = string.Empty;
        TotpQrImage = null;
        HasQrCode = false;
        IsSetupInProgress = false;
    }

    [RelayCommand]
    private void SignOutAllWebSessions()
    {
        AdminAccessRepository.SignOutAllSessions();
        SignInActionStatus = "✅ All web sessions are signed out.";
    }

    [RelayCommand]
    private void ClearLoginLimit()
    {
        var count = AdminAccessRepository.DeleteAllFailures();
        SignInActionStatus = $"✅ The login limit is cleared ({count} failed codes removed).";
    }

    private void RefreshQrCode(string uri)
    {
        try
        {
            var pngBytes = TotpService.GenerateQrCodePng(uri, 6);
            var image = new BitmapImage();
            using var ms = new MemoryStream(pngBytes);
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = ms;
            image.EndInit();
            image.Freeze();
            TotpQrImage = image;
            HasQrCode = true;
        }
        catch
        {
            TotpQrImage = null;
            HasQrCode = false;
        }
    }

    [RelayCommand]
    private async Task TestTelegram()
    {
        // Server Mode (server-telegram, design D1): this PC sends nothing to Telegram; the server web admin has the test.
        if (ServerMode.Refresh() is not null)
        {
            TestStatus = ServerLinkStatus.TelegramOnServer;
            return;
        }
        TestStatus = "Checking connectivity...";
        var isOnline = await TelegramBotService.CheckConnectivityAsync();
        if (!isOnline)
        {
            TestStatus = "❌ No internet or Telegram unreachable.";
            return;
        }

        if (string.IsNullOrWhiteSpace(TelegramBotToken) || string.IsNullOrWhiteSpace(TelegramChatId))
        {
            TestStatus = "⚠️ Please enter Bot Token and Chat ID first.";
            return;
        }

        TestStatus = "Sending test message...";
        if (TelegramChatId.Trim().StartsWith("@"))
        {
            TestStatus = "⚠️ Telegram requires numeric Chat ID (e.g. 123456789), not @username.";
            return;
        }

        try
        {
            using var client = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            var url = $"https://api.telegram.org/bot{TelegramBotToken.Trim()}/sendMessage";
            var payload = new
            {
                chat_id = TelegramChatId.Trim(),
                text = "🔔 *Parental Control: Testnachricht*\nDie Telegram-Nachrichten funktionieren auf " + Environment.MachineName + ".",
                parse_mode = "Markdown"
            };
            var json = System.Text.Json.JsonSerializer.Serialize(payload);
            using var content = new System.Net.Http.StringContent(json, System.Text.Encoding.UTF8, "application/json");
            var res = await client.PostAsync(url, content);
            if (res.IsSuccessStatusCode)
            {
                TestStatus = "✅ Test message delivered to Telegram!";
            }
            else
            {
                var errorBody = await res.Content.ReadAsStringAsync();
                try
                {
                    var errDoc = System.Text.Json.Nodes.JsonNode.Parse(errorBody);
                    var desc = errDoc?["description"]?.ToString();
                    TestStatus = $"❌ Telegram error: {desc ?? res.StatusCode.ToString()}";
                }
                catch
                {
                    TestStatus = $"❌ Telegram returned error: {res.StatusCode}";
                }
            }
        }
        catch (Exception ex)
        {
            TestStatus = $"❌ Error: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task DetectChatId()
    {
        if (ServerMode.Refresh() is not null)
        {
            TestStatus = ServerLinkStatus.TelegramOnServer;
            return;
        }
        if (string.IsNullOrWhiteSpace(TelegramBotToken))
        {
            TestStatus = "⚠️ Enter Bot Token first.";
            return;
        }

        TestStatus = "Checking for messages to bot...";
        try
        {
            using var client = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            var url = $"https://api.telegram.org/bot{TelegramBotToken.Trim()}/getUpdates";
            var res = await client.GetStringAsync(url);
            var doc = System.Text.Json.Nodes.JsonNode.Parse(res);
            var results = doc?["result"]?.AsArray();
            if (results != null && results.Count > 0)
            {
                var lastMsg = results.LastOrDefault(u => u?["message"] != null)?["message"];
                var from = lastMsg?["from"];
                var detectedId = from?["id"]?.ToString();
                var detectedUser = from?["username"]?.ToString() ?? from?["first_name"]?.ToString();
                if (!string.IsNullOrEmpty(detectedId))
                {
                    TelegramChatId = detectedId;
                    TestStatus = $"✅ Detected ID {detectedId} for {detectedUser}!";
                    return;
                }
            }
            TestStatus = "⚠️ No messages found. Open bot in Telegram & send /start first!";
        }
        catch (Exception ex)
        {
            TestStatus = $"❌ Error: {ex.Message}";
        }
    }

    [RelayCommand]
    private void SaveSettings()
    {
        // Server Mode (design D12; server-telegram D11): the keys of this view are policy keys of the server, and the bot
        // runs on the server, so nothing of this view is saved here.
        if (ServerMode.Refresh() is { } link)
        {
            RefreshServerStatus();
            MessageBox.Show(ServerLinkStatus.ReadOnlyEditors(link.ServerUrl) + "\n\n" + ServerLinkStatus.TelegramOnServer,
                "Managed by the server", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        SettingsRepository.Set(SettingsRepository.KeyTelegramBotToken, TelegramBotToken.Trim());
        SettingsRepository.Set(SettingsRepository.KeyTelegramChatId, TelegramChatId.Trim());
        SettingsRepository.Set(SettingsRepository.KeyTelegramNotifySignIn, TelegramNotifySignIn ? "true" : "false");
        SettingsRepository.Set(SettingsRepository.KeyTelegramNotifySignOut, TelegramNotifySignOut ? "true" : "false");
        SettingsRepository.Set(SettingsRepository.KeyTelegramNotifyAdminLogon, TelegramNotifyAdminLogon ? "true" : "false");
        SettingsRepository.Set(SettingsRepository.KeyAlertIntervals, AlertIntervals.Trim());
        SettingsRepository.Set(SettingsRepository.KeyMaxDailyRequests, MaxDailyRequests.ToString());
        // The sign-in settings are not saved here: only a confirmed setup writes them.

        // Save customizable messages
        SettingsRepository.Set(SettingsRepository.KeyMsgLimitWarn, MsgLimitWarn.Trim());
        SettingsRepository.Set(SettingsRepository.KeyMsgCurfewWarn, MsgCurfewWarn.Trim());
        SettingsRepository.Set(SettingsRepository.KeyMsgLimitReached, MsgLimitReached.Trim());
        SettingsRepository.Set(SettingsRepository.KeyMsgCurfewReached, MsgCurfewReached.Trim());
        SettingsRepository.Set(SettingsRepository.KeyMsgLoginDeniedLimit, MsgLoginDeniedLimit.Trim());
        SettingsRepository.Set(SettingsRepository.KeyMsgLoginDeniedCurfew, MsgLoginDeniedCurfew.Trim());
        SettingsRepository.Set(SettingsRepository.KeyMsgRemoteLock, MsgRemoteLock.Trim());
        SettingsRepository.Set(SettingsRepository.KeyMsgBonusGranted, MsgBonusGranted.Trim());

        MessageBox.Show("Settings saved successfully.", "Success", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    [RelayCommand]
    private async Task CheckForUpdatesAsync()
    {
        IsCheckingUpdate = true;
        UpdateStatus = "Checking GitHub Releases for updates...";
        try
        {
            var res = await UpdateService.CheckForUpdatesAsync();
            if (res.Error != null)
            {
                UpdateStatus = $"Check failed: {res.Error}";
                HasUpdate = false;
            }
            else if (res.HasUpdate)
            {
                HasUpdate = true;
                LatestVersion = res.LatestVersion;
                ReleaseTitle = res.ReleaseTitle;
                ReleaseNotes = res.ReleaseNotes;
                ProcessReleaseNotes(res.ReleaseNotes);
                DownloadUrl = res.DownloadUrl;
                UpdateStatus = $"Update v{res.LatestVersion} is available!";
            }
            else
            {
                HasUpdate = false;
                UpdateStatus = $"You have the latest version ({AppVersion.DisplayName}).";
            }
        }
        catch (Exception ex)
        {
            UpdateStatus = $"Error: {ex.Message}";
        }
        finally
        {
            IsCheckingUpdate = false;
        }
    }

    private void ProcessReleaseNotes(string rawNotes)
    {
        _parsedChangelog.Clear();
        if (!string.IsNullOrWhiteSpace(rawNotes))
        {
            var lines = rawNotes.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var line in lines)
            {
                var trimmed = line.Trim();
                if (trimmed.StartsWith("##") || string.IsNullOrWhiteSpace(trimmed)) continue;
                if (trimmed.StartsWith("**Full Changelog**", StringComparison.OrdinalIgnoreCase)) continue;

                if (trimmed.StartsWith("* ") || trimmed.StartsWith("- "))
                {
                    _parsedChangelog.Add("• " + trimmed.Substring(2).Trim());
                }
                else
                {
                    _parsedChangelog.Add(trimmed);
                }
            }
        }

        HasMoreChangelog = _parsedChangelog.Count > 4;
        IsChangelogExpanded = false;
        RefreshChangelogView();
    }

    private void RefreshChangelogView()
    {
        if (_parsedChangelog.Count == 0)
        {
            DisplayedReleaseNotes = !string.IsNullOrWhiteSpace(ReleaseNotes) ? ReleaseNotes : "Fixes and new features.";
            return;
        }

        if (IsChangelogExpanded || _parsedChangelog.Count <= 4)
        {
            DisplayedReleaseNotes = string.Join("\n", _parsedChangelog);
            ChangelogToggleText = "Show less ▲";
        }
        else
        {
            var preview = _parsedChangelog.Take(4);
            DisplayedReleaseNotes = string.Join("\n", preview) + $"\n... (+{_parsedChangelog.Count - 4} more changes)";
            ChangelogToggleText = $"Show all changes ({_parsedChangelog.Count}) ▼";
        }
    }

    [RelayCommand]
    private void ToggleChangelog()
    {
        IsChangelogExpanded = !IsChangelogExpanded;
        RefreshChangelogView();
    }

    [RelayCommand]
    private async Task ApplyUpdateAsync()
    {
        if (string.IsNullOrWhiteSpace(DownloadUrl))
        {
            MessageBox.Show("This release has no installer URL.", "Error", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var confirm = MessageBox.Show(
            $"Download the update v{LatestVersion} now?\nAfter the download, you can open the setup wizard to install the update.",
            "Download Update",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes) return;

        IsInstallingUpdate = true;
        IsProgressIndeterminate = true;
        DownloadProgress = 0;
        UpdateStatus = "Preparing the download...";

        var progress = new Progress<int>(pct =>
        {
            IsProgressIndeterminate = false;
            DownloadProgress = pct;
            UpdateStatus = $"Downloading the installer: {pct}%";
        });

        try
        {
            var (success, installerPath, msg) = await UpdateService.DownloadVerifiedUpdateAsync(progress);
            IsInstallingUpdate = false;

            if (!success || string.IsNullOrWhiteSpace(installerPath))
            {
                UpdateStatus = msg;
                MessageBox.Show(msg, "Download Failed", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            UpdateStatus = "Download complete. Waiting for the install confirmation.";

            var installConfirm = MessageBox.Show(
                $"The download of update v{LatestVersion} is complete.\n\nOpen the installer now to start the installation?\n\n(This Admin app closes so that the update can install. It can open again after the installation.)",
                "Install Update",
                MessageBoxButton.YesNo,
                MessageBoxImage.Information);

            if (installConfirm == MessageBoxResult.Yes)
            {
                var (launched, launchMsg) = UpdateService.LaunchInstaller(installerPath, silent: false, english: true);
                if (launched)
                {
                    System.Windows.Application.Current.Shutdown();
                }
                else
                {
                    MessageBox.Show(launchMsg, "Installer Failed", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            else
            {
                UpdateStatus = $"The installer is saved at:\n{installerPath}\nYou can run it at any time.";
            }
        }
        catch (Exception ex)
        {
            IsInstallingUpdate = false;
            UpdateStatus = $"Download error: {ex.Message}";
        }
    }
}

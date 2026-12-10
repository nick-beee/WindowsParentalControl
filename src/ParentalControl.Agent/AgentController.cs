using System.Drawing;
using System.Text.Json;
using System.Windows.Threading;
using ParentalControl.Domain.Messages;
using ParentalControl.Domain.Notices;
using ParentalControl.Domain.Requests;
using ParentalControl.Domain.Sessions;

namespace ParentalControl.Agent;

public sealed record ActivePromptDto(
    int id,
    string message,
    string urgency,
    int targetDisplay,
    int timeoutSeconds,
    List<string>? options);

public sealed record AgentStatusResponse(
    string? username,
    bool isRestricted,
    int remainingSeconds,
    string? curfew,
    bool isLocked,
    bool captureRequested = false,
    int watchIntervalSeconds = 0,
    bool isCurfewClamped = false,
    int? lastDeclinedId = null,
    string? lastDeclinedReason = null,
    DateTime? lastDeclinedTime = null,
    ActivePromptDto? activePrompt = null,
    string? language = null,
    List<AgentAppDto>? suspendedApps = null,
    List<AgentAppDto>? pendingApps = null,
    string? lockReason = null,
    List<AgentCategoryBreakDto>? categoryBreaks = null,
    List<AgentNoticeDto>? notices = null,
    int? breakInSeconds = null); // the Break Countdown (widget-break-countdown, design D1); missing from an older service

/// <summary>An open Child Notice of the session in the status answer (child-overlay-notices, design D3).</summary>
public sealed record AgentNoticeDto(long id, string? kind, string? title, string? text, int holdSeconds, DateTime createdUtc);

/// <summary>A running Category Break in the status answer (category-breaks, design D7). The service formats the end time.</summary>
public sealed record AgentCategoryBreakDto(string? category, DateTime endsUtc, string? endsLocal);

/// <summary>The answer of the service to a <c>status</c> request on the Agent Channel.</summary>
public sealed record AgentStatusAnswer(long id, string? type, bool ok, AgentStatusResponse? status);

/// <summary>The answer of the service to a <c>requestToken</c> request (request-identity-from-launch, design D4).</summary>
public sealed record AgentRequestTokenAnswer(long id, string? type, bool ok, string? token);

internal sealed class AgentController : IDisposable
{
    private readonly System.Windows.Application _app;
    private readonly System.Windows.Forms.NotifyIcon _notifyIcon;
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan CaptureTimeout = TimeSpan.FromSeconds(10);
    // The mute of the Suspended Apps: at each change of the set, and else every 20 seconds (as the old activity timer).
    private static readonly TimeSpan MuteInterval = TimeSpan.FromSeconds(20);

    private readonly DispatcherTimer _statusTimer;
    private readonly AgentChannelClient _channel;
    private long _lastMuteMs = long.MinValue;
    private string _lastMuteKey = "";
    private readonly WidgetWindow _widgetWindow;
    private DispatcherTimer? _watchTimer;
    private int _currentWatchInterval;
    private bool _disposed;
    private int? _lastShownDeclinedId;
    private int? _lastHandledPromptId;
    private PromptDialogWindow? _activePromptDialog;
    // The Language Preset of the texts. "de" until the first status poll gives the preset of the service.
    private string _language = LanguagePreset.Default;
    private TextSet _texts = AgentTexts.For(LanguagePreset.Default);
    private readonly SessionEndWatcher _sessionEndWatcher;
    // The Suspended Apps of the last status poll, for the resume at the end of the session. Read on the UI thread.
    private IReadOnlyList<AgentAppDto> _suspendedApps = [];
    // isRestricted of the last status that the agent received; null before the first status (request-window, design D6).
    private bool? _isRestricted;
    private System.Windows.Forms.ToolStripMenuItem? _requestItem;
    private RequestWindow? _requestWindow;

    // The Child Notices (child-overlay-notices, design D5, D6, D10). Used only on the UI thread.
    private static readonly TimeSpan NoticeTickInterval = TimeSpan.FromMilliseconds(250);
    private readonly NoticeDisplayQueue _notices = new();
    private readonly DispatcherTimer _noticeTimer;
    private NoticeOverlayWindow? _noticeOverlay;
    private ChildNotice? _shownNotice;
    private long _lastTopmostMs;
    // The lock from the session switch event and from the last status answer: either one pauses the queue.
    private bool _sessionLocked;
    private bool _statusLocked;

    public AgentController(System.Windows.Application app, AgentChannelClient channel)
    {
        _app = app;
        _channel = channel;
        _widgetWindow = new WidgetWindow();
        _widgetWindow.RequestClicked += OpenRequestWindow;
        _sessionEndWatcher = new SessionEndWatcher(() => _suspendedApps, channel);

        _notifyIcon = new System.Windows.Forms.NotifyIcon
        {
            Icon = SystemIcons.Shield,
            Visible = true,
            Text = "Parental Control Agent"
        };

        BuildContextMenu();

        // 1. Status Polling Timer (every 5 seconds)
        _statusTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(5)
        };
        _statusTimer.Tick += async (s, e) => await PollStatusAsync();
        _statusTimer.Start();

        _noticeTimer = new DispatcherTimer { Interval = NoticeTickInterval };
        _noticeTimer.Tick += (s, e) => UpdateNoticeOverlay();
        Microsoft.Win32.SystemEvents.SessionSwitch += OnSessionSwitch;
        // The agent samples no Foreground Window: the Session Probe of the service does (design D1, D10).

        // Initial immediate poll
        _ = PollStatusAsync();
    }

    private void BuildContextMenu()
    {
        var menu = new System.Windows.Forms.ContextMenuStrip();

        var titleItem = new System.Windows.Forms.ToolStripMenuItem(_texts.Format("tray_user", ("username", Environment.UserName)))
        {
            Enabled = false
        };
        menu.Items.Add(titleItem);

        var toggleWidgetItem = new System.Windows.Forms.ToolStripMenuItem(_texts["tray_toggle_widget"], null, (s, e) =>
        {
            if (_widgetWindow.Visibility == System.Windows.Visibility.Visible)
            {
                _widgetWindow.Hide();
            }
            else
            {
                // The widget never takes the activation (design D5, B6).
                _widgetWindow.Show();
            }
        });
        menu.Items.Add(toggleWidgetItem);
        var settingsItem = new System.Windows.Forms.ToolStripMenuItem(_texts["tray_fullscreen_settings"], null, (s, e) =>
        {
            _widgetWindow.Dispatcher.Invoke(() => _widgetWindow.OpenSettings());
        });
        menu.Items.Add(settingsItem);

        var requestItem = new System.Windows.Forms.ToolStripMenuItem(_texts["tray_request"], null, (s, e) =>
        {
            _app.Dispatcher.Invoke(OpenRequestWindow);
        })
        {
            // request-window: only while the last status says that the user is a Restricted User.
            Visible = _isRestricted == true
        };
        menu.Items.Add(requestItem);
        _requestItem = requestItem;

        var oldMenu = _notifyIcon.ContextMenuStrip;
        _notifyIcon.ContextMenuStrip = menu;
        oldMenu?.Dispose();
    }

    private async Task PollStatusAsync()
    {
        try
        {
            // The highest Child Notice that the agent took: the service then drops it and sends no message box.
            var noticeAck = _notices.LastTaken;
            var answer = await _channel.RequestAsync(id => new { type = "status", id, noticeAck }, RequestTimeout);
            if (answer is null) return;
            var status = JsonSerializer.Deserialize<AgentStatusAnswer>(answer.Json, JsonSerializerOptions.Web)?.status;
            if (status == null) return;

            ApplyLanguage(status.language);
            ApplyRestricted(status.isRestricted);
            _app.Dispatcher.Invoke(() => TakeNotices(status.notices, status.isLocked));

            // Check for interactive prompt from parent/admin (all accounts)
            if (status.activePrompt != null && status.activePrompt.id != _lastHandledPromptId)
            {
                _lastHandledPromptId = status.activePrompt.id;
                var prompt = status.activePrompt;

                _app.Dispatcher.Invoke(() =>
                {
                    _activePromptDialog?.Close();
                    _activePromptDialog = new PromptDialogWindow(
                        prompt.id,
                        prompt.message,
                        prompt.urgency,
                        prompt.targetDisplay,
                        prompt.timeoutSeconds,
                        prompt.options,
                        _texts,
                        async (resp, reason, elapsed) =>
                        {
                            try
                            {
                                await _channel.RequestAsync(id => new
                                {
                                    type = "promptAnswer",
                                    id,
                                    promptId = prompt.id,
                                    response = resp,
                                    reason,
                                    turnaroundSeconds = elapsed
                                }, RequestTimeout);
                            }
                            catch { }
                        });
                    _activePromptDialog.Show();
                });
            }

            _suspendedApps = status.suspendedApps ?? [];
            await MuteSuspendedAppsAsync(_suspendedApps);
            var pendingApps = status.pendingApps ?? [];
            if (pendingApps.Count > 0)
            {
                // Minimize the windows of a Pending Suspension while the process still runs. The service suspends it anyway.
                await Task.Run(() => WindowMinimizer.Minimize(pendingApps));
            }

            if (!status.isRestricted)
            {
                if (_widgetWindow.Visibility == System.Windows.Visibility.Visible)
                {
                    _widgetWindow.Hide();
                }
                _notifyIcon.Text = _texts["tray_unrestricted"];
                return;
            }

            // User is restricted: show widget if not shown
            if (_widgetWindow.Visibility != System.Windows.Visibility.Visible)
            {
                _widgetWindow.Show();
            }

            _widgetWindow.UpdateData(
                status.remainingSeconds,
                status.curfew ?? _texts["widget_curfew_empty"],
                LockReasons.FromWire(status.isLocked, status.lockReason),
                status.username ?? Environment.UserName,
                status.isCurfewClamped,
                status.breakInSeconds);

            var breakLines = AgentTexts.CategoryBreakLines(_texts,
                (status.categoryBreaks ?? []).Select(b => (b.category, b.endsLocal)));
            _widgetWindow.UpdateCategoryBreaks(breakLines);

            if (status.lastDeclinedId != null && status.lastDeclinedId != _lastShownDeclinedId)
            {
                _lastShownDeclinedId = status.lastDeclinedId;
                _widgetWindow.ShowDeclineToast(
                    status.lastDeclinedReason ?? _texts["widget_declined_default"],
                    status.lastDeclinedTime ?? DateTime.Now);
            }

            // Update NotifyIcon tooltip
            string tooltip;
            if (status.isLocked)
            {
                tooltip = _texts[LockReasons.TrayTextKey(LockReasons.FromWire(true, status.lockReason))];
            }
            else
            {
                tooltip = AgentTexts.RemainingTooltip(_texts, status.remainingSeconds);
            }

            tooltip = AgentTexts.TrayTooltip(tooltip, breakLines);
            _notifyIcon.Text = tooltip;
            // Check for capture command from service
            if (status.captureRequested)
            {
                _ = CaptureAndUploadAsync("MANUAL");
            }

            // Manage Watch Mode timer
            if (status.watchIntervalSeconds > 0)
            {
                if (_watchTimer == null || _currentWatchInterval != status.watchIntervalSeconds)
                {
                    _watchTimer?.Stop();
                    _currentWatchInterval = status.watchIntervalSeconds;
                    _watchTimer = new DispatcherTimer
                    {
                        Interval = TimeSpan.FromSeconds(_currentWatchInterval)
                    };
                    _watchTimer.Tick += async (s, e) => await CaptureAndUploadAsync("WATCH");
                    _watchTimer.Start();
                }
            }
            else if (_watchTimer != null)
            {
                _watchTimer.Stop();
                _watchTimer = null;
                _currentWatchInterval = 0;
            }
        }
        catch
        {
            // If service temporarily down or restarting, do not crash or block
        }
    }

    /// <summary>
    /// Mutes the audio of the Suspended Apps and restores the audio of a process that is not suspended any more
    /// (only the child's own processes). It runs at each change of the set, and else every 20 seconds.
    /// </summary>
    private async Task MuteSuspendedAppsAsync(IReadOnlyList<AgentAppDto> apps)
    {
        var pids = apps.Select(a => a.pid).Distinct().OrderBy(p => p).ToArray();
        var key = string.Join(",", pids);
        var now = Environment.TickCount64;
        if (key == _lastMuteKey && now - _lastMuteMs < MuteInterval.TotalMilliseconds) return;
        _lastMuteKey = key;
        _lastMuteMs = now;
        await Task.Run(() => SuspendedAppMuter.Apply(pids));
    }

    /// <summary>
    /// Opens the Request Window, or brings the open one to the front (request-window). Only for a Restricted User
    /// according to the last status. The agent never starts a browser for the request page.
    /// </summary>
    private void OpenRequestWindow()
    {
        if (_isRestricted != true) return;
        if (_requestWindow is { } open)
        {
            if (open.WindowState == System.Windows.WindowState.Minimized)
                open.WindowState = System.Windows.WindowState.Normal;
            open.Activate();
            return;
        }

        var window = new RequestWindow(_texts, FetchRequestTokenAsync);
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_requestWindow, window)) _requestWindow = null;
        };
        _requestWindow = window;
        window.Show();
        window.Activate();
    }

    /// <summary>
    /// A new Request Token for one open of the Request Window (request-identity-from-launch, design D7), or null for a
    /// timeout, a dropped request, a refusal or a token of the wrong form. The service takes the user from the launch
    /// record of this channel.
    /// </summary>
    private async Task<string?> FetchRequestTokenAsync()
    {
        try
        {
            var answer = await _channel.RequestAsync(id => new { type = "requestToken", id }, RequestTimeout);
            if (answer is null) return null;
            var token = JsonSerializer.Deserialize<AgentRequestTokenAnswer>(answer.Json, JsonSerializerOptions.Web);
            return token is { ok: true } && RequestTokenStore.IsWellFormed(token.token) ? token.token : null;
        }
        catch (Exception ex)
        {
            AgentLog.Logger.Warning(ex, "Request Window: the Request Token request failed");
            return null;
        }
    }

    /// <summary>Keeps the request item and the Request Window in line with the last status (request-window, design D6).</summary>
    private void ApplyRestricted(bool isRestricted)
    {
        _isRestricted = isRestricted;
        if (_requestItem is { } item) item.Visible = isRestricted;
        if (!isRestricted) _requestWindow?.Close();
    }

    /// <summary>Uses the texts of the Language Preset of the service. A missing preset (an earlier service) gives "de".</summary>
    private void ApplyLanguage(string? language)
    {
        var preset = LanguagePreset.Normalize(language);
        if (preset == _language) return;
        _language = preset;
        _texts = AgentTexts.For(preset);
        _widgetWindow.ApplyTexts(_texts);
        _requestWindow?.ApplyTexts(_texts);
        BuildContextMenu();
    }

    private async Task CaptureAndUploadAsync(string trigger)
    {
        try
        {
            var bytes = ScreenCaptureHelper.CaptureScreenJpeg(1920, 70L, out var width, out var height);
            if (bytes == null || bytes.Length == 0) return;

            // The JSON frame, then the JPEG as a second frame (design D7). No user name: the service knows the user.
            await _channel.RequestAsync(id => new { type = "capture", id, trigger, width, height }, CaptureTimeout, bytes);
        }
        catch
        {
            // Silent capture failure; do not alert or disturb restricted user
        }
    }

    /// <summary>
    /// Takes the Child Notices of a status answer into the display queue (child-overlay-notices, design D5). During a
    /// lock the agent takes them too, so that the service sends no message box; the queue keeps only the information
    /// notices for the time after the unlock (design D10).
    /// </summary>
    private void TakeNotices(List<AgentNoticeDto>? notices, bool isLocked)
    {
        _statusLocked = isLocked;
        ApplyNoticeLock();
        var now = DateTime.UtcNow;
        foreach (var dto in notices ?? [])
        {
            _notices.Add(new ChildNotice(dto.id, 0, NoticeTiming.FromWire(dto.kind), dto.title ?? "", dto.text ?? "",
                dto.holdSeconds, DateTime.SpecifyKind(dto.createdUtc, DateTimeKind.Utc)), now);
        }
        StartNoticeTimer();
    }

    private void StartNoticeTimer()
    {
        if (_notices.IsEmpty || _notices.IsPaused) return;
        UpdateNoticeOverlay();
        if (!_notices.IsEmpty && !_noticeTimer.IsEnabled) _noticeTimer.Start();
    }

    /// <summary>
    /// A lock of the session hides the overlay, drops the warnings and keeps the information notices; the unlock shows
    /// them (design D10, issue #152).
    /// </summary>
    private void ApplyNoticeLock()
    {
        if (_sessionLocked || _statusLocked)
        {
            if (_notices.IsPaused) return;
            _notices.Pause();
            _shownNotice = null;
            _noticeTimer.Stop();
            _noticeOverlay?.Hide();
        }
        else if (_notices.IsPaused)
        {
            _notices.Resume(DateTime.UtcNow);
            StartNoticeTimer();
        }
    }

    /// <summary>Shows the current notice of the queue, or hides the overlay. Stops its timer when the queue is empty.</summary>
    private void UpdateNoticeOverlay()
    {
        try
        {
            var shown = _notices.Tick(DateTime.UtcNow);
            if (!ReferenceEquals(shown, _shownNotice))
            {
                _shownNotice = shown;
                if (shown is null)
                {
                    _noticeOverlay?.Hide();
                }
                else
                {
                    _noticeOverlay ??= new NoticeOverlayWindow(_widgetWindow.VisibleBounds);
                    var exclusive = _noticeOverlay.ShowNotice(shown);
                    _lastTopmostMs = Environment.TickCount64;
                    // The number and the kind, never the text (design D7).
                    AgentLog.Logger.Information("Child Notice {Id} ({Kind}) shown in the overlay{Exclusive}",
                        shown.Id, NoticeTiming.ToWire(shown.Kind), exclusive ? " during an exclusive fullscreen application" : "");
                }
            }
            else if (shown is not null && Environment.TickCount64 - _lastTopmostMs >= 1000)
            {
                // Above a game that makes its own window topmost (design D6).
                _lastTopmostMs = Environment.TickCount64;
                _noticeOverlay?.KeepOnTop();
            }

            if (_notices.IsEmpty) _noticeTimer.Stop();
        }
        catch (Exception ex)
        {
            AgentLog.Logger.Warning(ex, "Notice Overlay: the update failed");
            _noticeTimer.Stop();
        }
    }

    private void OnSessionSwitch(object? sender, Microsoft.Win32.SessionSwitchEventArgs e)
    {
        try
        {
            if (e.Reason == Microsoft.Win32.SessionSwitchReason.SessionLock)
            {
                _app.Dispatcher.BeginInvoke(() =>
                {
                    _sessionLocked = true;
                    ApplyNoticeLock();
                });
            }
            else if (e.Reason == Microsoft.Win32.SessionSwitchReason.SessionUnlock)
            {
                _app.Dispatcher.BeginInvoke(() =>
                {
                    _sessionLocked = false;
                    ApplyNoticeLock();
                });
            }
        }
        catch (Exception ex)
        {
            AgentLog.Logger.Warning(ex, "Notice Overlay: the session switch failed");
        }
    }

    /// <summary>Called after the WPF message loop ended because of a session end. See <see cref="SessionEndWatcher.WaitForQuery"/>.</summary>
    public void WaitForSessionEndQuery(TimeSpan timeout, long sessionEndingMs) => _sessionEndWatcher.WaitForQuery(timeout, sessionEndingMs);

    /// <summary>Tells if the hidden window already got the query of the end of the session that WPF reported.</summary>
    public bool IsSessionEndQueryHandled(long sessionEndingMs) => _sessionEndWatcher.IsQueryOfThisEnd(sessionEndingMs);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _statusTimer?.Stop();
        _watchTimer?.Stop();
        _noticeTimer.Stop();
        Microsoft.Win32.SystemEvents.SessionSwitch -= OnSessionSwitch;
        try
        {
            _noticeOverlay?.Close();
        }
        catch { }
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _sessionEndWatcher.Dispose();
        try
        {
            _requestWindow?.Close();
        }
        catch { }
        try
        {
            _widgetWindow?.Close();
        }
        catch { }
    }
}

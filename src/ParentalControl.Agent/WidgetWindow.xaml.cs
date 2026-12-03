using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using ParentalControl.Domain.Messages;
using ParentalControl.Domain.Sessions;
using ParentalControl.Domain.Widget;
using MediaColor = System.Windows.Media.Color;
using WinFormsScreen = System.Windows.Forms.Screen;

namespace ParentalControl.Agent;

public partial class WidgetWindow : Window
{
    private readonly DispatcherTimer _secondTimer;
    private readonly DispatcherTimer _fullscreenCheckTimer;
    private readonly DispatcherTimer _toastTimer;
    private DispatcherTimer? _previewTimer;

    private int _remainingSeconds;
    private bool _isLocked;
    private LockReason _lockReason;
    private bool _isCurfewRestricted;
    private bool _isCollapsed;
    public bool IsCollapsed => _isCollapsed;

    private readonly FullscreenLayoutTracker _fullscreen = new();
    private WidgetSettings _settings;
    private TextSet _texts = AgentTexts.For(LanguagePreset.Default);
    private bool _isFullscreenActive;
    private bool _isPreviewActive;
    private double _savedUserLeft;
    private double _savedUserTop;
    private bool _savedUserCollapsed;
    private bool _isPulsing;

    public WidgetWindow()
    {
        InitializeComponent();

        _settings = WidgetSettings.Load();
        UserTitleText.Text = Environment.UserName;
        ApplyTexts(_texts);

        // Restore last dragged coordinates or default to top-right of primary work area
        if (_settings.LastUserX >= 0 && _settings.LastUserY >= 0)
        {
            Left = _settings.LastUserX;
            Top = _settings.LastUserY;
        }
        else
        {
            Left = Math.Max(20, SystemParameters.WorkArea.Right - 270);
            Top = 40;
        }
        _savedUserLeft = Left;
        _savedUserTop = Top;

        // 1-second countdown display timer
        _secondTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _secondTimer.Tick += (s, e) => TickSecond();
        _secondTimer.Start();

        // 2-second fullscreen check timer
        _fullscreenCheckTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _fullscreenCheckTimer.Tick += (s, e) => CheckFullscreen();
        _fullscreenCheckTimer.Start();

        // One check at the start: an agent start during a game shows the Fullscreen Layout at once
        // (widget-fullscreen-layout, design D7).
        CheckFullscreen();

        // Toast auto-dismiss timer (8 seconds)
        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        _toastTimer.Tick += (s, e) =>
        {
            _toastTimer.Stop();
            DeclineToastPanel.Visibility = Visibility.Collapsed;
        };
    }

    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_NOACTIVATE = 0x08000000;
    private const int WM_MOUSEACTIVATE = 0x0021;
    private const int MA_NOACTIVATE = 3;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtrW(IntPtr hwnd, int index);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtrW(IntPtr hwnd, int index, IntPtr value);

    private void Window_SourceInitialized(object? sender, EventArgs e)
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            var hwndSource = HwndSource.FromHwnd(hwnd);
            if (hwndSource?.CompositionTarget != null)
            {
                hwndSource.CompositionTarget.BackgroundColor = Colors.Transparent;
            }

            // The widget never becomes the Foreground Window by a click or a drag (session-probe-and-agent-channel,
            // design D5, B6): WS_EX_NOACTIVATE, and MA_NOACTIVATE for WM_MOUSEACTIVATE, which still passes the click to
            // the buttons. With the agent in front, the Session Probe would count the agent in Unknown.
            var style = GetWindowLongPtrW(hwnd, GWL_EXSTYLE).ToInt64();
            SetWindowLongPtrW(hwnd, GWL_EXSTYLE, new IntPtr(style | WS_EX_NOACTIVATE));
            hwndSource?.AddHook(NoActivateHook);
        }
        catch (Exception ex)
        {
            AgentLog.Logger.Warning(ex, "The widget could not be made non-activating");
        }
    }

    private static IntPtr NoActivateHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WM_MOUSEACTIVATE) return IntPtr.Zero;
        handled = true;
        return new IntPtr(MA_NOACTIVATE);
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed && !_isFullscreenActive && !_isPreviewActive)
        {
            DragMove();
            _savedUserLeft = Left;
            _savedUserTop = Top;
            _settings.LastUserX = Left;
            _settings.LastUserY = Top;
            _settings.Save();
        }
    }

    /// <summary>Sets each fixed text of the widget in the language of the Language Preset.</summary>
    public void ApplyTexts(TextSet texts)
    {
        Dispatcher.Invoke(() =>
        {
            _texts = texts;
            RemainingLabel.Text = texts["widget_remaining_label"];
            SettingsBtn.ToolTip = texts["widget_settings_tooltip"];
            CollapseBtn.ToolTip = texts["widget_collapse_tooltip"];
            ExpandBtn.ToolTip = texts["widget_expand_tooltip"];
            CurfewIcon.ToolTip = texts["widget_curfew_tooltip"];
            RequestBtn.Content = texts["widget_request_button"];
            DeclineTitleText.Text = texts["widget_declined_title"];
            if (_isLocked) CurfewText.Text = texts[LockReasons.WidgetTextKey(_lockReason)];
        });
    }

    /// <param name="lockReason">The Lock Reason of the status answer; <see cref="LockReason.None"/> if the session is not locked.</param>
    public void UpdateData(int remainingSec, string curfew, LockReason lockReason, string username, bool isCurfewClamped = false)
    {
        Dispatcher.Invoke(() =>
        {
            _remainingSeconds = remainingSec;
            _lockReason = lockReason;
            _isLocked = lockReason != LockReason.None;
            _isCurfewRestricted = isCurfewClamped;
            UserTitleText.Text = !string.IsNullOrWhiteSpace(username) ? username : Environment.UserName;

            if (_isLocked)
            {
                CurfewText.Text = _texts[LockReasons.WidgetTextKey(_lockReason)];
                CurfewIcon.Visibility = Visibility.Collapsed;
            }
            else
            {
                CurfewText.Text = !string.IsNullOrWhiteSpace(curfew) ? curfew : _texts["widget_curfew_empty"];
                CurfewIcon.Visibility = _isCurfewRestricted ? Visibility.Visible : Visibility.Collapsed;
            }

            UpdateDisplay();
        });
    }

    /// <summary>Shows one line per running Category Break, or hides the lines (category-breaks, design D7).</summary>
    public void UpdateCategoryBreaks(IReadOnlyList<string> lines)
    {
        Dispatcher.Invoke(() =>
        {
            CategoryBreakText.Text = string.Join("\n", lines);
            CategoryBreakText.Visibility = lines.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        });
    }

    public void ShowDeclineToast(string reason, DateTime time)
    {
        Dispatcher.Invoke(() =>
        {
            DeclineReasonText.Text = !string.IsNullOrWhiteSpace(reason) ? reason : _texts["widget_declined_default"];
            DeclineTimeText.Text = $"{time:HH:mm:ss}";
            DeclineToastPanel.Visibility = Visibility.Visible;
            _toastTimer.Stop();
            _toastTimer.Start();
        });
    }

    private void CloseToast_Click(object sender, RoutedEventArgs e)
    {
        _toastTimer.Stop();
        DeclineToastPanel.Visibility = Visibility.Collapsed;
    }

    private void TickSecond()
    {
        if (!_isLocked && _remainingSeconds > 0)
        {
            _remainingSeconds--;
        }
        UpdateDisplay();
    }

    private void UpdateDisplay()
    {
        var formatted = FormatTime(_remainingSeconds);
        CountdownText.Text = formatted;
        MiniCountdownText.Text = formatted;

        if (_isLocked)
        {
            var pauseBrush = new SolidColorBrush(MediaColor.FromRgb(0xf5, 0x9e, 0x0b));
            CountdownText.Foreground = pauseBrush;
            MiniCountdownText.Foreground = pauseBrush;
            StopPulsing();
            return;
        }

        // Visual Urgency States & Colors
        SolidColorBrush borderBrush;
        SolidColorBrush textBrush;

        if (_remainingSeconds <= 60)
        {
            // <= 1m: Critical Pulsing Red
            borderBrush = new SolidColorBrush(MediaColor.FromRgb(0xef, 0x44, 0x44));
            textBrush = borderBrush;
            StartPulsing();
        }
        else if (_remainingSeconds <= 300)
        {
            // <= 5m: Red Border
            borderBrush = new SolidColorBrush(MediaColor.FromRgb(0xef, 0x44, 0x44));
            textBrush = borderBrush;
            StopPulsing();
        }
        else if (_remainingSeconds <= 900)
        {
            // <= 15m: Amber Border
            borderBrush = new SolidColorBrush(MediaColor.FromRgb(0xf5, 0x9e, 0x0b));
            textBrush = borderBrush;
            StopPulsing();
        }
        else
        {
            // Normal: Calm Blue Border
            borderBrush = new SolidColorBrush(MediaColor.FromRgb(0x25, 0x63, 0xeb));
            textBrush = new SolidColorBrush(MediaColor.FromRgb(0x38, 0xbd, 0xf8));
            StopPulsing();
        }

        ExpandedPanel.BorderBrush = borderBrush;
        CollapsedPanel.BorderBrush = borderBrush;
        CountdownText.Foreground = textBrush;
        MiniCountdownText.Foreground = textBrush;
    }

    private void StartPulsing()
    {
        if (_isPulsing) return;
        _isPulsing = true;
        if (Resources["PulsingStoryboard"] is Storyboard sb)
        {
            sb.Begin(this, true);
        }
    }

    private void StopPulsing()
    {
        if (!_isPulsing) return;
        _isPulsing = false;
        if (Resources["PulsingStoryboard"] is Storyboard sb)
        {
            sb.Stop(this);
        }
        ExpandedPanel.Opacity = _isFullscreenActive || _isPreviewActive ? _settings.FullscreenOpacity : 1.0;
        CollapsedPanel.Opacity = _isFullscreenActive || _isPreviewActive ? _settings.FullscreenOpacity : 1.0;
    }

    /// <summary>
    /// One check of the Fullscreen Layout (widget-fullscreen-layout). The tracker decides; this method reads the windows,
    /// applies the step and writes one log line for each change. A check without a change writes no line.
    /// </summary>
    private void CheckFullscreen()
    {
        var foreground = FullscreenDetector.ReadForeground();
        TrackedWindowView? tracked = _fullscreen.IsActive ? FullscreenDetector.ReadTracked(_fullscreen.TrackedHandle) : null;
        var decision = _fullscreen.Update(foreground, tracked, Environment.TickCount64);
        if (decision.Step == FullscreenStep.None) return;

        LogFullscreenStep(decision, foreground);
        switch (decision.Step)
        {
            case FullscreenStep.Enter:
                _isFullscreenActive = true;
                // During a preview, the preview saved the user layout and its end applies the Fullscreen Layout.
                if (!_isPreviewActive)
                {
                    SaveUserLayout();
                    ApplyFullscreenLayout(_settings);
                }
                break;
            case FullscreenStep.Leave:
                _isFullscreenActive = false;
                if (!_isPreviewActive) RestoreUserLayout();
                break;
        }
    }

    /// <summary>
    /// Writes one Information line for a change of the Fullscreen Layout (design D6). The line has the class and the
    /// process name of the foreground window, never its title: a title can carry private data.
    /// </summary>
    private static void LogFullscreenStep(FullscreenDecision decision, ForegroundView foreground)
    {
        var windowClass = foreground.Handle == 0 ? "?" : FullscreenLayoutTracker.CleanForLog(foreground.ClassName);
        var process = FullscreenDetector.ProcessNameForLog(foreground.ProcessId);
        switch (decision.Step)
        {
            case FullscreenStep.Enter:
                AgentLog.Logger.Information(
                    "Widget enters the Fullscreen Layout: foreground class {WindowClass}, process {ProcessName}",
                    windowClass, process);
                break;
            case FullscreenStep.Retarget:
                AgentLog.Logger.Information(
                    "Widget keeps the Fullscreen Layout for a new Fullscreen Window: foreground class {WindowClass}, process {ProcessName}",
                    windowClass, process);
                break;
            case FullscreenStep.HoldStart:
                AgentLog.Logger.Information(
                    "Widget starts a Fullscreen Hold of at most {HoldSeconds} s: foreground class {WindowClass}, process {ProcessName}",
                    (int)FullscreenLayoutTracker.HoldLimit.TotalSeconds, windowClass, process);
                break;
            case FullscreenStep.Leave:
                AgentLog.Logger.Information(
                    "Widget leaves the Fullscreen Layout ({Reason}): foreground class {WindowClass}, process {ProcessName}",
                    FullscreenLayoutTracker.ReasonText(decision.Reason), windowClass, process);
                break;
        }
    }

    private void SaveUserLayout()
    {
        _savedUserLeft = Left;
        _savedUserTop = Top;
        _savedUserCollapsed = _isCollapsed;
    }

    private void ApplyFullscreenLayout(WidgetSettings settings)
    {
        var screens = WinFormsScreen.AllScreens;

        if (screens.Length > 1)
        {
            // Multi-Monitor Setup: Relocate to secondary display
            var targetIdx = Math.Min(settings.TargetMonitorIndex, screens.Length - 1);
            if (targetIdx == 0 && screens.Length > 1) targetIdx = 1; // Default to secondary if monitor 0 selected

            var targetScreen = screens[targetIdx];
            PositionAtCorner(targetScreen.WorkingArea, settings.CornerDock);
            Opacity = settings.FullscreenOpacity;
        }
        else
        {
            // Single-Monitor Setup
            if (settings.AutoCollapseSingleScreen && !_isCollapsed)
            {
                SetCollapsedState(true);
            }
            var primary = WinFormsScreen.PrimaryScreen ?? screens[0];
            PositionAtCorner(primary.WorkingArea, settings.CornerDock);
            Opacity = settings.FullscreenOpacity;
        }
    }

    private void PositionAtCorner(System.Drawing.Rectangle workArea, CornerPreset corner)
    {
        const int margin = 16;
        var w = _isCollapsed ? 145 : 240;
        var h = _isCollapsed ? 36 : 192;

        switch (corner)
        {
            case CornerPreset.TopRight:
                Left = workArea.Right - w - margin;
                Top = workArea.Top + margin;
                break;
            case CornerPreset.TopLeft:
                Left = workArea.Left + margin;
                Top = workArea.Top + margin;
                break;
            case CornerPreset.BottomRight:
                Left = workArea.Right - w - margin;
                Top = workArea.Bottom - h - margin;
                break;
            case CornerPreset.BottomLeft:
                Left = workArea.Left + margin;
                Top = workArea.Bottom - h - margin;
                break;
        }
    }

    private void RestoreUserLayout()
    {
        Opacity = 1.0;
        Left = _savedUserLeft;
        Top = _savedUserTop;
        if (_isCollapsed != _savedUserCollapsed)
        {
            SetCollapsedState(_savedUserCollapsed);
        }
    }

    public void TriggerPreview(WidgetSettings previewSettings)
    {
        // Save the user layout only if the widget shows it now. During the Fullscreen Layout or another preview, the
        // widget is in a corner, and the saved user layout is already correct (design D7).
        if (!_isFullscreenActive && !_isPreviewActive) SaveUserLayout();
        _isPreviewActive = true;
        _previewTimer?.Stop();

        ApplyFullscreenLayout(previewSettings);

        _previewTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        _previewTimer.Tick += (s, e) =>
        {
            _previewTimer.Stop();
            _previewTimer = null;
            _isPreviewActive = false;
            // The checks ran during the preview. Return to the layout that they decided.
            if (_isFullscreenActive) ApplyFullscreenLayout(_settings);
            else RestoreUserLayout();
        };
        _previewTimer.Start();
    }

    private void SetCollapsedState(bool collapse)
    {
        _isCollapsed = collapse;
        if (collapse)
        {
            ExpandedPanel.Visibility = Visibility.Collapsed;
            CollapsedPanel.Visibility = Visibility.Visible;
            Width = 145;
            Height = 36;
        }
        else
        {
            CollapsedPanel.Visibility = Visibility.Collapsed;
            ExpandedPanel.Visibility = Visibility.Visible;
            Width = 240;
            Height = 192;
        }
    }

    private static string FormatTime(int totalSec)
    {
        if (totalSec <= 0) return "00:00";
        var hours = totalSec / 3600;
        var minutes = (totalSec % 3600) / 60;
        var seconds = totalSec % 60;

        if (hours > 0)
        {
            return $"{hours}:{minutes:D2}:{seconds:D2}";
        }
        return $"{minutes:D2}:{seconds:D2}";
    }

    private void CollapseBtn_Click(object sender, RoutedEventArgs e)
    {
        SetCollapsedState(true);
    }

    private void ExpandBtn_Click(object sender, RoutedEventArgs e)
    {
        SetCollapsedState(false);
    }

    private void SettingsBtn_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new FullscreenSettingsWindow(
            _settings,
            _texts,
            onSave: newSettings =>
            {
                _settings = newSettings;
                if (_isFullscreenActive) ApplyFullscreenLayout(_settings);
            },
            onPreview: previewSettings =>
            {
                TriggerPreview(previewSettings);
            });
        dlg.Owner = this;
        dlg.ShowDialog();
    }

    public void OpenSettings()
    {
        SettingsBtn_Click(this, new RoutedEventArgs());
    }

    /// <summary>The request button: the controller opens the Request Window (request-window). The agent starts no browser.</summary>
    public event Action? RequestClicked;

    private void RequestBtn_Click(object sender, RoutedEventArgs e) => RequestClicked?.Invoke();

    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = true;
        CollapseBtn_Click(this, new RoutedEventArgs());
    }
}

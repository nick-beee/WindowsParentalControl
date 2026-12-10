using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Documents;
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
    // The Break Countdown of the last status answer, counted down each second (widget-break-countdown, design D4).
    private int? _breakInSeconds;
    // The Break Countdown parts on the screen: the Runs change only when the parts change (widget-minutes-only, design D3).
    private BreakInParts? _shownBreakParts;
    // The size of the number of the Break Countdown; the words keep the size of their TextBlock (design D3).
    private const double BreakNumberFontSize = 18;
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
    // The child dragged the widget during the Fullscreen Layout: it stays there until the layout ends (design D7).
    private bool _movedInFullscreen;
    // No saved position: the first size change puts the widget at the top right of the primary work area (design D5).
    private bool _needsDefaultPlacement;
    private IntPtr _hwnd;

    /// <summary>The margin of each card for its shadow, in DIP (WidgetWindow.xaml).</summary>
    private const double CardMargin = 10;
    /// <summary>The distance of the visible card from the edge of the work area in a corner, in DIP.</summary>
    private const double CornerGap = 16;

    public WidgetWindow()
    {
        InitializeComponent();

        _settings = WidgetSettings.Load();
        UserTitleText.Text = Environment.UserName;
        ApplyTexts(_texts);

        // The last form of the child; the Compact Counter at the first start (widget-break-countdown, design D5).
        SetCollapsedState(_settings.UserCollapsed);

        // The last dragged position, or the top right of the work area of the primary monitor.
        if (_settings.HasPosition)
        {
            Left = _settings.LastUserX;
            Top = _settings.LastUserY;
        }
        else
        {
            // The window has no size before its first layout (VM 103): the first size change puts it at the top right.
            _needsDefaultPlacement = true;
            var area = SystemParameters.WorkArea;
            Left = area.Right - CollapsedPanel.Width - CardMargin - CornerGap;
            Top = area.Top - CardMargin + CornerGap;
        }
        _savedUserLeft = Left;
        _savedUserTop = Top;
        _savedUserCollapsed = _isCollapsed;

        SizeChanged += (s, e) => OnWidgetSizeChanged();
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (s, e) =>
            // Only the live position: a game in exclusive fullscreen changes the resolution for a short time, often
            // before the fullscreen check sees the game. The user layout is checked again when it comes back.
            Dispatcher.BeginInvoke(() => KeepInsideWorkArea(saveUserLayout: false));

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
    private const long WS_EX_TOOLWINDOW = 0x00000080;
    private const int WM_MOUSEACTIVATE = 0x0021;
    private const int MA_NOACTIVATE = 3;
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOACTIVATE = 0x0010;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtrW(IntPtr hwnd, int index);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtrW(IntPtr hwnd, int index, IntPtr value);

    private void Window_SourceInitialized(object? sender, EventArgs e)
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            _hwnd = hwnd;
            var hwndSource = HwndSource.FromHwnd(hwnd);
            if (hwndSource?.CompositionTarget != null)
            {
                hwndSource.CompositionTarget.BackgroundColor = Colors.Transparent;
            }

            // The widget never becomes the Foreground Window by a click or a drag (session-probe-and-agent-channel,
            // design D5, B6): WS_EX_NOACTIVATE, and MA_NOACTIVATE for WM_MOUSEACTIVATE, which still passes the click to
            // the buttons. With the agent in front, the Session Probe would count the agent in Unknown.
            // WS_EX_TOOLWINDOW keeps it out of Alt+Tab. No WS_EX_TRANSPARENT: the child drags the widget and clicks its
            // buttons (widget-break-countdown, design D9).
            var style = GetWindowLongPtrW(hwnd, GWL_EXSTYLE).ToInt64();
            SetWindowLongPtrW(hwnd, GWL_EXSTYLE, new IntPtr(style | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW));
            hwndSource?.AddHook(NoActivateHook);
        }
        catch (Exception ex)
        {
            AgentLog.Logger.Warning(ex, "The widget could not be made non-activating");
        }

        // A saved position of another resolution or of a removed monitor (design D8).
        if (!_isFullscreenActive) KeepInsideWorkArea(saveUserLayout: true);
    }

    /// <summary>Puts the widget above each other topmost window again, without an activation (design D9).</summary>
    private void KeepOnTop()
    {
        if (_hwnd == IntPtr.Zero || !IsVisible) return;
        SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOACTIVATE | SWP_NOMOVE | SWP_NOSIZE);
    }

    /// <summary>The size of the window with its content now, also before the first show.</summary>
    private System.Windows.Size MeasuredSize()
    {
        if (IsVisible)
        {
            UpdateLayout();
            if (ActualWidth > 0) return new System.Windows.Size(ActualWidth, ActualHeight);
        }
        Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        return DesiredSize;
    }

    /// <summary>The DPI scale of the widget: the work areas of Windows Forms are in pixels, the window in DIP.</summary>
    private (double X, double Y) DpiScale()
    {
        try
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            return (dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1, dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1);
        }
        catch
        {
            return (1, 1);
        }
    }

    private ScreenRect ToDip(System.Drawing.Rectangle pixels)
    {
        var (x, y) = DpiScale();
        return new ScreenRect(pixels.Left / x, pixels.Top / y, pixels.Width / x, pixels.Height / y);
    }

    /// <summary>
    /// The visible card of the widget in DIP (without the shadow margin), or null if the widget is hidden. The Notice
    /// Overlay uses it so that it does not cover the widget (widget-break-countdown, design D10).
    /// </summary>
    public ScreenRect? VisibleBounds()
    {
        if (!IsVisible || ActualWidth <= 0) return null;
        return new ScreenRect(Left + CardMargin, Top + CardMargin,
            Math.Max(0, ActualWidth - 2 * CardMargin), Math.Max(0, ActualHeight - 2 * CardMargin));
    }

    /// <summary>
    /// Moves the widget into the work area of a monitor if it is not fully inside one (design D8). In the user layout,
    /// a moved position goes to widget.json if <paramref name="saveUserLayout"/> is true.
    /// </summary>
    private void KeepInsideWorkArea(bool saveUserLayout)
    {
        try
        {
            var size = MeasuredSize();
            var areas = WinFormsScreen.AllScreens.Select(screen => ToDip(screen.WorkingArea)).ToList();
            // The visible card must be inside; its shadow margin may be outside.
            var card = new ScreenRect(Left + CardMargin, Top + CardMargin,
                Math.Max(0, size.Width - 2 * CardMargin), Math.Max(0, size.Height - 2 * CardMargin));
            var (left, top) = WidgetPlacement.KeepInside(card, areas);
            if (Math.Abs(left - card.Left) < 0.5 && Math.Abs(top - card.Top) < 0.5) return;

            Left = left - CardMargin;
            Top = top - CardMargin;
            AgentLog.Logger.Information("Widget moved into a work area of a monitor");
            if (saveUserLayout && !_isFullscreenActive && !_isPreviewActive)
            {
                _savedUserLeft = Left;
                _savedUserTop = Top;
                _settings.SetUserPosition(Left, Top);
                _settings.Save();
            }
        }
        catch (Exception ex)
        {
            AgentLog.Logger.Warning(ex, "Widget: the check of the work area failed");
        }
    }

    /// <summary>
    /// A new size (the form, the Break row, the decline toast): in the Fullscreen Layout the widget goes to its corner
    /// again, unless the child dragged it; else it stays inside a work area.
    /// </summary>
    private void OnWidgetSizeChanged()
    {
        if (_needsDefaultPlacement && ActualWidth > 0)
        {
            _needsDefaultPlacement = false;
            var area = SystemParameters.WorkArea;
            _savedUserLeft = area.Right - ActualWidth + CardMargin - CornerGap;
            _savedUserTop = area.Top - CardMargin + CornerGap;
            if (!_isFullscreenActive && !_isPreviewActive)
            {
                Left = _savedUserLeft;
                Top = _savedUserTop;
                return;
            }
        }
        if (_isPreviewActive) return;
        // Only the place: a form that the child chose during the game stays.
        if (_isFullscreenActive && !_movedInFullscreen) PlaceInFullscreenCorner(_settings);
        else KeepInsideWorkArea(saveUserLayout: false);
    }

    private static IntPtr NoActivateHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WM_MOUSEACTIVATE) return IntPtr.Zero;
        handled = true;
        return new IntPtr(MA_NOACTIVATE);
    }

    /// <summary>
    /// A drag of the child in the user layout and in the Fullscreen Layout, not during a preview (design D7). The window
    /// keeps WS_EX_NOACTIVATE and MA_NOACTIVATE, so the move loop of Windows does not activate it. Only a drag in the
    /// user layout changes the saved position: the Fullscreen Layout returns to the user layout at its end.
    /// </summary>
    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed || _isPreviewActive) return;
        DragMove();
        if (_isFullscreenActive)
        {
            _movedInFullscreen = true;
            KeepInsideWorkArea(saveUserLayout: false);
            return;
        }

        KeepInsideWorkArea(saveUserLayout: false);
        _savedUserLeft = Left;
        _savedUserTop = Top;
        _settings.SetUserPosition(Left, Top);
        _settings.Save();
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
    /// <param name="breakInSeconds">The Break Countdown of the status answer; null hides it (widget-break-countdown).</param>
    public void UpdateData(int remainingSec, string curfew, LockReason lockReason, string username, bool isCurfewClamped = false,
        int? breakInSeconds = null)
    {
        Dispatcher.Invoke(() =>
        {
            _remainingSeconds = remainingSec;
            _breakInSeconds = breakInSeconds is { } b ? Math.Max(0, b) : null;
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
        // The service counts each unlocked minute as Continuous Use, so the Break Countdown runs as the remaining time.
        if (!_isLocked && _breakInSeconds > 0)
        {
            _breakInSeconds--;
        }
        UpdateDisplay();
    }

    private void UpdateDisplay()
    {
        // Whole minutes, rounded up: the text changes one time per minute (widget-minutes-only, design D1).
        var time = AgentTexts.WidgetTime(_texts, _remainingSeconds);
        if (CountdownText.Text != time) CountdownText.Text = time;
        var todayLeft = AgentTexts.TodayLeft(_texts, _remainingSeconds);
        if (MiniCountdownText.Text != todayLeft) MiniCountdownText.Text = todayLeft;
        UpdateBreakRows();

        if (_isLocked)
        {
            var pauseBrush = new SolidColorBrush(MediaColor.FromRgb(0xf5, 0x9e, 0x0b));
            CountdownText.Foreground = pauseBrush;
            MiniTimeIcon.Foreground = pauseBrush;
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
            borderBrush = new SolidColorBrush(MediaColor.FromRgb(0x38, 0xbd, 0xf8));
            textBrush = borderBrush;
            StopPulsing();
        }

        ExpandedPanel.BorderBrush = borderBrush;
        CollapsedPanel.BorderBrush = borderBrush;
        CountdownText.Foreground = textBrush;
        MiniTimeIcon.Foreground = textBrush;
    }

    /// <summary>
    /// The row of the Break Countdown in both forms (design D5, D6): hidden without a value and while the session is
    /// locked; amber in the last 5 minutes before the Break.
    /// </summary>
    private void UpdateBreakRows()
    {
        var visible = _breakInSeconds is not null && !_isLocked;
        var visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (MiniBreakRow.Visibility != visibility) MiniBreakRow.Visibility = visibility;
        if (BreakRow.Visibility != visibility) BreakRow.Visibility = visibility;
        if (!visible) return;

        var seconds = _breakInSeconds!.Value;
        var parts = AgentTexts.BreakInSplit(_texts, seconds);
        if (parts != _shownBreakParts)
        {
            _shownBreakParts = parts;
            ShowBreakParts(MiniBreakText, parts);
            ShowBreakParts(BreakText, parts);
        }
        var brush = seconds <= 300
            ? new SolidColorBrush(MediaColor.FromRgb(0xf5, 0x9e, 0x0b))
            : new SolidColorBrush(MediaColor.FromRgb(0xf8, 0xfa, 0xfc));
        MiniBreakIcon.Foreground = brush;
        MiniBreakText.Foreground = brush;
        BreakIcon.Foreground = brush;
        BreakText.Foreground = brush;
    }

    /// <summary>
    /// Shows the Break Countdown as Runs with a larger, bold number (widget-minutes-only, design D3). The Runs have no
    /// own colour, so the colour of the TextBlock (amber in the last 5 minutes) applies to all of them.
    /// </summary>
    private static void ShowBreakParts(System.Windows.Controls.TextBlock block, BreakInParts parts)
    {
        block.Inlines.Clear();
        block.Inlines.Add(new Run(parts.Before));
        if (parts.Number is null) return;
        block.Inlines.Add(new Run(parts.Number) { FontSize = BreakNumberFontSize, FontWeight = FontWeights.Bold });
        block.Inlines.Add(new Run(parts.After));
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
        // Above a game that makes its own window topmost, as the Notice Overlay (widget-break-countdown, design D9).
        KeepOnTop();
        if (decision.Step == FullscreenStep.None) return;

        LogFullscreenStep(decision, foreground);
        switch (decision.Step)
        {
            case FullscreenStep.Enter:
                _isFullscreenActive = true;
                _movedInFullscreen = false;
                // During a preview, the preview saved the user layout and its end applies the Fullscreen Layout.
                if (!_isPreviewActive)
                {
                    SaveUserLayout();
                    ApplyFullscreenLayout(_settings);
                }
                break;
            case FullscreenStep.Leave:
                _isFullscreenActive = false;
                _movedInFullscreen = false;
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
        // Single monitor: the Compact Counter, if the setting is on.
        if (WinFormsScreen.AllScreens.Length <= 1 && settings.AutoCollapseSingleScreen && !_isCollapsed)
        {
            SetCollapsedState(true);
        }
        PlaceInFullscreenCorner(settings);
        Opacity = settings.FullscreenOpacity;
    }

    /// <summary>The corner of the settings: on the target monitor with more than one monitor, else on the primary one.</summary>
    private void PlaceInFullscreenCorner(WidgetSettings settings)
    {
        var screens = WinFormsScreen.AllScreens;
        if (screens.Length > 1)
        {
            // Multi-Monitor Setup: Relocate to secondary display
            var targetIdx = Math.Min(settings.TargetMonitorIndex, screens.Length - 1);
            if (targetIdx == 0) targetIdx = 1; // Default to secondary if monitor 0 selected
            PositionAtCorner(screens[targetIdx].WorkingArea, settings.CornerDock);
        }
        else
        {
            var primary = WinFormsScreen.PrimaryScreen ?? screens[0];
            PositionAtCorner(primary.WorkingArea, settings.CornerDock);
        }
    }

    /// <summary>
    /// Puts the visible card into the corner of the work area, <see cref="CornerGap"/> from its edges. The size is the
    /// measured size of the form now (design D5); the work area of Windows Forms is in pixels, the window in DIP.
    /// </summary>
    private void PositionAtCorner(System.Drawing.Rectangle workAreaPixels, CornerPreset corner)
    {
        var area = ToDip(workAreaPixels);
        var size = MeasuredSize();
        var right = area.Right - size.Width + CardMargin - CornerGap;
        var left = area.Left - CardMargin + CornerGap;
        var top = area.Top - CardMargin + CornerGap;
        var bottom = area.Bottom - size.Height + CardMargin - CornerGap;

        switch (corner)
        {
            case CornerPreset.TopRight:
                Left = right;
                Top = top;
                break;
            case CornerPreset.TopLeft:
                Left = left;
                Top = top;
                break;
            case CornerPreset.BottomRight:
                Left = right;
                Top = bottom;
                break;
            case CornerPreset.BottomLeft:
                Left = left;
                Top = bottom;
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
        // A monitor removed or a resolution changed during the game or the preview (design D8).
        KeepInsideWorkArea(saveUserLayout: true);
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

    /// <summary>
    /// Shows the Compact Counter or the big form. The window takes the size of its content (SizeToContent), so no form
    /// is cut after a change (design D5).
    /// </summary>
    private void SetCollapsedState(bool collapse)
    {
        _isCollapsed = collapse;
        ExpandedPanel.Visibility = collapse ? Visibility.Collapsed : Visibility.Visible;
        CollapsedPanel.Visibility = collapse ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>A choice of the child: in the user layout, widget.json keeps it (design D5).</summary>
    private void ChooseForm(bool collapse)
    {
        // A card at the right edge of its work area keeps its right edge when the form changes its width.
        var keepRight = AtRightEdge();
        var oldRight = Left + ActualWidth;
        SetCollapsedState(collapse);
        if (keepRight)
        {
            UpdateLayout();
            Left = oldRight - ActualWidth;
        }
        if (_isFullscreenActive || _isPreviewActive) return;
        _savedUserCollapsed = collapse;
        _settings.UserCollapsed = collapse;
        _settings.Save();
    }

    /// <summary>True if the right edge of the card is at most <see cref="CornerGap"/> (plus 4) from the right edge of
    /// the work area of its monitor.</summary>
    private bool AtRightEdge()
    {
        if (!IsVisible || ActualWidth <= 0) return false;
        try
        {
            var cardRight = Left + ActualWidth - CardMargin;
            var area = ToDip(WinFormsScreen.FromHandle(_hwnd).WorkingArea);
            return area.Right - cardRight <= CornerGap + 4 && cardRight <= area.Right + 1;
        }
        catch
        {
            return false;
        }
    }

    private void CollapseBtn_Click(object sender, RoutedEventArgs e) => ChooseForm(true);

    private void ExpandBtn_Click(object sender, RoutedEventArgs e) => ChooseForm(false);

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
        // Not a choice of the child: widget.json keeps the last form that the child chose.
        SetCollapsedState(true);
    }
}

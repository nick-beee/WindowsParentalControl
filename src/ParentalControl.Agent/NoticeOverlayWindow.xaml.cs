using System.Media;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using ParentalControl.Domain.Notices;
using ParentalControl.Domain.Widget;
using WpfColor = System.Windows.Media.Color;
using WpfSize = System.Windows.Size;

namespace ParentalControl.Agent;

/// <summary>
/// The Notice Overlay (change <c>child-overlay-notices</c>, design D6, D7): a topmost window at the top center of the
/// monitor of the foreground window. It never takes the activation or the keyboard focus, lets each mouse click through,
/// and is not in the taskbar or in Alt+Tab. It shows the title and the text of a Child Notice as plain text.
/// </summary>
public partial class NoticeOverlayWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_NOACTIVATE = 0x08000000;
    private const long WS_EX_TRANSPARENT = 0x00000020;
    private const long WS_EX_TOOLWINDOW = 0x00000080;
    private const int WM_MOUSEACTIVATE = 0x0021;
    private const int MA_NOACTIVATE = 3;
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_SHOWWINDOW = 0x0040;
    private const uint MONITOR_DEFAULTTONEAREST = 2;
    private const int QUNS_RUNNING_D3D_FULL_SCREEN = 3;

    /// <summary>The distance of the overlay from the top edge of the monitor, in DIP.</summary>
    private const double TopMargin = 32;

    private IntPtr _hwnd;
    // The visible card of the widget, or null if it is hidden (widget-break-countdown, design D10).
    private readonly Func<ScreenRect?> _widgetBounds;

    public NoticeOverlayWindow(Func<ScreenRect?> widgetBounds)
    {
        _widgetBounds = widgetBounds;
        InitializeComponent();
        // Make the handle now: the extended styles are set before the first show (SourceInitialized).
        _hwnd = new WindowInteropHelper(this).EnsureHandle();
    }

    /// <summary>
    /// Shows the notice without an activation, plays the sound of its kind, and returns true if Windows reports an
    /// exclusive Direct3D fullscreen application (design D7).
    /// </summary>
    public bool ShowNotice(ChildNotice notice)
    {
        IconText.Text = notice.Kind switch
        {
            NoticeKind.Final => "⏰",
            NoticeKind.Warning => "⚠️",
            _ => "ℹ️",
        };
        var accent = notice.Kind switch
        {
            NoticeKind.Final => WpfColor.FromRgb(0xEF, 0x44, 0x44),
            NoticeKind.Warning => WpfColor.FromRgb(0xF5, 0x9E, 0x0B),
            _ => WpfColor.FromRgb(0x38, 0xBD, 0xF8),
        };
        Card.BorderBrush = new SolidColorBrush(accent);
        TitleText.Foreground = new SolidColorBrush(accent);
        // WPF draws an emoji as a plain glyph in the Foreground colour; without a colour it is black on the dark card.
        IconText.Foreground = new SolidColorBrush(accent);
        TitleText.Text = notice.Title;
        TitleText.Visibility = string.IsNullOrWhiteSpace(notice.Title) ? Visibility.Collapsed : Visibility.Visible;
        BodyText.Text = notice.Text;

        PlaceOnForegroundMonitor();
        if (!IsVisible) Show();
        // Place it again with the real width after the layout of the new text.
        UpdateLayout();
        PlaceOnForegroundMonitor();
        KeepOnTop();

        var exclusive = IsExclusiveFullscreen();
        if (notice.Kind != NoticeKind.Info || exclusive)
            PlaySound(notice.Kind);
        return exclusive;
    }

    /// <summary>Puts the overlay above each other topmost window again, without an activation.</summary>
    public void KeepOnTop()
    {
        if (_hwnd == IntPtr.Zero || !IsVisible) return;
        // The child can drag the widget during a notice: the overlay follows it (design D10).
        PlaceOnForegroundMonitor();
        SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOACTIVATE | SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW);
    }

    private void PlaceOnForegroundMonitor()
    {
        try
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            Measure(new WpfSize(double.PositiveInfinity, double.PositiveInfinity));
            var width = IsVisible && ActualWidth > 0 ? ActualWidth : DesiredSize.Width;

            var monitor = MonitorFromWindow(GetForegroundWindow(), MONITOR_DEFAULTTONEAREST);
            var info = new FullscreenDetector.MONITORINFO { cbSize = Marshal.SizeOf<FullscreenDetector.MONITORINFO>() };
            if (monitor == IntPtr.Zero || !GetMonitorInfoW(monitor, ref info))
            {
                var area = SystemParameters.WorkArea;
                Left = area.Left + Math.Max(0, (area.Width - width) / 2);
                Top = AwayFromWidget(Left, area.Top + TopMargin, width, new ScreenRect(area.Left, area.Top, area.Width, area.Height));
                return;
            }

            // rcMonitor, not rcWork: a fullscreen game covers the taskbar.
            var rect = info.rcMonitor;
            var left = rect.Left / dpi.DpiScaleX;
            var monitorWidth = (rect.Right - rect.Left) / dpi.DpiScaleX;
            Left = left + Math.Max(0, (monitorWidth - width) / 2);
            var monitorTop = rect.Top / dpi.DpiScaleY;
            var monitorRect = new ScreenRect(left, monitorTop, monitorWidth, (rect.Bottom - rect.Top) / dpi.DpiScaleY);
            Top = AwayFromWidget(Left, monitorTop + TopMargin, width, monitorRect);
        }
        catch (Exception ex)
        {
            AgentLog.Logger.Warning(ex, "Notice Overlay: the position failed");
        }
    }

    /// <summary>
    /// The top of the overlay: the normal top, or below (or above) the widget if the overlay would cover it
    /// (widget-break-countdown, design D10). The overlay card is inside a margin of 10 for its shadow.
    /// </summary>
    private double AwayFromWidget(double left, double top, double width, ScreenRect monitor)
    {
        const double shadowMargin = 10;
        var height = IsVisible && ActualHeight > 0 ? ActualHeight : DesiredSize.Height;
        var card = new ScreenRect(left + shadowMargin, top + shadowMargin,
            Math.Max(0, width - 2 * shadowMargin), Math.Max(0, height - 2 * shadowMargin));
        return WidgetPlacement.NoticeTop(card, _widgetBounds(), monitor) - shadowMargin;
    }

    private static bool IsExclusiveFullscreen()
    {
        try
        {
            return SHQueryUserNotificationState(out var state) == 0 && state == QUNS_RUNNING_D3D_FULL_SCREEN;
        }
        catch (Exception ex)
        {
            AgentLog.Logger.Warning(ex, "Notice Overlay: SHQueryUserNotificationState failed");
            return false;
        }
    }

    private static void PlaySound(NoticeKind kind)
    {
        try
        {
            if (kind == NoticeKind.Info) SystemSounds.Asterisk.Play();
            else SystemSounds.Exclamation.Play();
        }
        catch (Exception ex)
        {
            AgentLog.Logger.Warning(ex, "Notice Overlay: the sound failed");
        }
    }

    private void ApplyOverlayStyles()
    {
        try
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            var source = HwndSource.FromHwnd(_hwnd);
            if (source?.CompositionTarget != null)
                source.CompositionTarget.BackgroundColor = Colors.Transparent;

            // Never the Foreground Window (the Session Probe, session-probe-and-agent-channel D5), each click goes
            // through to the game, and no entry in Alt+Tab (child-overlay-notices, design D6).
            var style = GetWindowLongPtrW(_hwnd, GWL_EXSTYLE).ToInt64();
            SetWindowLongPtrW(_hwnd, GWL_EXSTYLE, new IntPtr(style | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW));
            source?.AddHook(NoActivateHook);
        }
        catch (Exception ex)
        {
            AgentLog.Logger.Warning(ex, "The Notice Overlay could not be made non-activating");
        }
    }

    private static IntPtr NoActivateHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WM_MOUSEACTIVATE) return IntPtr.Zero;
        handled = true;
        return new IntPtr(MA_NOACTIVATE);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ApplyOverlayStyles();
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtrW(IntPtr hwnd, int index);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtrW(IntPtr hwnd, int index, IntPtr value);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfoW(IntPtr monitor, ref FullscreenDetector.MONITORINFO info);

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int state);
}

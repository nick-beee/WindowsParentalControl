using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using ParentalControl.Domain.Widget;

namespace ParentalControl.Agent;

/// <summary>
/// The WinAPI probes of the widget during a fullscreen window (widget-fullscreen-layout, design D1, D5). The decision is
/// in <see cref="FullscreenLayoutTracker"/>. These probes never read a window title.
/// </summary>
public static class FullscreenDetector
{
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    public struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int GetClassNameW(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

    private const uint MONITOR_DEFAULTTONEAREST = 2;
    private const int DWMWA_CLOAKED = 14;

    /// <summary>Reads the foreground window: its handle, class, process id and whether it covers its monitor.</summary>
    public static ForegroundView ReadForeground()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return new ForegroundView(0, "", 0, false);

        var sbClass = new StringBuilder(256);
        GetClassNameW(hwnd, sbClass, sbClass.Capacity);
        GetWindowThreadProcessId(hwnd, out var pid);
        return new ForegroundView(hwnd.ToInt64(), sbClass.ToString(), (int)pid, CoversMonitor(hwnd));
    }

    /// <summary>Reads the state of the Fullscreen Window (design D1).</summary>
    public static TrackedWindowView ReadTracked(long handle)
    {
        var hwnd = new IntPtr(handle);
        if (handle == 0 || !IsWindow(hwnd)) return new TrackedWindowView(false, 0, false, false, false, false);

        GetWindowThreadProcessId(hwnd, out var pid);
        var cloaked = DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out var cloakedValue, sizeof(int)) == 0 && cloakedValue != 0;
        return new TrackedWindowView(
            Exists: true,
            ProcessId: (int)pid,
            Visible: IsWindowVisible(hwnd),
            Minimized: IsIconic(hwnd),
            Cloaked: cloaked,
            CoversMonitor: CoversMonitor(hwnd));
    }

    /// <summary>The process name of a window owner for a log line, or "?" if Windows does not give it.</summary>
    public static string ProcessNameForLog(int processId)
    {
        if (processId <= 0) return "?";
        try
        {
            using var process = Process.GetProcessById(processId);
            return FullscreenLayoutTracker.CleanForLog(process.ProcessName);
        }
        catch
        {
            // A protected or ended process: the log line gets "?".
            return "?";
        }
    }

    private static bool CoversMonitor(IntPtr hwnd)
    {
        if (!GetWindowRect(hwnd, out var windowRect)) return false;

        var hMonitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        if (hMonitor == IntPtr.Zero) return false;

        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfoW(hMonitor, ref mi)) return false;

        return windowRect.Left <= mi.rcMonitor.Left &&
               windowRect.Top <= mi.rcMonitor.Top &&
               windowRect.Right >= mi.rcMonitor.Right &&
               windowRect.Bottom >= mi.rcMonitor.Bottom;
    }
}

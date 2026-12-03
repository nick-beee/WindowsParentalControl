using System.Text;

namespace ParentalControl.Domain.Widget;

/// <summary>The foreground window at one check of the widget (widget-fullscreen-layout, design D5).</summary>
/// <param name="Handle">The window handle, or 0 if Windows gives no foreground window.</param>
/// <param name="ClassName">The window class. It is data of another program and is untrusted.</param>
/// <param name="ProcessId">The id of the process that owns the window, or 0 if it is not known.</param>
/// <param name="CoversMonitor">True if the window rectangle covers the whole monitor of the window.</param>
public readonly record struct ForegroundView(long Handle, string ClassName, int ProcessId, bool CoversMonitor);

/// <summary>The state of the Fullscreen Window at one check (design D1).</summary>
public readonly record struct TrackedWindowView(
    bool Exists, int ProcessId, bool Visible, bool Minimized, bool Cloaked, bool CoversMonitor);

/// <summary>What the widget does after one check.</summary>
public enum FullscreenStep
{
    /// <summary>No change of the layout.</summary>
    None,
    /// <summary>The widget takes the Fullscreen Layout.</summary>
    Enter,
    /// <summary>Another fullscreen window becomes the Fullscreen Window. The layout does not change.</summary>
    Retarget,
    /// <summary>Another window is in front. A Fullscreen Hold starts. The layout does not change.</summary>
    HoldStart,
    /// <summary>The widget restores the user layout.</summary>
    Leave,
}

/// <summary>Why the widget leaves the Fullscreen Layout.</summary>
public enum FullscreenLeaveReason
{
    None,
    /// <summary>The Fullscreen Window does not exist, or its handle belongs to another process now.</summary>
    Closed,
    Hidden,
    Minimized,
    /// <summary>Windows cloaks the window, for example on another virtual desktop.</summary>
    Cloaked,
    /// <summary>The window no longer covers its monitor.</summary>
    NotCovering,
    /// <summary>Other windows stayed in front for the whole Fullscreen Hold.</summary>
    HoldTimeout,
}

/// <summary>The result of one check.</summary>
public readonly record struct FullscreenDecision(FullscreenStep Step, FullscreenLeaveReason Reason = FullscreenLeaveReason.None)
{
    public static readonly FullscreenDecision Unchanged = new(FullscreenStep.None);
}

/// <summary>
/// Decides when the widget of the Session Agent takes and leaves the Fullscreen Layout (widget-fullscreen-layout).
/// The widget remembers the Fullscreen Window and keeps the layout while that window is valid. Another window in front
/// starts a Fullscreen Hold of at most <see cref="HoldLimit"/>. The class has no WinAPI call: the agent reads the
/// windows and gives one snapshot for each check.
/// </summary>
public sealed class FullscreenLayoutTracker
{
    /// <summary>The longest Fullscreen Hold (design D2).</summary>
    public static readonly TimeSpan HoldLimit = TimeSpan.FromSeconds(20);

    /// <summary>The longest class or process name in a log line.</summary>
    public const int MaxLogNameLength = 64;

    // The windows of the Windows shell. They never start the Fullscreen Layout (design D3).
    private static readonly HashSet<string> ShellClasses = new(StringComparer.Ordinal)
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Windows.UI.Core.CoreWindow",
    };

    private long? _holdStartMs;

    /// <summary>The handle of the Fullscreen Window, or 0 if the widget is not in the Fullscreen Layout.</summary>
    public long TrackedHandle { get; private set; }

    /// <summary>The process id of the Fullscreen Window.</summary>
    public int TrackedProcessId { get; private set; }

    /// <summary>True while the widget is in the Fullscreen Layout.</summary>
    public bool IsActive => TrackedHandle != 0;

    /// <summary>True while a Fullscreen Hold runs.</summary>
    public bool IsHolding => _holdStartMs.HasValue;

    /// <summary>True if the window can start the Fullscreen Layout: not a shell window, and it covers its monitor.</summary>
    public static bool IsFullscreenCandidate(ForegroundView foreground) =>
        foreground.Handle != 0 && foreground.CoversMonitor && !ShellClasses.Contains(foreground.ClassName ?? "");

    /// <summary>Takes the snapshot of one check and gives the step of the widget (design D5).</summary>
    /// <param name="tracked">The state of the Fullscreen Window, or null if the agent did not read it.</param>
    /// <param name="nowMs">A monotonic time in milliseconds, for example <c>Environment.TickCount64</c>.</param>
    public FullscreenDecision Update(ForegroundView foreground, TrackedWindowView? tracked, long nowMs)
    {
        if (IsFullscreenCandidate(foreground))
        {
            if (!IsActive)
            {
                Track(foreground);
                return new FullscreenDecision(FullscreenStep.Enter);
            }
            if (foreground.Handle != TrackedHandle || foreground.ProcessId != TrackedProcessId)
            {
                Track(foreground);
                return new FullscreenDecision(FullscreenStep.Retarget);
            }
            _holdStartMs = null;
            return FullscreenDecision.Unchanged;
        }

        if (!IsActive) return FullscreenDecision.Unchanged;

        var invalid = InvalidReason(tracked);
        if (invalid != FullscreenLeaveReason.None) return Leave(invalid);

        if (foreground.Handle == TrackedHandle)
        {
            _holdStartMs = null;
            return FullscreenDecision.Unchanged;
        }

        // No foreground window, for example during a change of the desktop: no change of the hold.
        if (foreground.Handle == 0) return FullscreenDecision.Unchanged;

        if (_holdStartMs is not { } start)
        {
            _holdStartMs = nowMs;
            return new FullscreenDecision(FullscreenStep.HoldStart);
        }
        return nowMs - start >= (long)HoldLimit.TotalMilliseconds
            ? Leave(FullscreenLeaveReason.HoldTimeout)
            : FullscreenDecision.Unchanged;
    }

    /// <summary>Removes control characters from a class or process name and cuts it for a log line (design D6).</summary>
    public static string CleanForLog(string? name)
    {
        if (string.IsNullOrEmpty(name)) return "?";
        var sb = new StringBuilder(Math.Min(name.Length, MaxLogNameLength));
        foreach (var c in name)
        {
            if (sb.Length >= MaxLogNameLength) break;
            if (!char.IsControl(c)) sb.Append(c);
        }
        var clean = sb.ToString().Trim();
        return clean.Length == 0 ? "?" : clean;
    }

    /// <summary>The text of a reason for the log.</summary>
    public static string ReasonText(FullscreenLeaveReason reason) => reason switch
    {
        FullscreenLeaveReason.Closed => "closed",
        FullscreenLeaveReason.Hidden => "hidden",
        FullscreenLeaveReason.Minimized => "minimized",
        FullscreenLeaveReason.Cloaked => "cloaked",
        FullscreenLeaveReason.NotCovering => "no longer covers its monitor",
        FullscreenLeaveReason.HoldTimeout => "hold timeout",
        _ => "none",
    };

    private FullscreenLeaveReason InvalidReason(TrackedWindowView? tracked)
    {
        if (tracked is not { } t || !t.Exists || t.ProcessId != TrackedProcessId) return FullscreenLeaveReason.Closed;
        if (!t.Visible) return FullscreenLeaveReason.Hidden;
        if (t.Minimized) return FullscreenLeaveReason.Minimized;
        if (t.Cloaked) return FullscreenLeaveReason.Cloaked;
        if (!t.CoversMonitor) return FullscreenLeaveReason.NotCovering;
        return FullscreenLeaveReason.None;
    }

    private void Track(ForegroundView foreground)
    {
        TrackedHandle = foreground.Handle;
        TrackedProcessId = foreground.ProcessId;
        _holdStartMs = null;
    }

    private FullscreenDecision Leave(FullscreenLeaveReason reason)
    {
        TrackedHandle = 0;
        TrackedProcessId = 0;
        _holdStartMs = null;
        return new FullscreenDecision(FullscreenStep.Leave, reason);
    }
}

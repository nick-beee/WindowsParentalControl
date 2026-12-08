using ParentalControl.Domain.Notices;

namespace ParentalControl.Core.Platform;

/// <summary>
/// The Child Notices of the service (change <c>child-overlay-notices</c>, design D1, D2): one
/// <see cref="ChildNoticeRouter"/> for the process and a fallback timer of 2 seconds. <see cref="NotificationManager"/>
/// posts the session messages without a wait here; the Agent Channel host reports each status poll and each session end.
/// </summary>
public static class ChildNotices
{
    private static readonly TimeSpan FallbackTick = TimeSpan.FromSeconds(2);

    private static readonly ChildNoticeRouter Router = new(SendBox, () => Environment.TickCount64, () => DateTime.UtcNow);
    private static readonly object TimerGate = new();
    private static Timer? _timer;

    /// <summary>
    /// Makes a Child Notice if the Session Agent of the session is live and the message fits. Returns false if not;
    /// the caller then sends the message box.
    /// </summary>
    public static bool TryPost(int sessionId, string title, string message, bool isWarning, bool final, int timeoutSeconds)
    {
        if (!Router.TryPost(sessionId, NoticeTiming.KindOf(isWarning, final), title, message, timeoutSeconds))
            return false;
        EnsureTimer();
        return true;
    }

    /// <summary>
    /// A status poll on the Agent Channel of the session: confirms the notices up to <paramref name="noticeAck"/> and
    /// gives the open notices for the status answer.
    /// </summary>
    public static IReadOnlyList<ChildNotice> Poll(int sessionId, long? noticeAck) => Router.Poll(sessionId, noticeAck);

    /// <summary>The session ended: its notices go away without a message box.</summary>
    public static void SessionEnded(int sessionId) => Router.SessionEnded(sessionId);

    private static void EnsureTimer()
    {
        lock (TimerGate)
        {
            _timer ??= new Timer(_ => Fallback(), null, FallbackTick, FallbackTick);
        }
    }

    private static void Fallback()
    {
        try
        {
            Router.SendOverdue();
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Child Notices: the fallback to the message box failed");
        }
    }

    private static void SendBox(ChildNotice notice)
    {
        var result = NotificationManager.SendBox(notice.SessionId, notice.Title, notice.Text,
            notice.Kind != NoticeKind.Info, notice.HoldSeconds, wait: false);
        Serilog.Log.Information("Child Notice {Id} ({Kind}) of session {SessionId} not confirmed by the agent; sent as a message box (sent {Sent})",
            notice.Id, NoticeTiming.ToWire(notice.Kind), notice.SessionId, result.Sent);
    }
}

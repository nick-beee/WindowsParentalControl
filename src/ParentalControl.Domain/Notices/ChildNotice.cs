namespace ParentalControl.Domain.Notices;

/// <summary>The kind of a Child Notice (change <c>child-overlay-notices</c>, design D4).</summary>
public enum NoticeKind
{
    /// <summary>A message without a warning, for example a request answer.</summary>
    Info,

    /// <summary>A warning, for example 5 minutes before a Break.</summary>
    Warning,

    /// <summary>A warning 1 minute or less before its event, or the countdown of a remote lock.</summary>
    Final,
}

/// <summary>
/// A session message of the service that the Session Agent shows in the Notice Overlay (change
/// <c>child-overlay-notices</c>). <see cref="Id"/> is unique in one service process and increases. The agent of a
/// session exits when the service stops, so a new service process can start again at 1.
/// <see cref="HoldSeconds"/> is the timeout of the message: the hold time of a <see cref="NoticeKind.Final"/> notice,
/// and the timeout of the message box of the fallback.
/// </summary>
public sealed record ChildNotice(
    long Id,
    int SessionId,
    NoticeKind Kind,
    string Title,
    string Text,
    int HoldSeconds,
    DateTime CreatedUtc);

/// <summary>The times and the wire names of the Child Notices (design D2, D4, D5).</summary>
public static class NoticeTiming
{
    public static readonly TimeSpan InfoDisplay = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan WarningDisplay = TimeSpan.FromSeconds(15);
    public const int FinalMinSeconds = 10;
    public const int FinalMaxSeconds = 90;

    /// <summary>The hold time of a final warning 1 minute before its event.</summary>
    public const int LastMinuteHoldSeconds = 60;

    /// <summary>A shown notice ends after this time if another notice waits.</summary>
    public static readonly TimeSpan ShortenedDisplay = TimeSpan.FromSeconds(5);

    /// <summary>The agent does not show a notice that is older than this.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromSeconds(60);

    /// <summary>The service sends a notice as a message box if the agent did not confirm it within this time.</summary>
    public static readonly TimeSpan FallbackAfter = TimeSpan.FromSeconds(20);

    /// <summary>An agent is live if it sent a status poll within this time (more than two polls of 5 seconds).</summary>
    public static readonly TimeSpan LiveWindow = TimeSpan.FromSeconds(12);

    /// <summary>The display time of a notice in the overlay.</summary>
    public static TimeSpan Display(NoticeKind kind, int holdSeconds) => kind switch
    {
        NoticeKind.Warning => WarningDisplay,
        NoticeKind.Final => TimeSpan.FromSeconds(Math.Clamp(holdSeconds, FinalMinSeconds, FinalMaxSeconds)),
        _ => InfoDisplay,
    };

    /// <summary>The kind of a session message of <c>NotificationManager</c>.</summary>
    public static NoticeKind KindOf(bool isWarning, bool final) =>
        final ? NoticeKind.Final : isWarning ? NoticeKind.Warning : NoticeKind.Info;

    /// <summary>True for a warning of the last minute: the caller then sends a final warning.</summary>
    public static bool IsLastMinute(int minutesLeft) => minutesLeft <= 1;

    public static string ToWire(NoticeKind kind) => kind switch
    {
        NoticeKind.Warning => "warning",
        NoticeKind.Final => "final",
        _ => "info",
    };

    /// <summary>The kind of a wire name. An unknown or missing name gives <see cref="NoticeKind.Info"/>.</summary>
    public static NoticeKind FromWire(string? kind) => kind switch
    {
        "warning" => NoticeKind.Warning,
        "final" => NoticeKind.Final,
        _ => NoticeKind.Info,
    };
}

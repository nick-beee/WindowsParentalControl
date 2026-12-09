using ParentalControl.Domain.Notices;

namespace ParentalControl.Domain.Sessions;

// The wire names of the status answer are the JSON names that the Session Agent reads (AgentStatusResponse in the
// agent), so the parameters are in lower case.
#pragma warning disable IDE1006

/// <summary>A process in <see cref="AgentStatus.suspendedApps"/> or <see cref="AgentStatus.pendingApps"/>.</summary>
public sealed record AgentStatusApp(int pid, DateTime startTimeUtc);

/// <summary>
/// A running Category Break of the user in <see cref="AgentStatus.categoryBreaks"/> (change <c>category-breaks</c>,
/// design D7). <paramref name="category"/> is the name of the App Category, <paramref name="endsLocal"/> the end in the
/// Control Time Zone as "HH:mm". The service formats the time, so the time zone of the session does not change it.
/// </summary>
public sealed record AgentStatusCategoryBreak(string category, DateTime endsUtc, string endsLocal);

/// <summary>
/// An open Child Notice of the session in <see cref="AgentStatus.notices"/> (change <c>child-overlay-notices</c>, design
/// D3). <paramref name="kind"/> is "info", "warning" or "final".
/// </summary>
public sealed record AgentStatusNotice(long id, string kind, string title, string text, int holdSeconds, DateTime createdUtc);

/// <summary>The active Interactive Session Prompt in the status answer.</summary>
public sealed record AgentStatusPrompt(int id, string message, string urgency, int targetDisplay, int timeoutSeconds,
    IReadOnlyList<string> options);

/// <summary>
/// The status answer of the service on the Agent Channel (session-probe-and-agent-channel, design D8). Build it only
/// through <see cref="AgentStatusLimits"/>, so that the answer frame never has more than
/// <see cref="AgentChannelCodec.MaxJsonFrameBytes"/> bytes. <see cref="suspendedAppsTotal"/> and
/// <see cref="pendingAppsTotal"/> give the number before the cap.
/// </summary>
public sealed record AgentStatus(
    string? username,
    bool isRestricted,
    int remainingSeconds,
    string? curfew,
    bool isLocked,
    bool isCurfewClamped,
    int? lastDeclinedId,
    string? lastDeclinedReason,
    DateTime? lastDeclinedTime,
    bool captureRequested,
    int watchIntervalSeconds,
    string? language,
    AgentStatusPrompt? activePrompt,
    IReadOnlyList<AgentStatusApp>? suspendedApps,
    int suspendedAppsTotal,
    IReadOnlyList<AgentStatusApp>? pendingApps,
    int pendingAppsTotal,
    string? lockReason = null, // LockReasons.ToWire: null if the session is not locked
    IReadOnlyList<AgentStatusCategoryBreak>? categoryBreaks = null, // at most AgentStatusLimits.MaxCategoryBreaks
    IReadOnlyList<AgentStatusNotice>? notices = null, // at most AgentStatusLimits.MaxNotices, the oldest first
    int? breakInSeconds = null); // the Break Countdown (widget-break-countdown, design D1); null: no Break comes today

#pragma warning restore IDE1006

/// <summary>
/// The caps of the status answer (review of task groups 5 and 6, item 1). With about 1000 processes in a list, the
/// answer was over the 64 KB of a JSON frame, the service could not send it, and the agent got no status. Each list
/// keeps at most <see cref="MaxApps"/> entries, and each text has a cap. A test builds the largest answer and checks
/// that its frame fits.
/// </summary>
public static class AgentStatusLimits
{
    public const int MaxApps = 200;
    public const int MaxPromptChars = 2000;
    public const int MaxOptions = 10;
    public const int MaxOptionChars = 100;
    public const int MaxReasonChars = 1000;
    /// <summary>The user name, the curfew text, the urgency and the language.</summary>
    public const int MaxShortChars = 256;

    /// <summary>One running Category Break per App Category except System (category-breaks, design D7).</summary>
    public const int MaxCategoryBreaks = 6;

    /// <summary>The open Child Notices of the session in one status answer (child-overlay-notices, design D3).</summary>
    public const int MaxNotices = ChildNoticeOutbox.MaxPerStatus;
    public const int MaxNoticeTitleChars = ChildNoticeOutbox.MaxTitleChars;
    public const int MaxNoticeTextChars = ChildNoticeOutbox.MaxTextChars;

    /// <summary>The first <see cref="MaxNotices"/> notices, with the caps of the title and the text.</summary>
    public static IReadOnlyList<AgentStatusNotice> Notices(IEnumerable<ChildNotice> notices) =>
        notices.Take(MaxNotices)
            .Select(n => new AgentStatusNotice(n.Id, NoticeTiming.ToWire(n.Kind),
                Text(n.Title, MaxNoticeTitleChars) ?? "", Text(n.Text, MaxNoticeTextChars) ?? "", n.HoldSeconds,
                DateTime.SpecifyKind(n.CreatedUtc, DateTimeKind.Utc)))
            .ToList();

    /// <summary>The first <see cref="MaxCategoryBreaks"/> running Category Breaks, ordered by category.</summary>
    public static IReadOnlyList<AgentStatusCategoryBreak> CategoryBreaks(
        IEnumerable<(Categories.AppCategory Category, DateTime EndsUtc, string EndsLocal)> breaks) =>
        breaks.Where(b => b.Category != Categories.AppCategory.System)
            .OrderBy(b => b.Category)
            .Take(MaxCategoryBreaks)
            .Select(b => new AgentStatusCategoryBreak(b.Category.ToString(), DateTime.SpecifyKind(b.EndsUtc, DateTimeKind.Utc),
                Text(b.EndsLocal, 5) ?? ""))
            .ToList();

    /// <summary>The first <see cref="MaxApps"/> processes, and the number of all of them.</summary>
    public static (IReadOnlyList<AgentStatusApp> Apps, int Total) Apps(IEnumerable<(int Pid, DateTime StartUtc)> processes)
    {
        var apps = new List<AgentStatusApp>();
        var total = 0;
        foreach (var (pid, start) in processes)
        {
            if (total++ < MaxApps)
                apps.Add(new AgentStatusApp(pid, DateTime.SpecifyKind(start, DateTimeKind.Utc)));
        }
        return (apps, total);
    }

    public static AgentStatusPrompt Prompt(int id, string? message, string? urgency, int targetDisplay, int timeoutSeconds,
        IEnumerable<string> options) =>
        new(id, Text(message, MaxPromptChars) ?? "", Text(urgency, MaxShortChars) ?? "", targetDisplay, timeoutSeconds,
            options.Take(MaxOptions).Select(o => Text(o, MaxOptionChars) ?? "").ToList());

    /// <summary>The text cut to <paramref name="maxChars"/> characters, without a split surrogate pair.</summary>
    public static string? Text(string? value, int maxChars)
    {
        if (value is null || value.Length <= maxChars) return value;
        var length = maxChars;
        if (length > 0 && char.IsHighSurrogate(value[length - 1])) length--;
        return value[..length];
    }
}

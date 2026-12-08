using ParentalControl.Core.Data;
using ParentalControl.Core.Models;
using ParentalControl.Core.Platform;
using ParentalControl.Domain.Breaks;
using ParentalControl.Domain.Categories;
using ParentalControl.Domain.Messages;

namespace ParentalControl.Service;

/// <summary>
/// The live actions of the parent on one session: the delayed lock, the Forced Logoff and the end of a Break. The routes
/// of the local web admin and the Server Commands (central-policy-server, design D18) call the same methods, so the
/// same rules apply: the Lock Deferral and the "Delayed lock of the parent" for the lock, the resume of the Suspended
/// Apps before a Forced Logoff, and "no Break runs" for the end of a Break. A lock never closes a program.
/// </summary>
public sealed class ParentActions
{
    /// <summary>A countdown below this many seconds stays a message box (child-overlay-notices, design D9).</summary>
    internal const int ShortCountdownSeconds = 15;

    private readonly SessionTracker _sessionTracker;
    private readonly SessionLocker _sessionLocker;
    private readonly CategoryEnforcer _categoryEnforcer;
    private readonly BreakEnforcer _breakEnforcer;
    private readonly Serilog.ILogger _logger;

    public ParentActions(SessionTracker sessionTracker, SessionLocker sessionLocker, CategoryEnforcer categoryEnforcer,
        BreakEnforcer breakEnforcer, Serilog.ILogger logger)
    {
        _sessionTracker = sessionTracker;
        _sessionLocker = sessionLocker;
        _categoryEnforcer = categoryEnforcer;
        _breakEnforcer = breakEnforcer;
        _logger = logger;
    }

    /// <summary>
    /// The lock of the parent with a countdown: the message with the countdown in the session, then the Enforced
    /// Workstation Lock after <paramref name="seconds"/>. The lock runs in the background. The child can start a sign-out
    /// during the countdown; a Lock Deferral then delays the lock until Windows asked each program (issue #50).
    /// </summary>
    /// <param name="message">The text of the parent; null or empty gives <c>msg_remote_lock</c>.</param>
    /// <param name="seconds">The countdown, 5 to 60 seconds. The caller checks or clamps it.</param>
    /// <param name="source">The source for the log and the lock reason, for example "Web Admin".</param>
    /// <returns>The name of the user of the session, or "Session n" for a session that the tracker does not know.</returns>
    public string LockWithCountdown(int sessionId, string? message, int seconds, string source)
    {
        if (string.IsNullOrWhiteSpace(message))
            message = SettingsRepository.GetMessage(SettingsRepository.KeyMsgRemoteLock);

        var sessionUser = _sessionTracker.ActiveSessions.TryGetValue(sessionId, out var s) ? s.Username : $"Session {sessionId}";
        _logger.Information("Lock requested by {Source} for session {SessionId} ({Username}) with {Seconds}s countdown: {Message}",
            source, sessionId, sessionUser, seconds, message);

        // 1. The message with the countdown in the session (a Child Notice or WTSSendMessage through NotificationManager).
        var lockTexts = SessionTexts.For(SettingsRepository.GetLanguagePreset());
        var popupText = $"{message}\n\n{lockTexts.Format("lock_countdown", ("seconds", seconds))}";
        // A final notice: the Notice Overlay keeps it for the countdown (child-overlay-notices, design D4). A short
        // countdown stays a message box: the poll of the agent can take 5 seconds, and the lock would then clear the
        // notice before the child sees it (design D9).
        if (seconds < ShortCountdownSeconds)
            NotificationManager.SendBox(sessionId, lockTexts["lock_title"], popupText, isWarning: true, timeoutSeconds: seconds, wait: false);
        else
            NotificationManager.SendMessage(sessionId, lockTexts["lock_title"], popupText, isWarning: true, timeoutSeconds: seconds, final: true);

        // 2. The lock after the countdown, so the child has the time to save the work.
        var lockMessage = message;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(seconds));
                if (await _sessionLocker.LockForParentAsync(sessionId, "lock of the parent",
                        () => _sessionTracker.ActiveSessions.ContainsKey(sessionId)))
                    _sessionTracker.OnSessionLock(sessionId, $"Remote lock from {source} ({seconds}s delay): {lockMessage}");
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Delayed lock of the parent for session {SessionId} failed", sessionId);
            }
        });
        return sessionUser;
    }

    /// <summary>
    /// The Forced Logoff of the parent. A Suspended App cannot answer the end-session query, so the service resumes the
    /// Suspended Apps of the session first (trusted hold, no rate limit). Then Windows ends the session
    /// (WTSLogoffSession through <see cref="SessionManager.ForceLogoff"/>). This is an explicit action of the parent, not
    /// a limit.
    /// </summary>
    public void ForceLogoff(int sessionId)
    {
        NotificationManager.SendMessage(sessionId, "Parental Control", SessionTexts.For(SettingsRepository.GetLanguagePreset())["session_ended"], true, 5);

        var logoffUser = _sessionTracker.ActiveSessions.TryGetValue(sessionId, out var logoffSession)
            ? UserRepository.GetBySid(logoffSession.UserSid) : null;
        if (logoffUser is { IsRestricted: true })
        {
            _sessionLocker.OnSessionEnding(sessionId, logoffUser.Id, logoffUser.Username, trusted: true, "forced logoff");
            _categoryEnforcer.ResumeSessionForEnd(sessionId, logoffUser, trusted: true, "forced logoff");
        }

        SessionManager.ForceLogoff(sessionId);
        _sessionTracker.RemoveSession(sessionId);
    }

    /// <summary>
    /// The end of the running Break of a Restricted User. With <paramref name="expectedStartUnixSeconds"/> only the Break
    /// with that start ends (an old Telegram button never ends a later Break). The session stays locked: the child unlocks it.
    /// </summary>
    public ParentEndOutcome EndBreak(User user, long? expectedStartUnixSeconds = null) => _breakEnforcer.EndByParent(user, expectedStartUnixSeconds);

    /// <summary>
    /// Ends the running Category Break of the category of the user (category-breaks, design D8). With a start (a Telegram
    /// button or the Server Command with a start), only the Category Break with that start ends. The programs resume in
    /// the next category check; nothing closes.
    /// </summary>
    public ParentEndOutcome EndCategoryBreak(User user, AppCategory category, long? expectedStartUnixSeconds = null) =>
        _categoryEnforcer.CategoryBreaks.EndByParent(user, category, expectedStartUnixSeconds);

    /// <summary>
    /// The lock of the administrator sign-in alert ("Nicht ich — PC sperren"): the session and the active console session
    /// at once, with no countdown, so an intruder gets no time (server-telegram, design D9). It writes the event
    /// <c>SECURITY_ALERT</c>. It locks only; it closes no program. Returns false if the session does not exist.
    /// </summary>
    public bool SecurityLock(int sessionId, string source)
    {
        if (!SessionManager.GetActiveSessions().Any(s => s.SessionId == sessionId))
            return false;
        SessionManager.LockSession(sessionId);
        var consoleId = SessionManager.GetActiveConsoleSessionId();
        if (consoleId >= 0 && consoleId != sessionId)
            SessionManager.LockSession(consoleId);
        EventRepository.LogEvent("SYSTEM", EventType.SECURITY_ALERT,
            $"Workstation locked by {source}: unauthorized admin login alert on session {sessionId}");
        _logger.Warning("Security lock from {Source} for session {SessionId} and the console session", source, sessionId);
        return true;
    }

    /// <summary>The sessions of the user that the tracker knows. The compare of the SID ignores the letter case.</summary>
    public IReadOnlyList<int> SessionsOf(string userSid) =>
        _sessionTracker.ActiveSessions.Values
            .Where(s => string.Equals(s.UserSid, userSid, StringComparison.OrdinalIgnoreCase))
            .Select(s => s.SessionId)
            .OrderBy(id => id)
            .ToList();
}

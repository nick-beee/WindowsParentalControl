namespace ParentalControl.Domain.Sessions;

/// <summary>
/// Decides if the service sends the message before a lock again (issue #115). Right after an unlock, Windows switches
/// the session from the Winlogon desktop to the desktop of the user. A <c>WTSSendMessageW</c> call with a wait in that
/// moment returns <see cref="SessionMessageResult.IdOk"/> after some milliseconds: the message box closed at once, and
/// the child saw nothing. So a message counts as shown only if the call worked and lasted at least
/// <see cref="MinShown"/>. A message that did not show is sent again after <see cref="RetryDelay"/>, at most
/// <see cref="MaxAttempts"/> times, and only while the last try still ends inside <see cref="Budget"/>. The
/// requirements lock within 10 seconds after an unlock, so the budget leaves 2 seconds for the check and the lock.
/// </summary>
public static class LockMessageRetry
{
    /// <summary>A message that closes earlier did not show. A child cannot read the text and select OK in this time.</summary>
    public static readonly TimeSpan MinShown = TimeSpan.FromSeconds(1);

    /// <summary>The wait before the next try. 300 ms after the unlock was enough on VM 102 (Windows 10).</summary>
    public static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(500);

    /// <summary>The number of tries of one message, the first try included.</summary>
    public const int MaxAttempts = 3;

    /// <summary>The time from the first try to the end of the last try.</summary>
    public static readonly TimeSpan Budget = TimeSpan.FromSeconds(8);

    /// <summary>True if the message showed: the call worked and the message box stayed open for <see cref="MinShown"/>.</summary>
    public static bool WasShown(SessionMessageResult result) => result.Sent && result.Elapsed >= MinShown;

    /// <summary>
    /// The wait before the next try, or null for no next try: the message showed, the tries are used up, or the next try
    /// with its full timeout does not end inside <see cref="Budget"/>.
    /// </summary>
    /// <param name="last">The result of the last try.</param>
    /// <param name="attempts">The number of tries so far, the last try included.</param>
    /// <param name="spent">The time from the start of the first try to the end of the last try.</param>
    /// <param name="messageTimeout">The timeout of the message.</param>
    public static TimeSpan? NextDelay(SessionMessageResult last, int attempts, TimeSpan spent, TimeSpan messageTimeout)
    {
        if (WasShown(last) || attempts >= MaxAttempts)
            return null;
        return spent + RetryDelay + messageTimeout <= Budget ? RetryDelay : null;
    }
}

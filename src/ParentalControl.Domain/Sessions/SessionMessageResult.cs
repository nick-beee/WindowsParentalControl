namespace ParentalControl.Domain.Sessions;

/// <summary>
/// The result of one session message (<c>WTSSendMessageW</c>): the return value of the call, the response of the message
/// box, the Win32 error of a failed call (0 for a call that worked) and the time that the call took.
/// </summary>
public sealed record SessionMessageResult(bool Sent, int Response, int Win32Error, TimeSpan Elapsed)
{
    /// <summary>The child closed the message with its button.</summary>
    public const int IdOk = 1;

    /// <summary>The message closed at its timeout.</summary>
    public const int IdTimeout = 32000;

    /// <summary>The call did not wait for the message.</summary>
    public const int IdAsync = 32001;
}

using ParentalControl.Domain.Messages;
using ParentalControl.Core.Data;
using ParentalControl.Domain.Sessions;
namespace ParentalControl.Core.Platform;

public static class NotificationManager
{
    public static bool SendMessage(int sessionId, string title, string message, bool isWarning = false, int timeoutSeconds = 20, bool wait = false) =>
        Send(sessionId, title, message, isWarning, timeoutSeconds, wait).Sent;

    /// <summary>
    /// Sends a session message with <c>WTSSendMessageW</c> and returns the full result: the return value, the response,
    /// the Win32 error of a failed call and the time that the call took. With <paramref name="wait"/> the call returns
    /// when the child closes the message or at its timeout. On Windows 10 (VM 102) the response was <c>IDOK</c> also at
    /// the timeout and for a message that closed at once, so only the time tells a shown message (issue #115).
    /// </summary>
    public static SessionMessageResult Send(int sessionId, string title, string message, bool isWarning = false, int timeoutSeconds = 20, bool wait = false)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var style = isWarning
                ? NativeMethods.MB_ICONWARNING | NativeMethods.MB_OK
                : NativeMethods.MB_ICONINFORMATION | NativeMethods.MB_OK;

            var titleBytes = (title ?? string.Empty).Length * 2;
            var messageBytes = (message ?? string.Empty).Length * 2;

            var sent = NativeMethods.WTSSendMessageW(
                NativeMethods.WTS_CURRENT_SERVER_HANDLE,
                sessionId,
                title ?? string.Empty,
                titleBytes,
                message ?? string.Empty,
                messageBytes,
                style,
                timeoutSeconds,
                out var response,
                wait);
            var error = sent ? 0 : System.Runtime.InteropServices.Marshal.GetLastWin32Error();
            return new SessionMessageResult(sent, response, error, watch.Elapsed);
        }
        catch
        {
            return new SessionMessageResult(false, 0, -1, watch.Elapsed);
        }
    }

    public static void SendLogonBanner(int sessionId, string username, int allowedMinutes, TimeOnly start, TimeOnly end)
    {
        var texts = SessionTexts.For(SettingsRepository.GetLanguagePreset());
        var msg = texts.Format("logon_body",
            ("username", username),
            ("time", SessionTexts.Duration(texts, allowedMinutes)),
            ("start", start.ToString("HH:mm")),
            ("end", end.ToString("HH:mm")));

        SendMessage(sessionId, texts["logon_title"], msg, isWarning: false, timeoutSeconds: 20);
    }

    public static void SendWarning(int sessionId, int minutesRemaining)
    {
        var texts = SessionTexts.For(SettingsRepository.GetLanguagePreset());
        var msg = SettingsRepository.GetMessage(SettingsRepository.KeyMsgLimitWarn, new Dictionary<string, string>
        {
            ["minutes"] = minutesRemaining.ToString()
        });

        SendMessage(sessionId, texts["warn_title"], msg, isWarning: true, timeoutSeconds: 30);
    }

    public static void SendCurfewWarning(int sessionId, int minutesRemaining, TimeOnly curfewTime)
    {
        var texts = SessionTexts.For(SettingsRepository.GetLanguagePreset());
        var msg = SettingsRepository.GetMessage(SettingsRepository.KeyMsgCurfewWarn, new Dictionary<string, string>
        {
            ["minutes"] = minutesRemaining.ToString(),
            ["curfew_end"] = curfewTime.ToString("HH:mm")
        });

        SendMessage(sessionId, texts["curfew_warn_title"], msg, isWarning: true, timeoutSeconds: 30);
    }
}

using ParentalControl.Domain.AdminAccess;
using ParentalControl.Domain.Breaks;
using ParentalControl.Domain.PolicySync;

namespace ParentalControl.Domain.Messages;

/// <summary>
/// The German text of a Parent Alert that a device sent to the Policy Server (server-telegram, design D6). The first
/// line names the device with its name in the server web admin. Each value of the alert comes from the device: the
/// text escapes it with the markup and limits its length, so it shows as text only (spec "Data from a device is shown
/// only as text"). A <c>text</c> alert is escaped as a whole: it has no markup.
/// </summary>
public static class ParentAlertTexts
{
    /// <param name="alert">An alert that passed <see cref="ParentAlertCheck.Error"/>.</param>
    /// <param name="deviceName">The name of the device in the server web admin.</param>
    /// <param name="zone">The Control Time Zone of the device; the times show in it.</param>
    /// <param name="nowUtc">The time of the send.</param>
    /// <param name="markup">HTML for the server, or plain text for the second try after Telegram refused the HTML.</param>
    public static string Render(ParentAlert alert, string deviceName, TimeZoneInfo zone, DateTimeOffset nowUtc, TelegramMarkup markup)
    {
        var m = markup;
        var p = alert.Payload;
        var eventLocal = TimeZoneInfo.ConvertTime(alert.EventTime, zone).DateTime;
        var nowLocal = TimeZoneInfo.ConvertTime(nowUtc, zone).DateTime;
        var late = (nowLocal - eventLocal).TotalSeconds > 60;
        var time = ParentTelegramTexts.EventTime(eventLocal, nowLocal, m);
        var device = m.Escape(ParentTelegramTexts.Limit(deviceName, 64));
        var user = ParentTelegramTexts.Limit(p.Username, 64);
        var deviceText = ParentTelegramTexts.Limit(deviceName, 64);

        string body;
        var hasTime = true;
        switch (alert.Kind)
        {
            case ParentAlertKinds.UserSignIn:
                body = ParentTelegramTexts.SignIn(user, deviceText, time, p.RemainingMinutes ?? 0,
                    TelegramWire.ParseTime(p.ScheduleStart), TelegramWire.ParseTime(p.ScheduleEnd), m);
                break;
            case ParentAlertKinds.UserSignOut:
                body = ParentTelegramTexts.SignOut(user, deviceText, time, p.MinutesUsedToday ?? 0, m);
                break;
            case ParentAlertKinds.AdminSignIn:
                body = ParentTelegramTexts.AdminSignIn(user, deviceText, time, m);
                break;
            case ParentAlertKinds.AdminLoginBlocked:
                var until = p.Until is { } u ? TimeZoneInfo.ConvertTime(u, zone).DateTime : eventLocal;
                body = AdminAccessTexts.TelegramLoginBlocked(device, m.Escape(ParentTelegramTexts.Limit(AdminAccessTexts.SourceName(p.Source ?? ""), 64)),
                    p.AllSources == true ? LoginLimitScope.AllSources : LoginLimitScope.Source, until, m);
                hasTime = false;
                break;
            case ParentAlertKinds.AdminSetupNeeded:
                body = AdminAccessTexts.TelegramSetupNeeded(device, m);
                hasTime = false;
                break;
            case ParentAlertKinds.DataFolderQuarantined:
                body = AdminAccessTexts.TelegramDataFolderQuarantined(device, m.Escape(ParentTelegramTexts.Limit(p.To, 260)), eventLocal, m);
                hasTime = false;
                break;
            case ParentAlertKinds.DataFolderRelocated:
                body = AdminAccessTexts.TelegramDataFolderRelocated(device, m.Escape(ParentTelegramTexts.Limit(p.From, 260)),
                    m.Escape(ParentTelegramTexts.Limit(p.To, 260)), eventLocal, m);
                hasTime = false;
                break;
            case ParentAlertKinds.WebPortBlocked:
                body = AdminAccessTexts.TelegramWebPortBlocked(device, m.Escape(ParentTelegramTexts.Limit(p.Owner)), eventLocal, m);
                hasTime = false;
                break;
            case ParentAlertKinds.BreakStarted:
                body = BreakTelegramTexts.Notice(m.Escape(user), p.BreakStartedUtc!.Value.UtcDateTime, p.BreakEndsUtc!.Value.UtcDateTime, zone, m);
                hasTime = false;
                break;
            case ParentAlertKinds.CategoryBreakStarted:
                Categories.AppCategories.TryParse(p.Category, out var category);
                body = CategoryBreakTelegramTexts.Notice(m.Escape(user), category, p.BreakEndsUtc!.Value.UtcDateTime, zone, m);
                hasTime = false;
                break;
            case ParentAlertKinds.BlockedStart:
                body = ParentTelegramTexts.BlockedStart(user, p.FileName ?? "", p.ExePath ?? "", p.Closed == true, m);
                hasTime = false;
                break;
            default:
                body = m.Escape(ParentTelegramTexts.Limit(p.Text, ParentAlertCheck.MaxTextLength));
                hasTime = false;
                break;
        }

        var text = ParentTelegramTexts.DeviceHeader(deviceName, m) + "\n" + body;
        if (!hasTime && late)
            text += "\n🕒 " + time;
        return text;
    }
}

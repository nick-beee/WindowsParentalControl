using ParentalControl.Domain.Messages;
using ParentalControl.Domain.PolicySync;

namespace ParentalControl.Domain.Tests.Messages;

/// <summary>
/// server-telegram task 1.4: the German texts of the server bot in HTML. Each value from a device is escaped; spec
/// "Data from a device is shown only as text" and "Each message names its device".
/// </summary>
public class ParentAlertTextsTests
{
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.Utc;
    private static readonly DateTimeOffset Event = new(2026, 12, 1, 15, 0, 0, TimeSpan.Zero);
    private const string Evil = "<a href=\"https://x.example\">klick</a> & <b>";

    private static ParentAlert Alert(string kind, ParentAlertPayload payload) => new(ParentAlertCheck.NewAlertId(), kind, Event, payload);

    private static string Html(ParentAlert alert, string device = "Kinder-PC", DateTimeOffset? now = null) =>
        ParentAlertTexts.Render(alert, device, Zone, now ?? Event.AddSeconds(5), TelegramMarkup.Html);

    private static void AssertNoMarkupFrom(string text)
    {
        Assert.DoesNotContain("<a", text);
        Assert.Contains("&lt;a href=", text);
        Assert.Contains("&amp;", text);
    }

    [Fact]
    public void Html_escape_marks_the_three_characters() =>
        Assert.Equal("&lt;b&gt; &amp; \"x\"", ParentTelegramTexts.Html("<b> & \"x\""));

    [Fact]
    public void Each_message_starts_with_the_device()
    {
        var text = Html(Alert(ParentAlertKinds.UserSignIn, new ParentAlertPayload(Username: "Kid", RemainingMinutes: 95)), "Zweiter PC");
        Assert.StartsWith("🖥 <b>Zweiter PC</b>\n👤 <b>Anmeldung</b>", text);
        Assert.Contains("• <b>Computer:</b> <code>Zweiter PC</code>", text);
        Assert.Contains("• <b>Bildschirmzeit übrig:</b> 1 Std. 35 Min.", text);
    }

    [Fact]
    public void Device_name_with_markup_is_escaped()
    {
        var text = Html(Alert(ParentAlertKinds.UserSignOut, new ParentAlertPayload(Username: "Kid", MinutesUsedToday: 30)), Evil);
        AssertNoMarkupFrom(text);
    }

    [Fact]
    public void Exe_name_with_markup_and_a_link_is_plain_text()
    {
        var text = Html(Alert(ParentAlertKinds.BlockedStart,
            new ParentAlertPayload(Username: "Kid", FileName: Evil, ExePath: @"C:\Games\" + Evil, Closed: true)));
        AssertNoMarkupFrom(text);
        Assert.Contains("wurde geschlossen", text);
    }

    [Fact]
    public void Text_alert_has_no_markup()
    {
        var text = Html(Alert(ParentAlertKinds.Text, new ParentAlertPayload(Text: "Speicher voll *jetzt* " + Evil)));
        AssertNoMarkupFrom(text);
        Assert.Contains("Speicher voll *jetzt*", text);
    }

    [Fact]
    public void Late_send_shows_both_times()
    {
        var text = Html(Alert(ParentAlertKinds.UserSignIn, new ParentAlertPayload(Username: "Kid")), now: Event.AddMinutes(30));
        Assert.Contains("<code>15:00:00</code> <i>(verspätet gesendet: 15:30:00)</i>", text);
    }

    [Fact]
    public void Late_text_alert_gets_a_time_line()
    {
        var onTime = Html(Alert(ParentAlertKinds.Text, new ParentAlertPayload(Text: "Hallo")));
        var late = Html(Alert(ParentAlertKinds.Text, new ParentAlertPayload(Text: "Hallo")), now: Event.AddHours(2));
        Assert.DoesNotContain("🕒", onTime);
        Assert.Contains("🕒 <code>15:00:00</code>", late);
    }

    [Fact]
    public void Each_kind_renders()
    {
        var payloads = new Dictionary<string, ParentAlertPayload>
        {
            [ParentAlertKinds.AdminSignIn] = new(Username: Evil, Sid: "S-1", SessionId: 2),
            [ParentAlertKinds.AdminLoginBlocked] = new(Source: Evil, AllSources: false, Until: Event.AddHours(1)),
            [ParentAlertKinds.AdminSetupNeeded] = new(),
            [ParentAlertKinds.DataFolderQuarantined] = new(To: Evil),
            [ParentAlertKinds.DataFolderRelocated] = new(From: Evil, To: Evil),
            [ParentAlertKinds.WebPortBlocked] = new(Owner: Evil),
            [ParentAlertKinds.BreakStarted] = new(Username: Evil, Sid: "S-1", BreakStartedUtc: Event, BreakEndsUtc: Event.AddMinutes(10)),
        };
        foreach (var (kind, payload) in payloads)
        {
            var text = Html(Alert(kind, payload));
            Assert.StartsWith("🖥 <b>Kinder-PC</b>\n", text);
            Assert.DoesNotContain("*", text);
            if (kind != ParentAlertKinds.AdminSetupNeeded)
                Assert.Contains("&lt;a href=", text);
        }
    }

    [Fact]
    public void Plain_markup_has_no_tags()
    {
        var text = ParentAlertTexts.Render(Alert(ParentAlertKinds.UserSignIn, new ParentAlertPayload(Username: "Kid")), "PC", Zone, Event,
            TelegramMarkup.Plain);
        Assert.DoesNotContain("<b>", text);
        Assert.StartsWith("🖥 PC\n👤 Anmeldung", text);
    }

    [Fact]
    public void Grace_request_card_escapes_the_reason_and_cuts_it()
    {
        var reason = Evil + new string('x', 600);
        var text = ParentTelegramTexts.GraceRequestExtension("Kid", 30, reason, new DateTime(2026, 12, 1, 15, 0, 0), TelegramMarkup.Html);
        AssertNoMarkupFrom(text);
        Assert.Contains("…</i>", text);
        Assert.True(text.Length < 800);
    }

    [Fact]
    public void Approve_options_match_the_PC_bot()
    {
        Assert.Equal([30, 15], ParentTelegramTexts.ApproveMinuteOptions(30));
        Assert.Equal([90, 60, 30, 15], ParentTelegramTexts.ApproveMinuteOptions(90));
        Assert.Equal([10], ParentTelegramTexts.ApproveMinuteOptions(10));
        Assert.Equal("✅ +30 Min. erlauben", ParentTelegramTexts.ApproveMinutesButton(30));
    }

    [Fact]
    public void Markdown_default_keeps_the_texts_of_the_PC()
    {
        var text = ParentTelegramTexts.GraceRequestScheduleChange("Kid_1", new DateOnly(2026, 12, 2), 120, "08:00", "21:00", "a_b",
            new DateTime(2026, 12, 1, 15, 0, 0));
        Assert.StartsWith("📅 *Anfrage: Zeitplan ändern*\n*Benutzer:* `Kid\\_1`\n*Datum:* `02.12.2026` (Mittwoch)", text);
        Assert.Contains("*Grund:* _a\\_b_", text);
    }
}

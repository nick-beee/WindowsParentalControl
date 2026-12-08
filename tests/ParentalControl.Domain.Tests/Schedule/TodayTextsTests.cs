using ParentalControl.Domain.Messages;
using ParentalControl.Domain.Schedule;

namespace ParentalControl.Domain.Tests.Schedule;

/// <summary>The German texts of change <c>bedtime-extension</c> (task 1.4).</summary>
public class TodayTextsTests
{
    private static TimeOnly T(string text) => TimeOnly.ParseExact(text, "HH:mm");

    [Fact]
    public void ExtraChoiceAndCardLine()
    {
        Assert.Equal("⏰ +30 Min. und bis 20:15 Uhr", TodayTelegramTexts.ExtendButton(30, T("20:15")));
        Assert.Equal("⏰ Heute ist um 20:00 Uhr Schluss. Damit die Zeit reicht, braucht es bis 20:15 Uhr.",
            TodayTelegramTexts.CardLine(T("20:00"), T("20:15")));
    }

    [Fact]
    public void EndTextAndUserLine()
    {
        Assert.Equal("Heute bis 20:30 Uhr", TodayTelegramTexts.EndText(T("20:30")));
        Assert.Equal("• *Kid*: Heute bis 20:30 Uhr (verlängert) · Pausen: heute aus",
            TodayTelegramTexts.UserLine(TelegramMarkup.Markdown, "Kid", T("20:30"), true, true));
        Assert.Equal("• <b>K&lt;id</b>: kein Zeitplan · Pausen: an",
            TodayTelegramTexts.UserLine(TelegramMarkup.Html, "K<id", null, false, false));
    }

    [Fact]
    public void ChildMessagesInGerman()
    {
        var de = SessionTexts.For("de");
        Assert.Equal("Heute darfst du länger: bis 20:30 Uhr.", de.Format("bedtime_body", ("end", "20:30")));
        Assert.Equal("Deine Eltern haben die Pausen für heute ausgeschaltet. Morgen gelten sie wieder.", de["breaks_off_body"]);
        Assert.Equal("Die Pausen gelten heute wieder.", de["breaks_on_body"]);
        Assert.Equal("Super! Deine Eltern haben dir für heute +30 Minuten Bildschirmzeit gegeben, und heute darfst du bis 20:15 Uhr.",
            de.Format("bonus_until_body", ("minutes", 30), ("end", "20:15")));
    }

    [Fact]
    public void ChildMessagesInEnglish()
    {
        var en = SessionTexts.For("en");
        Assert.Equal("You may stay longer today: until 20:30.", en.Format("bedtime_body", ("end", "20:30")));
        Assert.Equal("The breaks apply again today.", en["breaks_on_body"]);
    }

    [Fact]
    public void HelpNamesTheCommand()
    {
        Assert.Contains("/heute", ParentTelegramTexts.Help());
    }
}

using ParentalControl.Domain.Messages;

namespace ParentalControl.Domain.Tests.Messages;

/// <summary>Spec child-messages "Telegram texts for the parent": German for each Language Preset.</summary>
public class ParentTelegramTextsTests
{
    private static readonly DateTime Event = new(2026, 11, 30, 15, 0, 0);

    [Fact]
    public void EventTimeOnTime() =>
        Assert.Equal("`15:00:00`", ParentTelegramTexts.EventTime(Event, Event.AddSeconds(30)));

    [Fact]
    public void EventTimeLate() =>
        Assert.Equal("`15:00:00` _(verspätet gesendet: 15:05:00)_", ParentTelegramTexts.EventTime(Event, Event.AddMinutes(5)));

    [Theory]
    [InlineData(45, "45 Min.")]
    [InlineData(65, "1 Std. 5 Min.")]
    [InlineData(-3, "0 Min.")]
    public void Duration(int minutes, string expected) => Assert.Equal(expected, ParentTelegramTexts.Duration(minutes));

    [Fact]
    public void SignIn()
    {
        var text = ParentTelegramTexts.SignIn("Kid_1", "KIDPC", "`15:00:00`", 95, new TimeOnly(8, 0), new TimeOnly(20, 0));
        Assert.StartsWith("👤 *Anmeldung*\n", text);
        // Legacy Markdown shows a code span as it is: an escape there shows as a backslash (check 6.5 of app-identity).
        Assert.Contains("• *Benutzer:* `Kid_1`", text);
        Assert.Contains("• *Bildschirmzeit übrig:* 1 Std. 35 Min.", text);
        Assert.Contains("• *Computerzeit:* 08:00 – 20:00 Uhr", text);
    }

    [Fact]
    public void SignOut()
    {
        var text = ParentTelegramTexts.SignOut("Kid", "KIDPC", "`15:00:00`", 30);
        Assert.StartsWith("🚪 *Abmeldung*\n", text);
        Assert.EndsWith("• *Bildschirmzeit heute:* 30 Min.", text);
    }

    [Fact]
    public void AdminSignInNamesTheLockButton()
    {
        var text = ParentTelegramTexts.AdminSignIn("Papa", "KIDPC", "`15:00:00`");
        Assert.StartsWith("🚨 *SICHERHEITSWARNUNG: Anmeldung als Administrator*", text);
        Assert.EndsWith("Wenn nicht, tippe sofort auf *Nicht ich — PC sperren*. Dann sperrt der Dienst den PC.", text);
        Assert.Equal("🔒 Nicht ich — PC sperren", ParentTelegramTexts.AdminSignInLockButton);
    }

    // Issue #144: one name of the lock button in both modes, and the alert names it without "!." in each markup.
    public static TheoryData<string> Markups => new() { "Markdown", "Html", "Plain" };

    [Theory]
    [MemberData(nameof(Markups))]
    public void AdminSignInUsesTheButtonNameInEachMarkup(string markupName)
    {
        var markup = markupName switch
        {
            "Markdown" => TelegramMarkup.Markdown,
            "Html" => TelegramMarkup.Html,
            _ => TelegramMarkup.Plain,
        };
        var text = ParentTelegramTexts.AdminSignIn("Papa", "KIDPC", "15:00:00", markup);
        Assert.Equal("🔒 " + ParentTelegramTexts.AdminSignInLockLabel, ParentTelegramTexts.AdminSignInLockButton);
        Assert.Contains("tippe sofort auf " + markup.Bold(ParentTelegramTexts.AdminSignInLockLabel) + ". Dann", text);
        Assert.DoesNotContain("!.", text);
        Assert.DoesNotContain("–", text.Split('\n')[^1]);
    }

    [Theory]
    [InlineData("YES", null, "✅ *Ja / Okay*", false)]
    [InlineData("TIMEOUT", null, "⏳ *Keine Antwort (Zeit abgelaufen)*", false)]
    [InlineData("NO", "Hausaufgaben", "❌ *Nein*", true)]
    public void PromptAnswer(string response, string? reason, string answer, bool hasReason)
    {
        var text = ParentTelegramTexts.PromptAnswer("Kid", "Essen?", response, reason, 12, urgent: true);
        Assert.StartsWith("💬 *Antwort auf deine Nachricht*", text);
        Assert.Contains($"• *Antwort:* {answer}", text);
        Assert.Equal(hasReason, text.Contains("• *Grund:* _Hausaufgaben_", StringComparison.Ordinal));
        Assert.Contains("• *Antwortzeit:* 12 Sekunden", text);
        Assert.EndsWith("• *Priorität:* 🚨 Dringend", text);
    }

    [Fact]
    public void HelpListsTheCommandsInGerman()
    {
        var help = ParentTelegramTexts.Help();
        foreach (var command in new[] { "/ask", "/capture", "/status", "/break", "/help" })
            Assert.Contains("`" + command, help);
        Assert.Contains("Befehle:", help);
        Assert.Contains("Diese Hilfe anzeigen", help);
    }

    [Fact]
    public void EscapeMarksTheMarkdownCharacters() =>
        Assert.Equal("a\\_b\\*c\\[d\\`e", ParentTelegramTexts.Escape("a_b*c[d`e"));

    // app-identity task 2.7: spec app-usage "The Telegram status names the active app".
    [Fact]
    public void ActiveProgramNamesTheAppNameAndTheExe() =>
        Assert.Equal("🎮 Aktives Programm: Beach Buggy Racing 2 (`Game_x64.exe`)",
            ParentTelegramTexts.ActiveProgram("Beach Buggy Racing 2", "Game_x64.exe"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void ActiveProgramWithoutAnAppNameNamesTheExeOnly(string? appName) =>
        Assert.Equal("🎮 Aktives Programm: `RobloxPlayerBeta.exe`", ParentTelegramTexts.ActiveProgram(appName, "RobloxPlayerBeta.exe"));

    [Fact]
    public void ActiveProgramEscapesMarkdownInTheAppName()
    {
        var text = ParentTelegramTexts.ActiveProgram("*Super*_Game_ [1]`", "a.exe");
        Assert.Equal("🎮 Aktives Programm: \\*Super\\*\\_Game\\_ \\[1]\\` (`a.exe`)", text);
    }

    [Theory]
    [InlineData("Game_x64.exe", "`Game_x64.exe`")]
    [InlineData("a*b[c].exe", "`a*b[c].exe`")]
    [InlineData("a`b.exe", "`a'b.exe`")]
    public void CodeTextShowsTheValueWithoutAnEscape(string value, string expected) =>
        Assert.Equal(expected, ParentTelegramTexts.CodeText(value));

    [Fact]
    public void ActiveProgramEscapesHtmlForTheServer() =>
        Assert.Equal("🎮 Aktives Programm: &lt;b&gt;x&lt;/b&gt; (<code>a&amp;b.exe</code>)",
            ParentTelegramTexts.ActiveProgram("<b>x</b>", "a&b.exe", TelegramMarkup.Html));
}

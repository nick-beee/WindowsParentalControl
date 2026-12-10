using ParentalControl.Domain.Messages;

namespace ParentalControl.Domain.Tests.Messages;

public class AgentTextsTests
{
    [Fact]
    public void TrayTooltipsFitTheLimit()
    {
        foreach (var preset in LanguagePreset.All)
        {
            var set = AgentTexts.For(preset);
            foreach (var key in set.Keys.Where(k => k.StartsWith("tray_", StringComparison.Ordinal)))
            {
                var text = set.Format(key, ("hours", 23), ("minutes", 59), ("username", "Kid"));
                Assert.True(text.Length <= AgentTexts.TrayTooltipMaxLength, $"{preset}/{key}: {text.Length} characters");
            }
        }
    }

    [Theory]
    [InlineData("de", 3600 * 2 + 300, "Parental Control: noch 2 Std. 5 Min.")]
    [InlineData("de", 60, "Parental Control: noch 1 Minute")]
    [InlineData("de", 300, "Parental Control: noch 5 Minuten")]
    [InlineData("en", 60, "Parental Control: 1 minute left")]
    [InlineData("id", 300, "Parental Control: noch 5 Minuten")] // the removed preset "id" gives "de"
    public void RemainingTooltip(string preset, int seconds, string expected) =>
        Assert.Equal(expected, AgentTexts.RemainingTooltip(AgentTexts.For(preset), seconds));

    // widget-break-countdown, design D6: whole minutes, rounded up; 0 gives "Pause gleich".
    [Theory]
    [InlineData("de", 720, "Pause in 12 Min.")]
    [InlineData("de", 661, "Pause in 12 Min.")]
    [InlineData("de", 61, "Pause in 2 Min.")]
    [InlineData("de", 60, "Pause in 1 Min.")]
    [InlineData("de", 1, "Pause in 1 Min.")]
    [InlineData("de", 0, "Pause gleich")]
    [InlineData("de", -3, "Pause gleich")]
    [InlineData("en", 720, "Break in 12 min")]
    [InlineData("en", 0, "Break now")]
    public void BreakIn(string preset, int seconds, string expected) =>
        Assert.Equal(expected, AgentTexts.BreakIn(AgentTexts.For(preset), seconds));

    // widget-minutes-only, design D1: whole minutes, rounded up; 0 seconds or less gives "0 Min.".
    [Theory]
    [InlineData("de", 3923, "1 Std. 6 Min.")]
    [InlineData("de", 2537, "43 Min.")]
    [InlineData("de", 3541, "1 Std.")]
    [InlineData("de", 3540, "59 Min.")]
    [InlineData("de", 3600, "1 Std.")]
    [InlineData("de", 3601, "1 Std. 1 Min.")]
    [InlineData("de", 7200, "2 Std.")]
    [InlineData("de", 86399, "24 Std.")]
    [InlineData("de", 61, "2 Min.")]
    [InlineData("de", 60, "1 Min.")]
    [InlineData("de", 1, "1 Min.")]
    [InlineData("de", 0, "0 Min.")]
    [InlineData("de", -5, "0 Min.")]
    [InlineData("en", 3923, "1 h 6 min")]
    [InlineData("en", 2537, "43 min")]
    [InlineData("en", 7200, "2 h")]
    [InlineData("en", 0, "0 min")]
    [InlineData("id", 3923, "1 Std. 6 Min.")] // the removed preset "id" gives "de"
    public void WidgetTime(string preset, int seconds, string expected) =>
        Assert.Equal(expected, AgentTexts.WidgetTime(AgentTexts.For(preset), seconds));

    [Theory]
    [InlineData("de", 3923, "Heute noch 1 Std. 6 Min.")]
    [InlineData("de", 59, "Heute noch 1 Min.")]
    [InlineData("de", 600, "Heute noch 10 Min.")]
    [InlineData("de", 0, "Heute noch 0 Min.")]
    [InlineData("en", 3923, "1 h 6 min left today")]
    public void TodayLeft(string preset, int seconds, string expected) =>
        Assert.Equal(expected, AgentTexts.TodayLeft(AgentTexts.For(preset), seconds));

    [Fact]
    public void WidgetTimeHasNoSeconds()
    {
        foreach (var preset in LanguagePreset.All)
        {
            var texts = AgentTexts.For(preset);
            for (var seconds = -1; seconds <= 3 * 3600; seconds += 7)
                Assert.DoesNotContain(":", AgentTexts.WidgetTime(texts, seconds));
        }
    }

    // widget-minutes-only, design D3: the number of the Break Countdown as its own part.
    [Theory]
    [InlineData("de", 720, "Pause in ", "12", " Min.")]
    [InlineData("de", 661, "Pause in ", "12", " Min.")]
    [InlineData("de", 1, "Pause in ", "1", " Min.")]
    [InlineData("en", 720, "Break in ", "12", " min")]
    public void BreakInSplit(string preset, int seconds, string before, string number, string after)
    {
        var texts = AgentTexts.For(preset);
        var parts = AgentTexts.BreakInSplit(texts, seconds);
        Assert.Equal(new BreakInParts(before, number, after), parts);
        Assert.Equal(AgentTexts.BreakIn(texts, seconds), parts.Before + parts.Number + parts.After);
    }

    [Theory]
    [InlineData("de", 0, "Pause gleich")]
    [InlineData("de", -3, "Pause gleich")]
    [InlineData("en", 0, "Break now")]
    public void BreakInSplitWithoutNumber(string preset, int seconds, string expected) =>
        Assert.Equal(new BreakInParts(expected, null, ""), AgentTexts.BreakInSplit(AgentTexts.For(preset), seconds));

    [Fact]
    public void BreakInSplitFillsAPluralFormInTheWords()
    {
        var texts = new TextSet("de", new Dictionary<string, string>
        {
            ["widget_break_in"] = "Pause in {minutes} {minutes|Minute|Minuten}",
            ["widget_break_now"] = "Pause gleich",
        });
        Assert.Equal(new BreakInParts("Pause in ", "1", " Minute"), AgentTexts.BreakInSplit(texts, 30));
        Assert.Equal(new BreakInParts("Pause in ", "5", " Minuten"), AgentTexts.BreakInSplit(texts, 300));
    }

    [Fact]
    public void BreakInSplitWithoutAPlainPlaceholderKeepsTheWholeText()
    {
        var texts = new TextSet("de", new Dictionary<string, string>
        {
            ["widget_break_in"] = "Gleich ist Pause ({minutes|eine Minute|mehrere Minuten})",
            ["widget_break_now"] = "Pause gleich",
        });
        Assert.Equal(new BreakInParts("Gleich ist Pause (mehrere Minuten)", null, ""), AgentTexts.BreakInSplit(texts, 300));
    }

    [Fact]
    public void GermanWidgetTexts()
    {
        var de = AgentTexts.For("de");
        Assert.Equal("RESTZEIT HEUTE", de["widget_remaining_label"]);
        Assert.Equal("🎮 Mehr Zeit wünschen", de["widget_request_button"]);
        Assert.Equal("RESTZEIT HEUTE", AgentTexts.For("id")["widget_remaining_label"]);
    }

    [Fact]
    public void GermanRequestWindowTexts()
    {
        var de = AgentTexts.For("de");
        Assert.Equal("Mehr Zeit wünschen", de["request_window_title"]);
        Assert.Equal("Das Anfragefenster geht gerade nicht. Frag deine Eltern direkt.", de["request_window_unavailable"]);
        Assert.Equal("Ask for More Time", AgentTexts.For("en")["request_window_title"]);
    }
}

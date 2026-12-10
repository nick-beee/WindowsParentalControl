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

    [Theory]
    [InlineData("de", 3923, "Heute noch 1:05:23")]
    [InlineData("de", 59, "Heute noch 00:59")]
    [InlineData("de", 600, "Heute noch 10:00")]
    [InlineData("de", 0, "Heute noch 00:00")]
    [InlineData("en", 3923, "1:05:23 left today")]
    public void TodayLeft(string preset, int seconds, string expected) =>
        Assert.Equal(expected, AgentTexts.TodayLeft(AgentTexts.For(preset), seconds));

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

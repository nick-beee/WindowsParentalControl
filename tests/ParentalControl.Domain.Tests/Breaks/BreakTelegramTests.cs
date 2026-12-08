using System.Text;
using ParentalControl.Domain.Breaks;

namespace ParentalControl.Domain.Tests.Breaks;

public class BreakTelegramTests
{
    private static readonly DateTime Start = new(2026, 11, 26, 15, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void CallbackRoundTrip()
    {
        var data = BreakCallback.Format(3, Start.AddMilliseconds(456));
        Assert.Equal($"brk_end:3:{BreakPlanner.ToUnixSeconds(Start)}", data);
        Assert.True(BreakCallback.TryParse(data, out var userId, out var unix));
        Assert.Equal(3, userId);
        Assert.Equal(BreakPlanner.ToUnixSeconds(Start), unix);
    }

    [Fact]
    public void CallbackFitsTheTelegramLimit()
    {
        var data = BreakCallback.Format(int.MaxValue, new DateTime(9999, 12, 31, 23, 59, 59, DateTimeKind.Utc));
        Assert.True(Encoding.UTF8.GetByteCount(data) <= 32, data);
        Assert.True(Encoding.UTF8.GetByteCount(data) <= BreakCallback.MaxBytes);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("brk_end:3")]
    [InlineData("brk_end:x:1")]
    [InlineData("brk_end:-3:1")]
    [InlineData("brk_end:3:1:2")]
    [InlineData("approve:3:15")]
    public void InvalidCallbackIsRejected(string? data) =>
        Assert.False(BreakCallback.TryParse(data, out _, out _));

    [Fact]
    public void ButtonOfTheBreakEndsOnlyThatBreak()
    {
        var rule = BreakRule.Default;
        var state = BreakState.Empty with { BreakStartedUtc = Start, BreakEndsUtc = Start.AddMinutes(10) };
        Assert.True(BreakCallback.TryParse(BreakCallback.Format(3, Start.AddMinutes(-60)), out _, out var oldStart));
        Assert.Equal(ParentEndOutcome.OtherBreak, BreakPlanner.EndByParent(rule, state, Start.AddMinutes(4), oldStart).Outcome);
        Assert.True(BreakCallback.TryParse(BreakCallback.Format(3, Start), out _, out var thisStart));
        Assert.Equal(ParentEndOutcome.Ended, BreakPlanner.EndByParent(rule, state, Start.AddMinutes(4), thisStart).Outcome);
    }

    [Fact]
    public void StatusLines()
    {
        var zone = TimeZoneInfo.Utc;
        var running = new BreakStatus(3, "Kid", BreakRule.Default, 45, Start, Start.AddMinutes(10));
        Assert.Equal("• Kid: Pause bis 15:10 Uhr", BreakTelegramTexts.Line(running, "Kid", Start.AddMinutes(1), zone));

        var counting = new BreakStatus(3, "Kid", BreakRule.Default, 33, null, null);
        Assert.Equal("• Kid: Pause in 12 Minuten (33 von 45 Minuten Nutzung)", BreakTelegramTexts.Line(counting, "Kid", Start, zone));

        var oneLeft = counting with { ContinuousUseMinutes = 44 };
        Assert.Equal("• Kid: Pause in 1 Minute (44 von 45 Minuten Nutzung)", BreakTelegramTexts.Line(oneLeft, "Kid", Start, zone));

        // even-break-pacing D10: the line counts to the Break Point of the plan.
        var paced = counting with { BreakPointMinutes = 40 };
        Assert.Equal("• Kid: Pause in 7 Minuten (33 von 40 Minuten Nutzung)", BreakTelegramTexts.Line(paced, "Kid", Start, zone));

        var off = counting with { Rule = BreakRule.Default with { Enabled = false } };
        Assert.Equal("• Kid: Pausen sind aus", BreakTelegramTexts.Line(off, "Kid", Start, zone));
    }

    [Fact]
    public void NoticeNamesTheUserAndTheEnd() =>
        Assert.Equal("⏸️ *Pause gestartet*\nKid hat 10 Minuten Pause, bis 15:10 Uhr.",
            BreakTelegramTexts.Notice("Kid", Start, Start.AddMinutes(10), TimeZoneInfo.Utc));
}

using ParentalControl.Domain.Categories;

namespace ParentalControl.Domain.Tests;

/// <summary>
/// Change category-break-messages, task 1.1 (design D4): the texts of a Resume Lock name the end of a Category Break if
/// that break is the only reason of each exe. Spec: category-limits "Messages, event and alert of a Resume Lock".
/// </summary>
public class ResumeLockTextsTests
{
    private static readonly TimeZoneInfo Berlin = TimeZoneInfo.FindSystemTimeZoneById(OperatingSystem.IsWindows() ? "W. Europe Standard Time" : "Europe/Berlin");

    // 14:05 in Berlin on 2026-12-03 (UTC+1).
    private static readonly DateTime End = new(2026, 12, 3, 13, 5, 0, DateTimeKind.Utc);

    private static ResumeLockExeReason InBreak(AppCategory category, DateTime end) => new(false, category, end);

    [Fact]
    public void Only_a_Category_Break_gives_its_end()
    {
        var end = ResumeLockTexts.BreakEnd([InBreak(AppCategory.Games, End)]);
        Assert.Equal(new ResumeLockBreakEnd(AppCategory.Games, End), end);
    }

    [Fact]
    public void More_than_one_break_gives_the_latest_end()
    {
        var end = ResumeLockTexts.BreakEnd([InBreak(AppCategory.Video, End.AddMinutes(10)), InBreak(AppCategory.Games, End)]);
        Assert.Equal(new ResumeLockBreakEnd(AppCategory.Video, End.AddMinutes(10)), end);
    }

    [Fact]
    public void No_time_left_or_a_block_gives_the_rest_of_the_day()
    {
        Assert.Null(ResumeLockTexts.BreakEnd([InBreak(AppCategory.Games, End), new ResumeLockExeReason(true, null, null)]));
        // An exe in a break that has no time left too: the lock stays after the break.
        Assert.Null(ResumeLockTexts.BreakEnd([new ResumeLockExeReason(true, AppCategory.Games, End)]));
    }

    [Fact]
    public void An_exe_without_a_reason_does_not_count()
    {
        var end = ResumeLockTexts.BreakEnd([new ResumeLockExeReason(false, null, null), InBreak(AppCategory.Games, End)]);
        Assert.Equal(new ResumeLockBreakEnd(AppCategory.Games, End), end);
        Assert.Null(ResumeLockTexts.BreakEnd([new ResumeLockExeReason(false, null, null)]));
        Assert.Null(ResumeLockTexts.BreakEnd([]));
    }

    [Fact]
    public void German_child_message_during_a_Category_Break()
    {
        var (title, body) = ResumeLockTexts.ChildMessage("de", new ResumeLockBreakEnd(AppCategory.Games, End), Berlin);
        Assert.Equal("Parental Control — Computer gesperrt", title);
        Assert.Equal("Du hast pausierte Programme immer wieder fortgesetzt. Darum bleibt der Computer bis zum Ende der Pause für Spiele um 14:05 Uhr gesperrt.", body);
    }

    [Fact]
    public void English_child_message_during_a_Category_Break()
    {
        var (title, body) = ResumeLockTexts.ChildMessage("en", new ResumeLockBreakEnd(AppCategory.Games, End), Berlin);
        Assert.Equal("Parental Control — Computer Locked", title);
        Assert.Equal("You resumed paused programs again and again. So the computer stays locked until the break for Games ends at 14:05.", body);
    }

    [Theory]
    [InlineData("de", "Du hast pausierte Programme immer wieder fortgesetzt. Darum bleibt der Computer heute gesperrt. Deine Eltern können die Sperre beenden.")]
    [InlineData("en", "You resumed paused programs again and again. So the computer stays locked today. Your parent can end the lock.")]
    public void Child_message_for_the_rest_of_the_day(string preset, string body) =>
        Assert.Equal(body, ResumeLockTexts.ChildMessage(preset, null, Berlin).Body);

    [Fact]
    public void Parent_alert_during_a_Category_Break()
    {
        var text = ResumeLockTexts.ParentAlert("Kid", "WIN-VM1", "TestGame.exe", new ResumeLockBreakEnd(AppCategory.Games, End), Berlin);
        Assert.Equal("Parental Control: Kid auf WIN-VM1 hat pausierte Programme immer wieder fortgesetzt (TestGame.exe). " +
                     "Die Sitzung bleibt bis zum Ende der Pause für Spiele um 14:05 Uhr gesperrt. Bonusminuten beenden die Sperre früher.", text);
    }

    [Fact]
    public void Parent_alert_for_the_rest_of_the_day()
    {
        var text = ResumeLockTexts.ParentAlert("Kid", "WIN-VM1", "TestGame.exe", null, Berlin);
        Assert.Equal("Parental Control: Kid auf WIN-VM1 hat pausierte Programme immer wieder fortgesetzt (TestGame.exe). " +
                     "Die Sitzung bleibt für den Rest des Tages gesperrt. Bonusminuten beenden die Sperre.", text);
    }
}

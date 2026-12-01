using ParentalControl.Domain.Breaks;
using ParentalControl.Domain.Categories;
using ParentalControl.Domain.Messages;

namespace ParentalControl.Domain.Tests.Breaks;

public class CategoryBreakTextsTests
{
    private static readonly TimeZoneInfo Berlin = TimeZoneInfo.FindSystemTimeZoneById(OperatingSystem.IsWindows() ? "W. Europe Standard Time" : "Europe/Berlin");

    // 15:00 in Berlin on 2026-12-01 (UTC+1).
    private static readonly DateTime Start = new(2026, 12, 1, 14, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void German_warning()
    {
        // Spec scenario "German warning".
        var message = CategoryBreakTexts.Warning("de", AppCategory.Games, 5);
        Assert.Equal("In 5 Minuten beginnt die Pause für Spiele. Speichere jetzt, was du gerade machst. Deine Programme bleiben offen.", message.Body);
        Assert.Equal("Parental Control — Pause", message.Title);
    }

    [Fact]
    public void German_warning_for_one_minute()
    {
        Assert.Equal("In 1 Minute beginnt die Pause für Spiele. Speichere jetzt, was du gerade machst. Deine Programme bleiben offen.",
            CategoryBreakTexts.Warning("de", AppCategory.Games, 1).Body);
    }

    [Fact]
    public void German_start()
    {
        // Spec scenario "German start".
        Assert.Equal("Pause für Spiele! Der Computer pausiert Spiele jetzt für 15 Minuten, bis 15:15 Uhr. Nichts wird geschlossen. Andere Programme kannst du weiter benutzen.",
            CategoryBreakTexts.Start("de", AppCategory.Games, Start, Start.AddMinutes(15), Berlin).Body);
    }

    [Fact]
    public void Start_after_a_time_zone_change_uses_the_Control_Time_Zone()
    {
        // Spec scenario "Break end after a time zone change": the message uses the zone that the caller passes.
        Assert.Contains("bis 15:15 Uhr", CategoryBreakTexts.Start("de", AppCategory.Games, Start, Start.AddMinutes(15), Berlin).Body);
    }

    [Fact]
    public void German_message_during_the_break()
    {
        // Spec scenario "German message during the break": the child starts a game at 15:05.
        Assert.Equal("Die Pause für Spiele dauert noch bis 15:15 Uhr (10 Minuten). Das Programm bleibt offen und läuft danach weiter.",
            CategoryBreakTexts.Running("de", AppCategory.Games, Start.AddMinutes(5), Start.AddMinutes(15), Berlin).Body);
    }

    [Fact]
    public void Running_message_in_the_last_seconds_says_one_minute()
    {
        Assert.Contains("(1 Minute)", CategoryBreakTexts.Running("de", AppCategory.Games, Start.AddMinutes(14.9), Start.AddMinutes(15), Berlin).Body);
    }

    [Fact]
    public void German_end()
    {
        // Spec scenario "German end".
        Assert.Equal("Die Pause für Spiele ist vorbei. Deine Programme laufen weiter.", CategoryBreakTexts.End("de", AppCategory.Games).Body);
    }

    [Fact]
    public void English_texts_use_the_English_names()
    {
        Assert.Equal("The break for Games starts in 1 minute. Please save your work. Your programs stay open.",
            CategoryBreakTexts.Warning("en", AppCategory.Games, 1).Body);
        Assert.Equal("Parental Control — Break", CategoryBreakTexts.End("en", AppCategory.Video).Title);
        Assert.Equal("The break for Video is over. Your programs continue.", CategoryBreakTexts.End("en", AppCategory.Video).Body);
    }

    [Fact]
    public void Each_text_says_that_the_programs_stay_open()
    {
        Assert.Contains("bleiben offen", CategoryBreakTexts.Warning("de", AppCategory.Video, 5).Body);
        Assert.Contains("Nichts wird geschlossen", CategoryBreakTexts.Start("de", AppCategory.Video, Start, Start.AddMinutes(5), Berlin).Body);
        Assert.Contains("bleibt offen", CategoryBreakTexts.Running("de", AppCategory.Video, Start, Start.AddMinutes(5), Berlin).Body);
        Assert.Contains("laufen weiter", CategoryBreakTexts.End("de", AppCategory.Video).Body);
    }

    [Theory]
    [InlineData("de", "Spiele: Pause bis 15:15")]
    [InlineData("en", "Games: break until 15:15")]
    public void Widget_line(string preset, string expected)
    {
        // Spec scenario "Widget during a Games break".
        Assert.Equal(expected, AgentTexts.CategoryBreakLine(AgentTexts.For(preset), AppCategory.Games, "15:15"));
    }

    [Fact]
    public void Telegram_notice_names_the_category_the_user_and_the_end()
    {
        Assert.Equal("⏸️ *Pause gestartet*\nPause für Spiele von Kid bis 15:15 Uhr.",
            CategoryBreakTelegramTexts.Notice("Kid", AppCategory.Games, Start.AddMinutes(15), Berlin));
        Assert.Equal("• Kid – Videos: Pause bis 15:15 Uhr", CategoryBreakTelegramTexts.Line("Kid", AppCategory.Video, Start.AddMinutes(15), Berlin));
        Assert.Equal("▶️ Pause für Spiele von Kid beenden", CategoryBreakTelegramTexts.EndButton("Kid", AppCategory.Games));
    }
}

public class CategoryBreakAgentLinesTests
{
    [Fact]
    public void Lines_name_each_category_of_the_answer()
    {
        var lines = AgentTexts.CategoryBreakLines(AgentTexts.For("de"), [("Games", "15:15"), ("Video", "16:00")]);
        Assert.Equal(["Spiele: Pause bis 15:15", "Videos: Pause bis 16:00"], lines);
    }

    [Fact]
    public void Unknown_category_System_and_empty_time_are_left_out()
    {
        var lines = AgentTexts.CategoryBreakLines(AgentTexts.For("en"), [("Later", "15:15"), ("System", "15:15"), ("Games", ""), ("Games", "15:15")]);
        Assert.Equal(["Games: break until 15:15"], lines);
    }

    [Fact]
    public void Tray_tooltip_adds_the_lines_and_keeps_the_limit()
    {
        Assert.Equal("Parental Control: noch 30 Minuten\nSpiele: Pause bis 15:15",
            AgentTexts.TrayTooltip("Parental Control: noch 30 Minuten", ["Spiele: Pause bis 15:15"]));
        var long_ = AgentTexts.TrayTooltip("Parental Control: noch 30 Minuten", ["Spiele: Pause bis 15:15", "Videos: Pause bis 16:00"]);
        Assert.Equal(AgentTexts.TrayTooltipMaxLength, long_.Length);
        Assert.Equal("x", AgentTexts.TrayTooltip("x", []));
    }
}

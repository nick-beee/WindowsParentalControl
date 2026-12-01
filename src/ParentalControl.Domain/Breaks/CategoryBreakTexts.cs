using ParentalControl.Domain.Categories;
using ParentalControl.Domain.Messages;

namespace ParentalControl.Domain.Breaks;

/// <summary>A session message of a Category Break: the title and the body.</summary>
public sealed record CategoryBreakMessage(string Title, string Body);

/// <summary>
/// The session messages of a Category Break (change <c>category-breaks</c>, design D6): fixed texts of the Language
/// Preset in <see cref="SessionTexts"/> (<c>cbreak_warn</c>, <c>cbreak_start</c>, <c>cbreak_running</c>,
/// <c>cbreak_end</c>) with the title <c>break_title</c>. <c>{name}</c> is the name of the category in the preset,
/// <c>{break_end}</c> the end in the Control Time Zone as <c>HH:mm</c>, and <c>{minutes}</c> is rounded up.
/// </summary>
public static class CategoryBreakTexts
{
    public static CategoryBreakMessage Warning(string? preset, AppCategory category, int minutesLeft)
    {
        var texts = SessionTexts.For(preset);
        return Message(texts, texts.Format("cbreak_warn", ("name", Name(category, texts)), ("minutes", Math.Max(1, minutesLeft))));
    }

    public static CategoryBreakMessage Start(string? preset, AppCategory category, DateTime startUtc, DateTime endUtc, TimeZoneInfo zone)
    {
        var texts = SessionTexts.For(preset);
        return Message(texts, texts.Format("cbreak_start",
            ("name", Name(category, texts)),
            ("minutes", BreakPlanner.MinutesLeft(startUtc, endUtc)),
            ("break_end", BreakTexts.EndText(endUtc, zone))));
    }

    /// <summary>The message during the Category Break: its end and the remaining minutes (at least 1).</summary>
    public static CategoryBreakMessage Running(string? preset, AppCategory category, DateTime nowUtc, DateTime endUtc, TimeZoneInfo zone)
    {
        var texts = SessionTexts.For(preset);
        return Message(texts, texts.Format("cbreak_running",
            ("name", Name(category, texts)),
            ("minutes", Math.Max(1, BreakPlanner.MinutesLeft(nowUtc, endUtc))),
            ("break_end", BreakTexts.EndText(endUtc, zone))));
    }

    public static CategoryBreakMessage End(string? preset, AppCategory category)
    {
        var texts = SessionTexts.For(preset);
        return Message(texts, texts.Format("cbreak_end", ("name", Name(category, texts))));
    }

    private static string Name(AppCategory category, TextSet texts) => CategoryNames.For(category, texts.Preset);

    private static CategoryBreakMessage Message(TextSet texts, string body) => new(texts["break_title"], body);
}

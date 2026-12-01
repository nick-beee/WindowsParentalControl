using ParentalControl.Domain.Categories;
using ParentalControl.Domain.Messages;

namespace ParentalControl.Domain.Breaks;

/// <summary>
/// The Telegram texts of the Category Breaks for the parent (change <c>category-breaks</c>, design D8, D9). They are
/// German for each Language Preset, as the other parent texts. The caller escapes the user name for the markup
/// (Markdown on the PC, HTML on the Policy Server).
/// </summary>
public static class CategoryBreakTelegramTexts
{
    private static string Category(AppCategory category) => CategoryNames.For(category, LanguagePreset.De);

    /// <summary>The line of a running Category Break in <c>/break</c>.</summary>
    public static string Line(string name, AppCategory category, DateTime endUtc, TimeZoneInfo zone) =>
        $"• {name} – {Category(category)}: Pause bis {BreakTexts.EndText(endUtc, zone)} Uhr";

    /// <summary>The notice at a Category Break start (setting <c>telegram_notify_break</c>).</summary>
    public static string Notice(string name, AppCategory category, DateTime endUtc, TimeZoneInfo zone, TelegramMarkup? markup = null) =>
        $"⏸️ {(markup ?? TelegramMarkup.Markdown).Bold("Pause gestartet")}\n" +
        $"Pause für {Category(category)} von {name} bis {BreakTexts.EndText(endUtc, zone)} Uhr.";

    /// <summary>The button that ends one Category Break.</summary>
    public static string EndButton(string username, AppCategory category) => $"▶️ Pause für {Category(category)} von {username} beenden";

    /// <summary>The short button of the notice.</summary>
    public static string NoticeButton() => "▶️ Pause beenden";

    public static string Ended(string name, AppCategory category) =>
        $"✅ Die Pause für {Category(category)} von {name} ist beendet. Die Programme laufen weiter.";
}

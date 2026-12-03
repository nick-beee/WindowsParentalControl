using ParentalControl.Domain.Breaks;
using ParentalControl.Domain.Messages;

namespace ParentalControl.Domain.Categories;

/// <summary>
/// The reasons of one exe of a Resume Lock to stay suspended (change <c>category-break-messages</c>, design D4).
/// </summary>
/// <param name="NoTimeLeftOrBlocked">The exe has no time left under its limit of the day, or it is a Blocked Program.</param>
/// <param name="BreakCategory">The category of the running Category Break of the exe, or null.</param>
/// <param name="BreakEndsUtc">The end of that Category Break, or null.</param>
public sealed record ResumeLockExeReason(bool NoTimeLeftOrBlocked, AppCategory? BreakCategory, DateTime? BreakEndsUtc);

/// <summary>The Category Break whose end also ends a Resume Lock.</summary>
public sealed record ResumeLockBreakEnd(AppCategory Category, DateTime EndsUtc);

/// <summary>
/// The texts of a Resume Lock: the session message to the child and the alert to the parent (change
/// <c>category-break-messages</c>, design D4). If a Category Break is the only reason of each exe that still has a reason,
/// the Resume Lock ends with that break, and the texts name its category and its end. Else they say "for the rest of the day".
/// </summary>
public static class ResumeLockTexts
{
    /// <summary>
    /// The Category Break that ends the Resume Lock, or null if the lock stays for the rest of the day. An exe without a
    /// reason does not count. An exe without time left or a Blocked Program gives null. With more than one break, the
    /// latest end.
    /// </summary>
    public static ResumeLockBreakEnd? BreakEnd(IEnumerable<ResumeLockExeReason> reasons)
    {
        ResumeLockBreakEnd? latest = null;
        foreach (var reason in reasons)
        {
            if (reason.NoTimeLeftOrBlocked)
                return null;
            if (reason.BreakCategory is not { } category || reason.BreakEndsUtc is not { } end)
                continue;
            if (latest is null || end > latest.EndsUtc)
                latest = new ResumeLockBreakEnd(category, end);
        }
        return latest;
    }

    /// <summary>The session message of the Resume Lock in the Language Preset: the title and the body.</summary>
    public static (string Title, string Body) ChildMessage(string? preset, ResumeLockBreakEnd? end, TimeZoneInfo zone)
    {
        var texts = SessionTexts.For(preset);
        var body = end is null
            ? texts["resume_lock_body"]
            : texts.Format("resume_lock_break_body",
                ("name", CategoryNames.For(end.Category, texts.Preset)),
                ("break_end", BreakTexts.EndText(end.EndsUtc, zone)));
        return (texts["resume_lock_title"], body);
    }

    /// <summary>
    /// The parent alert at the start of a Resume Lock. It is German for each Language Preset (remove-indonesian-texts,
    /// design D3). The caller escapes the markup of the Alert Channel.
    /// </summary>
    public static string ParentAlert(string username, string machine, string exes, ResumeLockBreakEnd? end, TimeZoneInfo zone)
    {
        var head = $"Parental Control: {username} auf {machine} hat pausierte Programme immer wieder fortgesetzt ({exes}). ";
        return end is null
            ? head + "Die Sitzung bleibt für den Rest des Tages gesperrt. Bonusminuten beenden die Sperre."
            : head + $"Die Sitzung bleibt bis zum Ende der Pause für {CategoryNames.For(end.Category, LanguagePreset.De)} " +
                     $"um {BreakTexts.EndText(end.EndsUtc, zone)} Uhr gesperrt. Bonusminuten beenden die Sperre früher.";
    }
}

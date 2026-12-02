namespace ParentalControl.Domain.Messages;

/// <summary>
/// The markup of a Telegram text. The bot of the PC sends Telegram Markdown (<see cref="Markdown"/>). The bot of the
/// Policy Server sends HTML (<see cref="Html"/>), and it sends a text again as <see cref="Plain"/> text after Telegram
/// refused the HTML (server-telegram, design D6 and Risks). The templates in <see cref="ParentTelegramTexts"/> take a
/// markup, so the PC and the server use the same words.
/// </summary>
/// <remarks>
/// A template puts each value from a user, an exe or a device through <see cref="Escape"/>. <see cref="Bold"/>,
/// <see cref="Italic"/> and <see cref="Code"/> take a text that is escaped already or that is a constant of the
/// template. A constant of a template never contains <c>&lt;</c>, <c>&gt;</c> or <c>&amp;</c>. A value from outside
/// in a code span goes through <see cref="CodeText"/>, not through <see cref="Escape"/> and <see cref="Code"/>:
/// legacy Markdown does not remove a <c>\</c> escape inside a code span, so <c>Game\_x64.exe</c> shows the backslash.
/// </remarks>
public abstract class TelegramMarkup
{
    /// <summary>Telegram Markdown (the legacy mode "Markdown"), as the bot of the PC sends it.</summary>
    public static TelegramMarkup Markdown { get; } = new MarkdownMarkup();

    /// <summary>Telegram HTML (the mode "HTML"), as the bot of the Policy Server sends it.</summary>
    public static TelegramMarkup Html { get; } = new HtmlMarkup();

    /// <summary>Plain text without a parse mode: no markup and no escape.</summary>
    public static TelegramMarkup Plain { get; } = new PlainMarkup();

    /// <summary>The value of <c>parse_mode</c> for the Bot API, or null for plain text.</summary>
    public abstract string? ParseMode { get; }

    /// <summary>Makes a value from outside safe for this markup: it shows as text and makes no markup.</summary>
    public abstract string Escape(string? text);

    public abstract string Bold(string inner);

    public abstract string Italic(string inner);

    public abstract string Code(string inner);

    /// <summary>A value from outside as a code span: it shows as text, without a visible escape, and makes no markup.</summary>
    public abstract string CodeText(string? text);

    private sealed class MarkdownMarkup : TelegramMarkup
    {
        public override string? ParseMode => "Markdown";

        public override string Escape(string? text) =>
            string.IsNullOrEmpty(text) ? "" : text.Replace("_", "\\_").Replace("*", "\\*").Replace("[", "\\[").Replace("`", "\\`");

        public override string Bold(string inner) => "*" + inner + "*";

        public override string Italic(string inner) => "_" + inner + "_";

        public override string Code(string inner) => "`" + inner + "`";

        // Inside a code span legacy Markdown shows each character as it is and has no escape. Only a backtick ends
        // the span, so it becomes an apostrophe.
        public override string CodeText(string? text) => Code((text ?? "").Replace('`', '\''));
    }

    private sealed class HtmlMarkup : TelegramMarkup
    {
        public override string? ParseMode => "HTML";

        // Telegram HTML needs only these three; a value never goes into an attribute.
        public override string Escape(string? text) =>
            string.IsNullOrEmpty(text) ? "" : text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

        public override string Bold(string inner) => "<b>" + inner + "</b>";

        public override string Italic(string inner) => "<i>" + inner + "</i>";

        public override string Code(string inner) => "<code>" + inner + "</code>";

        public override string CodeText(string? text) => Code(Escape(text));
    }

    private sealed class PlainMarkup : TelegramMarkup
    {
        public override string? ParseMode => null;

        public override string Escape(string? text) => text ?? "";

        public override string Bold(string inner) => inner;

        public override string Italic(string inner) => inner;

        public override string Code(string inner) => inner;

        public override string CodeText(string? text) => text ?? "";
    }
}

using System.Globalization;
using ParentalControl.Core.Data;
using ParentalControl.Domain.PolicySync;

namespace ParentalControl.Core.ServerSync;

/// <summary>
/// The English texts of Server Mode for the Admin app (central-policy-server, spec "Server status in the Admin app",
/// design D9, D12): the status lines (the mode, the server address, the last contact, the applied revision, the last
/// error, and whether the server removed the PC) and the text above the read-only policy editors. The service writes
/// the status columns of <c>server_link</c>; the Admin app reads the row again at each refresh. The local web admin and
/// Telegram use the German texts of <see cref="ServerModeTexts"/>.
/// </summary>
public static class ServerLinkStatus
{
    /// <summary>The sentence that names the server that manages this PC.</summary>
    public static string Managed(string serverUrl) => $"The Policy Server {serverUrl} manages this PC.";

    // ── server-telegram (design D11, D14): the Telegram section of the Admin app in Server Mode ──

    /// <summary>The text of the Telegram section in Server Mode.</summary>
    public const string TelegramOnServer =
        "In Server Mode the Telegram bot runs on the Policy Server. This PC sends no request to Telegram. " +
        "Set up the bot and the Parent Chat in the web admin of the server.";

    /// <summary>The line while the server named no Telegram support in its last answer.</summary>
    public const string ServerHasNoTelegram = "The server has no Telegram support. Update the server.";

    /// <summary>The line next to "Move bot to server" while the PC has a local token.</summary>
    public const string LocalTokenUnused =
        "This PC still has a local bot token. It does not use it while it is connected to the server. " +
        "\"Move bot to server\" offers it to the server; then confirm it in the web admin of the server.";

    /// <summary>The text after an answer to "Move bot to server".</summary>
    public static string BotOffer(BotOfferOutcome outcome, string? error) => outcome switch
    {
        BotOfferOutcome.Moved => "The server took the bot token. Confirm it in the web admin of the server (\"Übernehmen\"), " +
                                 "then bind the Parent Chat there. This PC has no local bot token now.",
        BotOfferOutcome.ServerHasBot => "The server already uses its own Telegram bot. This PC does not use its local bot while it is connected to the server.",
        BotOfferOutcome.TokenRefused => "Telegram refused the local bot token. The server did not take it.",
        BotOfferOutcome.NoTelegramOnServer => ServerHasNoTelegram,
        BotOfferOutcome.NoLocalToken => "This PC has no local bot token.",
        BotOfferOutcome.NotPaired => "This PC is not connected to a server.",
        _ => "The bot could not move to the server: " + (error ?? "no answer") + ". The local token stays unused.",
    };

    /// <summary>The warning before an unpair (design D11).</summary>
    public const string UnpairTelegramWarning =
        "After the unpair this PC uses its local Telegram bot again. Do not use the bot token of the server, or both get Telegram error 409.";

    /// <summary>The text of the read-only policy editors of the Admin app in Server Mode (design D12).</summary>
    public static string ReadOnlyEditors(string serverUrl) =>
        Managed(serverUrl) + " Change the limits, the schedules, the exceptions, the breaks and the messages in the web admin of the Policy Server. "
        + "You can still change the Bonus Minutes, the time zone, Telegram, the sign-in (TOTP) and the data folder here.";

    /// <summary>The status text of <paramref name="link"/> (null: Local Mode). Times show in <paramref name="zone"/>.</summary>
    public static string Describe(ServerLink? link, DateTime nowUtc, TimeZoneInfo zone)
    {
        if (link is null)
            return "Mode: Local Mode. Change the policy of this PC here and in the local web admin.";

        var lines = new List<string>
        {
            "Mode: Server Mode. " + Managed(link.ServerUrl),
            $"Address: {link.ServerUrl}",
            $"Device ID: {link.DeviceId}",
            "Last contact: " + (link.LastContactUtc is { } contact ? $"{Format(contact, zone)} ({Ago(contact, nowUtc)})" : "none yet"),
            "Applied revision: " + (link.AppliedRevision > 0
                ? link.AppliedRevision.ToString(CultureInfo.InvariantCulture) + (link.AppliedAtUtc is { } applied ? $" (on {Format(applied, zone)})" : string.Empty)
                : "none yet"),
            "Last error: " + (string.IsNullOrWhiteSpace(link.LastError) ? "none" : link.LastError),
            "Certificate: " + (link.TlsPin is null ? "trusted by Windows" : "confirmed fingerprint (pin)"),
            "Fingerprint of the Server Signing Key: " + KeyFingerprint.Of(link.ServerKey),
        };
        if (link.PairedAtUtc is { } paired)
            lines.Add($"Connected since: {Format(paired, zone)}");
        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>The line under the button "Disconnect from server" after a Pairing, with the applied revision.</summary>
    public static string Connected(long appliedRevision) =>
        appliedRevision > 0
            ? $"Connected. Revision {appliedRevision.ToString(CultureInfo.InvariantCulture)} is applied."
            : "Connected. No revision is applied yet.";

    // ── category-breaks (ADR 0017): the policy features between the PC and the server ──

    /// <summary>The line after the PC refused a revision because it needs a feature that this PC does not know.</summary>
    public const string RevisionNeedsNewerVersion =
        "The last revision of the server needs a newer version of Parental Control on this PC. " +
        "Update this PC. Until then it keeps the applied policy.";

    /// <summary>The line while the server does not name the feature category_breaks and this PC has a Category Break Rule.</summary>
    public const string ServerHasNoCategoryBreaks =
        "The server does not know category breaks. Update the server. This PC keeps its category breaks.";

    /// <summary>
    /// The warnings about the policy features (category-breaks, ADR 0017), one per line, or an empty text.
    /// </summary>
    /// <param name="link">The server link, or null in Local Mode.</param>
    /// <param name="serverFeatures">The features that the server named in its last answer (<c>server_link.server_features</c>).</param>
    /// <param name="hasCategoryBreakRule">True if this PC stores a Category Break Rule that is on.</param>
    public static string FeatureWarnings(ServerLink? link, IReadOnlyCollection<string> serverFeatures, bool hasCategoryBreakRule)
    {
        if (link is null) return string.Empty;
        var lines = new List<string>();
        if (link.LastError?.StartsWith(nameof(PolicyRevisionRefusal.UnknownFeature) + ":", StringComparison.Ordinal) == true)
            lines.Add(RevisionNeedsNewerVersion);
        if (hasCategoryBreakRule && link.LastContactUtc is not null && !serverFeatures.Contains(TelegramRoutes.FeatureCategoryBreaks))
            lines.Add(ServerHasNoCategoryBreaks);
        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>The warning after the server removed the PC (HTTP 410, design D9), or null.</summary>
    public static string? RemovedWarning(ServerLink? link) =>
        link is { RemovedByServer: true }
            ? "The server removed this PC. The PC keeps the last applied policy and stays in Server Mode. " +
              "Select \"Disconnect from server\" to manage it here again, or connect it again after that."
            : null;

    private static string Format(DateTime utc, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    private static string Ago(DateTime utc, DateTime nowUtc)
    {
        var span = nowUtc - utc;
        if (span < TimeSpan.FromMinutes(1))
            return "just now";
        if (span < TimeSpan.FromHours(1))
            return (int)span.TotalMinutes == 1 ? "1 minute ago" : $"{(int)span.TotalMinutes} minutes ago";
        if (span < TimeSpan.FromDays(2))
            return (int)span.TotalHours == 1 ? "1 hour ago" : $"{(int)span.TotalHours} hours ago";
        return $"{(int)span.TotalDays} days ago";
    }
}

using System.Globalization;
using ParentalControl.Core.Data;
using ParentalControl.Domain.PolicySync;

namespace ParentalControl.Core.ServerSync;

/// <summary>
/// The German status lines of Server Mode for the Admin app (central-policy-server, spec "Server status in the Admin
/// app", design D9, D12): the mode, the server address, the last contact, the applied revision, the last error, and
/// whether the server removed the PC. The service writes these columns of <c>server_link</c>; the Admin app reads the
/// row again at each refresh.
/// </summary>
public static class ServerLinkStatus
{
    /// <summary>The status text of <paramref name="link"/> (null: Local Mode). Times show in <paramref name="zone"/>.</summary>
    public static string Describe(ServerLink? link, DateTime nowUtc, TimeZoneInfo zone)
    {
        if (link is null)
            return "Modus: lokal. Die Richtlinie dieses PCs ändern Sie hier und in der lokalen Web-Verwaltung.";

        var lines = new List<string>
        {
            "Modus: Server-Modus. " + ServerModeTexts.Managed(link.ServerUrl),
            $"Adresse: {link.ServerUrl}",
            $"Geräte-ID: {link.DeviceId}",
            "Letzter Kontakt: " + (link.LastContactUtc is { } contact ? $"{Format(contact, zone)} ({Ago(contact, nowUtc)})" : "noch keiner"),
            "Angewendete Revision: " + (link.AppliedRevision > 0
                ? link.AppliedRevision.ToString(CultureInfo.InvariantCulture) + (link.AppliedAtUtc is { } applied ? $" (am {Format(applied, zone)})" : string.Empty)
                : "noch keine"),
            "Letzter Fehler: " + (string.IsNullOrWhiteSpace(link.LastError) ? "keiner" : link.LastError),
            "Zertifikat: " + (link.TlsPin is null ? "von Windows vertraut" : "bestätigter Fingerabdruck (Pin)"),
            "Fingerabdruck des Server-Signaturschlüssels: " + KeyFingerprint.Of(link.ServerKey),
        };
        if (link.PairedAtUtc is { } paired)
            lines.Add($"Verbunden seit: {Format(paired, zone)}");
        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>The line under the button "Vom Server trennen" after a Pairing, with the applied revision.</summary>
    public static string Connected(long appliedRevision) =>
        appliedRevision > 0
            ? $"Verbunden. Revision {appliedRevision.ToString(CultureInfo.InvariantCulture)} ist angewendet."
            : "Verbunden. Noch keine Revision ist angewendet.";

    /// <summary>The warning after the server removed the PC (HTTP 410, design D9), or null.</summary>
    public static string? RemovedWarning(ServerLink? link) =>
        link is { RemovedByServer: true }
            ? "Der Server hat diesen PC entfernt. Der PC behält die zuletzt angewendete Richtlinie und bleibt im Server-Modus. " +
              "Wählen Sie „Vom Server trennen“, um ihn wieder lokal zu verwalten, oder verbinden Sie ihn danach neu."
            : null;

    private static string Format(DateTime utc, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone).ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);

    private static string Ago(DateTime utc, DateTime nowUtc)
    {
        var span = nowUtc - utc;
        if (span < TimeSpan.FromMinutes(1))
            return "gerade eben";
        if (span < TimeSpan.FromHours(1))
            return (int)span.TotalMinutes == 1 ? "vor 1 Minute" : $"vor {(int)span.TotalMinutes} Minuten";
        if (span < TimeSpan.FromDays(2))
            return (int)span.TotalHours == 1 ? "vor 1 Stunde" : $"vor {(int)span.TotalHours} Stunden";
        return $"vor {(int)span.TotalDays} Tagen";
    }
}

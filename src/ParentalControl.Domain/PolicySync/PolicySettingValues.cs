using System.Globalization;
using System.Text.Json;
using ParentalControl.Domain.Messages;

namespace ParentalControl.Domain.PolicySync;

/// <summary>
/// The values of the request limit (<c>max_daily_requests</c>), the warning intervals (<c>alert_intervals</c>) and the
/// Language Preset (<c>language_preset</c>) in the settings of the web admin (server-settings-editor). The PC host and
/// the server host use the same checks, the same stored forms and the same values for a missing key. The error texts
/// are German, as the other texts of the web admin for the parent.
/// </summary>
/// <remarks>
/// Only the two settings routes check the values. A Policy Revision does not: an older stored value (for example
/// "15, 5, 1") must not stop a Pairing or the sync. The service reads each stored value with its own fallback.
/// </remarks>
public static class PolicySettingValues
{
    public const string AlertIntervalsKey = "alert_intervals";
    public const string MaxDailyRequestsKey = "max_daily_requests";
    public const string LanguagePresetKey = "language_preset";

    /// <summary>The warning intervals without a row (SettingsRepository and UsageMonitorWorker use the same value).</summary>
    public const string DefaultAlertIntervals = "15,5,1";

    /// <summary>The request limit without a row or with a stored value that is not a whole number of 0 or more.</summary>
    public const int DefaultMaxDailyRequests = 1;

    public const int MaxRequestsPerDay = 100;
    public const int MaxAlertMinutes = 1440;
    public const int MaxAlertCount = 10;

    public const string AlertIntervalsError =
        "Die Warnzeiten sind nicht gültig. Gib ganze Minuten von 1 bis 1440 ein, mit Komma getrennt, höchstens 10 Werte (zum Beispiel 15,5,1).";

    public const string MaxDailyRequestsError = "Die Zahl der Anfragen pro Tag muss eine ganze Zahl von 0 bis 100 sein.";

    public const string LanguagePresetError = "Die Sprache der Kindertexte muss \"de\" oder \"en\" sein.";

    /// <summary>
    /// Checks the warning intervals of the settings dialog. Spaces and empty entries are ignored. Each other entry must be
    /// a whole number of minutes from 1 to 1440, with at most 10 entries. An empty list is valid: no warnings.
    /// <paramref name="stored"/> is the stored form, for example "15,5,1".
    /// </summary>
    public static bool TryAlertIntervals(string? text, out string stored)
    {
        stored = string.Empty;
        if (text is null)
            return false;
        var entries = Entries(text);
        if (entries.Count > MaxAlertCount)
            return false;
        var minutes = new List<int>(entries.Count);
        foreach (var entry in entries)
        {
            if (!int.TryParse(entry, NumberStyles.None, CultureInfo.InvariantCulture, out var value) || value < 1 || value > MaxAlertMinutes)
                return false;
            minutes.Add(value);
        }
        stored = string.Join(",", minutes.Select(m => m.ToString(CultureInfo.InvariantCulture)));
        return true;
    }

    /// <summary>
    /// The warning intervals for the settings dialog: the default without a row, else the valid entries of the stored
    /// value in its order. So the dialog can always save the value that it read.
    /// </summary>
    public static string AlertIntervalsForDisplay(string? stored)
    {
        if (stored is null)
            return DefaultAlertIntervals;
        var minutes = Entries(stored)
            .Select(e => int.TryParse(e, NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : 0)
            .Where(m => m is >= 1 and <= MaxAlertMinutes)
            .Take(MaxAlertCount);
        return string.Join(",", minutes.Select(m => m.ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary>Checks the request limit of the settings dialog: a whole number from 0 (no requests) to 100.</summary>
    public static bool IsValidMaxDailyRequests(int value) => value is >= 0 and <= MaxRequestsPerDay;

    /// <summary>
    /// The request limit for the settings dialog, as the service reads it (SettingsRepository.GetMaxDailyRequests):
    /// a whole number of 0 or more, else 1. A value above 100 shows as 100.
    /// </summary>
    public static int MaxDailyRequestsForDisplay(string? stored) =>
        int.TryParse(stored, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value >= 0
            ? Math.Min(value, MaxRequestsPerDay)
            : DefaultMaxDailyRequests;

    /// <summary>Checks the Language Preset of the settings dialog: "de" or "en" (letter case and spaces ignored).</summary>
    public static bool TryLanguagePreset(string? text, out string preset)
    {
        preset = LanguagePreset.Normalize(text);
        return LanguagePreset.IsKnown(text);
    }

    /// <summary>
    /// Reads and checks the three values of a settings body (<c>maxDailyRequests</c>, <c>alertIntervals</c>,
    /// <c>languagePreset</c>). A missing field gives null; a field of the wrong JSON kind or with a bad value gives the
    /// German error of that field.
    /// </summary>
    public static SettingValuesInput Read(JsonElement root)
    {
        int? maxRequests = null;
        string? alertIntervals = null;
        string? preset = null;
        if (root.TryGetProperty("maxDailyRequests", out var max))
        {
            if (max.ValueKind != JsonValueKind.Number || !max.TryGetInt32(out var value) || !IsValidMaxDailyRequests(value))
                return SettingValuesInput.Refused(MaxDailyRequestsError);
            maxRequests = value;
        }
        if (root.TryGetProperty("alertIntervals", out var alerts))
        {
            if (alerts.ValueKind != JsonValueKind.String || !TryAlertIntervals(alerts.GetString(), out var stored))
                return SettingValuesInput.Refused(AlertIntervalsError);
            alertIntervals = stored;
        }
        if (root.TryGetProperty("languagePreset", out var language))
        {
            if (language.ValueKind != JsonValueKind.String || !TryLanguagePreset(language.GetString(), out var value))
                return SettingValuesInput.Refused(LanguagePresetError);
            preset = value;
        }
        return new SettingValuesInput(maxRequests, alertIntervals, preset, null);
    }

    private static List<string> Entries(string text) =>
        text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
}

/// <summary>
/// The checked values of a settings body in their stored forms, each null if the body does not have it, or the
/// <see cref="Error"/> of the first bad value.
/// </summary>
public sealed record SettingValuesInput(int? MaxDailyRequests, string? AlertIntervals, string? LanguagePreset, string? Error)
{
    public static SettingValuesInput Refused(string error) => new(null, null, null, error);
}

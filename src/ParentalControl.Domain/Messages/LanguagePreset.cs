namespace ParentalControl.Domain.Messages;

/// <summary>
/// A Language Preset: a named set of default child texts. It sets the language of the service messages,
/// the Session Agent and the child request page. It does not change the language of the admin UIs or of Telegram.
/// </summary>
public static class LanguagePreset
{
    public const string De = "de";
    public const string En = "en";

    /// <summary>The preset of a new install.</summary>
    public const string Default = De;

    public static IReadOnlyList<string> All { get; } = new[] { De, En };

    /// <summary>
    /// Returns the stored preset if it is known (letter case ignored), and <see cref="Default"/> for each other value,
    /// also for the removed preset "id" (<see cref="RetiredPreset"/>).
    /// </summary>
    public static string Normalize(string? stored)
    {
        var value = stored?.Trim().ToLowerInvariant();
        return value is not null && All.Contains(value) ? value : Default;
    }

    /// <summary>True if the stored value is a known preset (letter case and spaces ignored).</summary>
    public static bool IsKnown(string? stored)
    {
        var value = stored?.Trim().ToLowerInvariant();
        return value is not null && All.Contains(value);
    }
}

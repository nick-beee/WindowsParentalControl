using System.Security.Cryptography;
using System.Text;

namespace ParentalControl.Domain.Messages;

/// <summary>
/// The removed Language Preset "id" (change remove-indonesian-texts, design D1). The product keeps no Indonesian word,
/// so it keeps only a SHA-256 fingerprint of each earlier Indonesian default text. A stored text with such a
/// fingerprint is unedited: a preset switch and the start after the update replace it. The xUnit tests keep the
/// earlier texts and check each fingerprint.
/// </summary>
public static class RetiredPreset
{
    /// <summary>The stored value of the removed preset.</summary>
    public const string Indonesian = "id";

    // Lowercase hex SHA-256 of the UTF-8 bytes of the normalized text ("\r\n" to "\n", trimmed).
    private static readonly IReadOnlyDictionary<string, string> Fingerprints = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [ChildMessageKeys.LimitWarn] = "162a525b66450cf5e6e21dbc153b245bc1662500254794dc1bcd5d9c55050c7d",
        [ChildMessageKeys.CurfewWarn] = "53a9f24df0f9b862d297c566d9b3d2e35648e6e0e9a1103e3829e6e5dae3821a",
        [ChildMessageKeys.LimitReached] = "b3595a5190ab42db37806734a74822a38c3c5f05231a5fefcf99ee2e665d3f3a",
        [ChildMessageKeys.CurfewReached] = "ba18ef769fa38e811e79e434614132a968df8ee911211ab0869884d0b1339de0",
        [ChildMessageKeys.LoginDeniedLimit] = "100ec4f3f9a81edfc35ee806b656300971b4c55b1df7f44a1c1e8dc721054b52",
        [ChildMessageKeys.LoginDeniedCurfew] = "52e69ef532c45127b330741adfecb224aeeb677619cc36cc6fbb9ba7e0b1e33f",
        [ChildMessageKeys.RemoteLock] = "3ca687efc9cf9c4f49e6e87d5c57c304cf7822aa55249884d5a1e044f47a2757",
        [ChildMessageKeys.BonusGranted] = "fa77314a3c420832967996904f8bb50da9f3339ef6c30582c91ba549e4771a12",
        [ChildMessageKeys.CategoryWarn] = "61bcb03e66d51572eead7a4933f9b0d764d64b1349b67f355833fcba02809a98",
        [ChildMessageKeys.CategorySuspended] = "86ac8a19168a40651ffa5313b480faa75af30f3c932b5a70618582658f859fff",
        [ChildMessageKeys.BreakWarn] = "d93bff4b665967999dfcd8c5cc3d43691baffef9c28b4f528c8dd9a801821a6a",
        [ChildMessageKeys.BreakStart] = "23a8cc46487f1124ee6891f516b17640054bae4be49a4ce922fb6d23063e031a",
        [ChildMessageKeys.BreakRunning] = "52f24f3ae2d26baf7b41086c47c49613c688bd8852bac979f6978cc9506c55ad",
        [ChildMessageKeys.ProgramBlocked] = "ba2c9d6344eee9aece6ead9cda33c8d88df67f354abed73f6a8760a4c08c6b34",
        [ChildMessageKeys.PromptResponsePresets] = "c0ddc487883ec5b9e6a212dd06790878c02b566d1e1ba4332c2ab084b31b7088",
    };

    /// <summary>The keys that have a fingerprint of an earlier Indonesian default text.</summary>
    public static IEnumerable<string> Keys => Fingerprints.Keys;

    /// <summary>True if the text is the earlier Indonesian default text of the key.</summary>
    public static bool IsEarlierDefault(string key, string text) =>
        Fingerprints.TryGetValue(key, out var fingerprint) && Fingerprint(text) == fingerprint;

    /// <summary>
    /// The settings of a Policy Server without the removed preset: "id" becomes "de", and each earlier Indonesian
    /// default text becomes the default text of the resulting preset. An edited text stays. The server uses it for the
    /// settings that a PC sent at its Pairing and for each Policy Revision, so a server never sends "id" or an earlier
    /// Indonesian default text to a PC.
    /// </summary>
    public static SortedDictionary<string, string> NormalizeSettings(IEnumerable<KeyValuePair<string, string>> settings)
    {
        var result = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in settings)
            result[key] = value;
        if (result.TryGetValue(LanguagePresetKey, out var preset) && preset == Indonesian)
            result[LanguagePresetKey] = LanguagePreset.De;
        var defaults = MessageCatalog.Defaults(result.GetValueOrDefault(LanguagePresetKey));
        foreach (var key in Keys)
        {
            if (result.TryGetValue(key, out var text) && IsEarlierDefault(key, text))
                result[key] = defaults[key];
        }
        return result;
    }

    // The settings key of the Language Preset (SettingsRepository.KeyLanguagePreset, PolicySettings).
    private const string LanguagePresetKey = "language_preset";

    /// <summary>The fingerprint of a text: lowercase hex SHA-256 of the UTF-8 bytes of the normalized text.</summary>
    public static string Fingerprint(string text) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.Replace("\r\n", "\n").Trim())));
}

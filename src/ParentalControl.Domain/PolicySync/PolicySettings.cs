using System.Collections.Frozen;
using ParentalControl.Domain.Messages;

namespace ParentalControl.Domain.PolicySync;

/// <summary>
/// The allowlist of the <c>app_settings</c> keys that a Policy Revision can set (design D8). A revision with another
/// key is invalid as a whole: secrets (<c>totp_*</c>, <c>telegram_bot_token</c>, <c>admin_session_epoch</c>), the local
/// settings of the PC (<c>telegram_chat_id</c>, <c>data_folder_*</c>) and the internal flags are never in the policy.
/// </summary>
public static class PolicySettings
{
    // The same strings as the constants in ParentalControl.Core.Data.SettingsRepository. The Domain cannot reference
    // Core, so a source test (PolicySettingsTests) checks that each key exists there.
    private static readonly string[] PolicyKeys =
    [
        "alert_intervals",             // SettingsRepository.KeyAlertIntervals
        "max_daily_requests",          // SettingsRepository.KeyMaxDailyRequests
        "language_preset",             // SettingsRepository.KeyLanguagePreset
        "notify_blocked_telegram",     // SettingsRepository.KeyNotifyBlockedTelegram
        "telegram_notify_sign_in",     // SettingsRepository.KeyTelegramNotifySignIn
        "telegram_notify_sign_out",    // SettingsRepository.KeyTelegramNotifySignOut
        "telegram_notify_admin_logon", // SettingsRepository.KeyTelegramNotifyAdminLogon
        "telegram_notify_break",       // SettingsRepository.KeyTelegramNotifyBreak
        "probe_locks_enforced",        // SettingsRepository.KeyProbeLocksEnforced
    ];

    /// <summary>
    /// The allowed keys: the policy keys above and the child message keys of <see cref="ChildMessageKeys.All"/>
    /// (the <c>msg_*</c> keys and <c>prompt_response_presets</c>). The compare is ordinal and case-sensitive.
    /// </summary>
    public static IReadOnlySet<string> AllowedKeys { get; } =
        PolicyKeys.Concat(ChildMessageKeys.All).ToFrozenSet(StringComparer.Ordinal);

    public static bool IsAllowed(string key) => AllowedKeys.Contains(key);

    /// <summary>
    /// The guard key of a Policy Revision (ADR 0017, <see cref="PolicyFeatures"/>): the features that the PC must know.
    /// It is not in <see cref="AllowedKeys"/>: the server never stores it and its settings route refuses it, and the PC
    /// checks it in <see cref="PolicyRevisionCheck"/> and never stores it. A PC before ADR 0017 refuses it as a key outside
    /// its allowlist, so it keeps its last policy (fail closed).
    /// </summary>
    public const string RequiresKey = "policy_requires";
}

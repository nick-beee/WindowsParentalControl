using System.Text.RegularExpressions;
using ParentalControl.Domain.Messages;
using ParentalControl.Domain.PolicySync;

namespace ParentalControl.Domain.Tests.PolicySync;

public class PolicySettingsTests
{
    [Fact]
    public void Each_child_message_key_is_allowed()
    {
        foreach (var key in ChildMessageKeys.All)
            Assert.True(PolicySettings.IsAllowed(key), key);
    }

    [Theory]
    [InlineData("alert_intervals")]
    [InlineData("max_daily_requests")]
    [InlineData("language_preset")]
    [InlineData("notify_blocked_telegram")]
    [InlineData("telegram_notify_sign_in")]
    [InlineData("telegram_notify_sign_out")]
    [InlineData("telegram_notify_admin_logon")]
    [InlineData("telegram_notify_break")]
    [InlineData("probe_locks_enforced")]
    [InlineData("prompt_response_presets")]
    public void Policy_key_is_allowed(string key)
    {
        Assert.True(PolicySettings.IsAllowed(key));
    }

    [Theory]
    [InlineData("totp_secret")]
    [InlineData("totp_enabled")]
    [InlineData("totp_last_step")]
    [InlineData("telegram_bot_token")]
    [InlineData("telegram_chat_id")]
    [InlineData("admin_session_epoch")]
    [InlineData("data_folder_setup_lock")]
    [InlineData("ControlTimeZone")]
    [InlineData("ALERT_INTERVALS")] // the compare is case-sensitive
    [InlineData("")]
    public void Secret_or_local_key_is_not_allowed(string key)
    {
        Assert.False(PolicySettings.IsAllowed(key));
    }

    [Fact]
    public void Each_allowed_key_is_a_key_of_SettingsRepository()
    {
        var source = File.ReadAllText(Path.Combine(RepoRoot(), "src/ParentalControl.Core/Data/SettingsRepository.cs"));
        var literals = Regex.Matches(source, @"public const string Key\w+ = ""([a-z_]+)"";")
            .Select(m => m.Groups[1].Value)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var key in PolicySettings.AllowedKeys.Except(ChildMessageKeys.All))
            Assert.True(literals.Contains(key), $"'{key}' is not a key of SettingsRepository.");
    }

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "build.ps1")) && Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException($"Cannot find the repository above {AppContext.BaseDirectory}.");
    }
}

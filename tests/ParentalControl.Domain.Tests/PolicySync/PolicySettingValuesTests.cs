using ParentalControl.Domain.PolicySync;

namespace ParentalControl.Domain.Tests.PolicySync;

public class PolicySettingValuesTests
{
    [Theory]
    [InlineData("15,5,1", "15,5,1")]
    [InlineData(" 15, 5 ,1 ", "15,5,1")]
    [InlineData("10,5,", "10,5")]
    [InlineData("1440", "1440")]
    [InlineData("", "")]           // no warnings
    [InlineData(" , ", "")]
    [InlineData("1,2,3,4,5,6,7,8,9,10", "1,2,3,4,5,6,7,8,9,10")]
    public void Valid_warning_intervals_get_the_stored_form(string text, string stored)
    {
        Assert.True(PolicySettingValues.TryAlertIntervals(text, out var result));
        Assert.Equal(stored, result);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("abc")]
    [InlineData("15;5")]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("+5")]
    [InlineData("1441")]
    [InlineData("5.5")]
    [InlineData("99999999999")]
    [InlineData("1,2,3,4,5,6,7,8,9,10,11")]
    public void Invalid_warning_intervals_are_refused(string? text)
    {
        Assert.False(PolicySettingValues.TryAlertIntervals(text, out _));
    }

    [Theory]
    [InlineData(null, "15,5,1")]
    [InlineData("", "")]
    [InlineData("15, 5, 1", "15,5,1")]
    [InlineData("abc,10,0,2000,5", "10,5")]
    public void The_dialog_shows_the_valid_entries_of_the_stored_value(string? stored, string shown)
    {
        Assert.Equal(shown, PolicySettingValues.AlertIntervalsForDisplay(stored));
        // The dialog sends the shown value back, so it must pass the check.
        Assert.True(PolicySettingValues.TryAlertIntervals(shown, out _));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(100, true)]
    [InlineData(-1, false)]
    [InlineData(101, false)]
    public void Request_limit_is_from_0_to_100(int value, bool valid)
    {
        Assert.Equal(valid, PolicySettingValues.IsValidMaxDailyRequests(value));
    }

    [Theory]
    [InlineData(null, 1)]
    [InlineData("", 1)]
    [InlineData("x", 1)]
    [InlineData("-3", 1)]
    [InlineData("0", 0)]
    [InlineData("4", 4)]
    [InlineData("500", 100)]
    public void The_dialog_shows_the_request_limit_as_the_service_reads_it(string? stored, int shown)
    {
        Assert.Equal(shown, PolicySettingValues.MaxDailyRequestsForDisplay(stored));
    }

    [Theory]
    [InlineData("de", "de")]
    [InlineData("en", "en")]
    [InlineData(" EN ", "en")]
    public void German_and_English_are_valid_presets(string text, string preset)
    {
        Assert.True(PolicySettingValues.TryLanguagePreset(text, out var result));
        Assert.Equal(preset, result);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("id")] // remove-indonesian-texts: never again a preset
    [InlineData("fr")]
    public void Other_presets_are_refused(string? text)
    {
        Assert.False(PolicySettingValues.TryLanguagePreset(text, out _));
    }

    [Fact]
    public void The_keys_are_in_the_allowlist()
    {
        Assert.True(PolicySettings.IsAllowed(PolicySettingValues.AlertIntervalsKey));
        Assert.True(PolicySettings.IsAllowed(PolicySettingValues.MaxDailyRequestsKey));
        Assert.True(PolicySettings.IsAllowed(PolicySettingValues.LanguagePresetKey));
    }
}

using ParentalControl.Domain.Messages;

namespace ParentalControl.Domain.Tests.Messages;

public class PresetSwitchTests
{
    private static Dictionary<string, string?> Stored(string preset) =>
        ChildMessageKeys.All.ToDictionary(k => k, k => (string?)MessageCatalog.Defaults(preset)[k]);

    [Fact]
    public void MissingEmptyAndWhiteSpaceTextsAreWritten()
    {
        var stored = new Dictionary<string, string?>
        {
            [ChildMessageKeys.LimitWarn] = "",
            [ChildMessageKeys.CurfewWarn] = "   ",
            [ChildMessageKeys.RemoteLock] = null,
        };
        var plan = PresetSwitch.Plan(stored, "de");
        Assert.Equal(ChildMessageKeys.All.Count, plan.Writes.Count);
        Assert.Empty(plan.Kept);
        Assert.Equal(MessageCatalog.Defaults("de")[ChildMessageKeys.LimitWarn], plan.Writes[ChildMessageKeys.LimitWarn]);
    }

    [Fact]
    public void IndonesianDefaultIsReplacedByGerman()
    {
        var plan = PresetSwitch.Plan(EarlierIndonesianDefaults.Stored(), "de");
        Assert.Equal(MessageCatalog.Defaults("de")[ChildMessageKeys.LimitReached], plan.Writes[ChildMessageKeys.LimitReached]);
        Assert.Equal(ChildMessageKeys.All.Count, plan.Writes.Count);
        Assert.Empty(plan.Kept);
    }

    [Fact]
    public void EnglishDefaultIsReplacedByGerman()
    {
        var plan = PresetSwitch.Plan(Stored("en"), "de");
        Assert.Equal(MessageCatalog.Defaults("de")[ChildMessageKeys.LimitReached], plan.Writes[ChildMessageKeys.LimitReached]);
        Assert.Empty(plan.Kept);
    }

    [Fact]
    public void EachEarlierIndonesianDefaultHasItsFingerprint()
    {
        Assert.Equal(ChildMessageKeys.All.OrderBy(k => k), RetiredPreset.Keys.OrderBy(k => k));
        foreach (var (key, text) in EarlierIndonesianDefaults.Texts)
        {
            Assert.True(RetiredPreset.IsEarlierDefault(key, text), key);
            Assert.True(PresetSwitch.IsDefault(key, text), key);
        }
    }

    [Fact]
    public void AFingerprintMatchesOnlyItsOwnKey() =>
        Assert.False(RetiredPreset.IsEarlierDefault(ChildMessageKeys.RemoteLock,
            EarlierIndonesianDefaults.Texts[ChildMessageKeys.LimitReached]));

    [Fact]
    public void AChangedIndonesianTextIsEdited()
    {
        var edited = EarlierIndonesianDefaults.Texts[ChildMessageKeys.RemoteLock] + "!";
        Assert.False(PresetSwitch.IsDefault(ChildMessageKeys.RemoteLock, edited));
    }

    [Fact]
    public void EarlierEnglishDefaultIsReplaced()
    {
        var stored = Stored("en");
        stored[ChildMessageKeys.LimitWarn] = "You have {minutes} minutes of daily screen time remaining. Please save your work.";
        var plan = PresetSwitch.Plan(stored, "de");
        Assert.Equal(MessageCatalog.Defaults("de")[ChildMessageKeys.LimitWarn], plan.Writes[ChildMessageKeys.LimitWarn]);
    }

    [Fact]
    public void EditedTextIsKept()
    {
        var stored = EarlierIndonesianDefaults.Stored();
        stored[ChildMessageKeys.RemoteLock] = "Abendessen!";
        var plan = PresetSwitch.Plan(stored, "de");
        Assert.False(plan.Writes.ContainsKey(ChildMessageKeys.RemoteLock));
        Assert.Equal(new[] { ChildMessageKeys.RemoteLock }, plan.Kept);
    }

    [Fact]
    public void PromptReasonsWithWindowsLineBreaksAreADefault()
    {
        var stored = EarlierIndonesianDefaults.Stored();
        stored[ChildMessageKeys.PromptResponsePresets] =
            EarlierIndonesianDefaults.Texts[ChildMessageKeys.PromptResponsePresets].Replace("\n", "\r\n") + "\r\n";
        var plan = PresetSwitch.Plan(stored, "de");
        Assert.Contains("Hausaufgaben", plan.Writes[ChildMessageKeys.PromptResponsePresets]);
    }

    [Fact]
    public void UpdateWritesMissingKeysAndEarlierDefaultsOnly()
    {
        var stored = Stored("en");
        stored.Remove(ChildMessageKeys.CategoryWarn);
        stored[ChildMessageKeys.LimitWarn] = "You have {minutes} minutes of daily screen time remaining. Please save your work.";
        stored[ChildMessageKeys.RemoteLock] = "Dinner!";
        stored[ChildMessageKeys.BonusGranted] = "";
        var plan = PresetSwitch.PlanUpdate(stored, "en");
        var en = MessageCatalog.Defaults("en");
        Assert.Equal(new[] { ChildMessageKeys.LimitWarn, ChildMessageKeys.CategoryWarn }.OrderBy(k => k), plan.Writes.Keys.OrderBy(k => k));
        Assert.Equal(en[ChildMessageKeys.LimitWarn], plan.Writes[ChildMessageKeys.LimitWarn]);
    }

    [Fact]
    public void UpdateOfEnglishInstallChangesNothing() =>
        Assert.Empty(PresetSwitch.PlanUpdate(Stored("en"), "en").Writes);

    [Fact]
    public void StartOfIndonesianInstallSwitchesToGerman()
    {
        var stored = EarlierIndonesianDefaults.Stored();
        stored[ChildMessageKeys.RemoteLock] = "Abendessen!";
        var plan = PresetSwitch.PlanStart("id", stored);
        Assert.Equal("de", plan.StorePreset);
        Assert.Equal(MessageCatalog.Defaults("de")[ChildMessageKeys.LimitReached], plan.Texts.Writes[ChildMessageKeys.LimitReached]);
        Assert.Equal(MessageCatalog.Defaults("de")[ChildMessageKeys.PromptResponsePresets], plan.Texts.Writes[ChildMessageKeys.PromptResponsePresets]);
        Assert.False(plan.Texts.Writes.ContainsKey(ChildMessageKeys.RemoteLock));
        Assert.Equal(new[] { ChildMessageKeys.RemoteLock }, plan.Texts.Kept);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("fr")]
    public void StartWithoutAKnownPresetStoresGerman(string? preset)
    {
        var plan = PresetSwitch.PlanStart(preset, new Dictionary<string, string?>());
        Assert.Equal("de", plan.StorePreset);
        Assert.Equal(ChildMessageKeys.All.Count, plan.Texts.Writes.Count);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("de")]
    [InlineData(" EN ")]
    public void StartOfAKnownPresetKeepsIt(string preset)
    {
        var plan = PresetSwitch.PlanStart(preset, Stored(LanguagePreset.Normalize(preset)));
        Assert.Null(plan.StorePreset);
        Assert.Empty(plan.Texts.Writes);
    }

    [Fact]
    public void StartOfEnglishInstallReplacesAnIndonesianDefault()
    {
        // An earlier Indonesian default is a default text of an earlier program version, so the update rule replaces it.
        var stored = Stored("en");
        stored[ChildMessageKeys.LimitReached] = EarlierIndonesianDefaults.Texts[ChildMessageKeys.LimitReached];
        var plan = PresetSwitch.PlanStart("en", stored);
        Assert.Null(plan.StorePreset);
        Assert.Equal(new[] { ChildMessageKeys.LimitReached }, plan.Texts.Writes.Keys);
        Assert.Equal(MessageCatalog.Defaults("en")[ChildMessageKeys.LimitReached], plan.Texts.Writes[ChildMessageKeys.LimitReached]);
    }

    [Fact]
    public void NormalizeSettingsReplacesTheRemovedPresetAndItsDefaults()
    {
        var settings = new Dictionary<string, string>
        {
            ["language_preset"] = "id",
            [ChildMessageKeys.LimitWarn] = EarlierIndonesianDefaults.Texts[ChildMessageKeys.LimitWarn],
            [ChildMessageKeys.RemoteLock] = "Eigener Text der Eltern",
            ["alert_intervals"] = "15,5,1",
        };
        var result = RetiredPreset.NormalizeSettings(settings);
        Assert.Equal("de", result["language_preset"]);
        Assert.Equal(MessageCatalog.Defaults("de")[ChildMessageKeys.LimitWarn], result[ChildMessageKeys.LimitWarn]);
        Assert.Equal("Eigener Text der Eltern", result[ChildMessageKeys.RemoteLock]);
        Assert.Equal("15,5,1", result["alert_intervals"]);
    }

    [Fact]
    public void NormalizeSettingsKeepsAnEnglishPreset()
    {
        var settings = new Dictionary<string, string>
        {
            ["language_preset"] = "en",
            [ChildMessageKeys.LimitWarn] = EarlierIndonesianDefaults.Texts[ChildMessageKeys.LimitWarn],
        };
        var result = RetiredPreset.NormalizeSettings(settings);
        Assert.Equal("en", result["language_preset"]);
        Assert.Equal(MessageCatalog.Defaults("en")[ChildMessageKeys.LimitWarn], result[ChildMessageKeys.LimitWarn]);
    }
}

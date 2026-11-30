using ParentalControl.Domain.Messages;

namespace ParentalControl.Domain.Tests.Messages;

public class LanguagePresetTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("fr")]
    [InlineData("id")]
    [InlineData(" ID ")]
    public void UnknownValueGivesGerman(string? stored) =>
        Assert.Equal("de", LanguagePreset.Normalize(stored));

    [Theory]
    [InlineData("EN", "en")]
    [InlineData(" en ", "en")]
    [InlineData("de", "de")]
    public void KnownValueIgnoresLetterCase(string stored, string expected) =>
        Assert.Equal(expected, LanguagePreset.Normalize(stored));

    [Fact]
    public void ThePresetsAreGermanAndEnglish() => Assert.Equal(new[] { "de", "en" }, LanguagePreset.All);

    [Theory]
    [InlineData("de", true)]
    [InlineData(" EN ", true)]
    [InlineData("id", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsKnownAcceptsGermanAndEnglishOnly(string? stored, bool expected) =>
        Assert.Equal(expected, LanguagePreset.IsKnown(stored));

    [Fact]
    public void DefaultIsGerman() => Assert.Equal("de", LanguagePreset.Default);
}

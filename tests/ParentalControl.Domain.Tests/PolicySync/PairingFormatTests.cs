using System.Security.Cryptography;
using ParentalControl.Domain.PolicySync;

namespace ParentalControl.Domain.Tests.PolicySync;

/// <summary>Design D6 (fingerprint) and D7 (Pairing Code), with fixed vectors.</summary>
public class PairingFormatTests
{
    // A P-256 SubjectPublicKeyInfo that openssl made. The fingerprint comes from Python (hashlib, base64.b32encode).
    private const string FixedSpki =
        "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEM4+H2SHoLzb5/XH4HHQmPW738+U7zaa4rjhgHCRUVxbHXYwM/ItTa4gghBt62QzAsVAR8QlGrU7UrkjS84ph8g==";

    [Fact]
    public void Fingerprint_of_a_fixed_key()
    {
        var spki = Convert.FromBase64String(FixedSpki);

        Assert.True(P256Signature.IsValidPublicKey(spki));
        Assert.Equal("TPJ4YIG3 BGK7ERLV 2CQTQJAI 2G6NYQNZ", KeyFingerprint.Of(spki));
    }

    [Theory]
    [InlineData("", "4OYMIQUY 7QOBJGX3 6TEJS35Z EQT24QPE")]
    [InlineData("abc", "XJ4BNP4P AHH6UQKB IDPF3LRC EOYAGYND")]
    public void Fingerprint_of_fixed_bytes(string input, string expected)
    {
        Assert.Equal(expected, KeyFingerprint.Of(System.Text.Encoding.ASCII.GetBytes(input)));
    }

    [Fact]
    public void Fingerprint_has_four_groups_of_eight()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        var groups = KeyFingerprint.Of(key.ExportSubjectPublicKeyInfo()).Split(' ');

        Assert.Equal(4, groups.Length);
        Assert.All(groups, g => Assert.Matches("^[A-Z2-7]{8}$", g));
    }

    [Fact]
    public void Pairing_code_from_fixed_bytes()
    {
        Assert.Equal("0123456789", PairingCode.Generate(b => { for (var i = 0; i < b.Length; i++) b[i] = (byte)i; }));
        Assert.Equal("ABCDEFGHJK", PairingCode.Generate(b => { for (var i = 0; i < b.Length; i++) b[i] = (byte)(10 + i); }));
        // Only the low 5 bits count: 0xFF gives 31 (Z), 0x20 gives 0.
        Assert.Equal("Z0Z0Z0Z0Z0", PairingCode.Generate(b => { for (var i = 0; i < b.Length; i++) b[i] = i % 2 == 0 ? (byte)0xFF : (byte)0x20; }));
    }

    [Fact]
    public void Random_pairing_code_has_ten_alphabet_characters()
    {
        for (var i = 0; i < 50; i++)
        {
            var code = PairingCode.Generate();
            Assert.Matches("^[0-9A-HJKMNP-TV-Z]{10}$", code);
            Assert.True(PairingCode.TryNormalize(code, out var normal));
            Assert.Equal(code, normal);
        }
    }

    [Theory]
    [InlineData("ABCDE-FGHJK", "ABCDEFGHJK")]
    [InlineData("abcde fghjk", "ABCDEFGHJK")]
    [InlineData(" a-b-c-d-e-f-g-h-j-k ", "ABCDEFGHJK")]
    [InlineData("iIlLoO0123", "1111000123")]
    [InlineData("XYZ01-MNPQR", "XYZ01MNPQR")]
    public void Typed_pairing_code_is_normalized(string input, string expected)
    {
        Assert.True(PairingCode.TryNormalize(input, out var code));
        Assert.Equal(expected, code);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ABCDE-FGHJ")] // 9 characters
    [InlineData("ABCDE-FGHJKM")] // 11 characters
    [InlineData("ABCDE-FGHJU")] // U is not in the alphabet
    [InlineData("ABCDE_FGHJK")] // an underscore
    [InlineData("ABCDÉFGHJK")]
    public void Bad_pairing_code_is_refused(string? input)
    {
        Assert.False(PairingCode.TryNormalize(input, out var code));
        Assert.Equal(string.Empty, code);
    }

    [Fact]
    public void Pairing_code_display_has_two_groups()
    {
        Assert.Equal("ABCDE-FGHJK", PairingCode.Display("abcdefghjk"));
        Assert.Throws<ArgumentException>(() => PairingCode.Display("ABC"));
    }
}

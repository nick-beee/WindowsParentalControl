using System.Security.Cryptography;

namespace ParentalControl.Domain.PolicySync;

/// <summary>
/// The format of a Pairing Code (design D7): 10 characters of Crockford Base32 (<c>0-9 A-Z</c> without I, L, O, U),
/// 50 random bits. The parent types it into the Admin app, so the parse ignores the letter case, hyphens and white
/// space, and it reads I and L as 1 and O as 0.
/// </summary>
public static class PairingCode
{
    public const int Length = 10;

    public const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    /// <summary>A Pairing Code is valid for this time after the server made it.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    /// <summary>The server refuses a Pairing Code after this many wrong tries in its time.</summary>
    public const int MaxWrongTries = 5;

    /// <summary>Makes a new random Pairing Code.</summary>
    public static string Generate() => Generate(RandomNumberGenerator.Fill);

    /// <summary>
    /// Makes a Pairing Code from <see cref="Length"/> bytes of <paramref name="fillRandom"/>. Each character takes the
    /// low 5 bits of one byte. 32 is a power of 2, so each character has the same probability.
    /// </summary>
    public static string Generate(Action<Span<byte>> fillRandom)
    {
        ArgumentNullException.ThrowIfNull(fillRandom);
        Span<byte> random = stackalloc byte[Length];
        fillRandom(random);
        Span<char> code = stackalloc char[Length];
        for (var i = 0; i < Length; i++)
            code[i] = Alphabet[random[i] & 31];
        return new string(code);
    }

    /// <summary>The form for the screen: two groups of 5 characters with a hyphen, for example <c>ABCDE-FGHJK</c>.</summary>
    public static string Display(string code)
    {
        if (!TryNormalize(code, out var normal))
            throw new ArgumentException("The Pairing Code is not valid.", nameof(code));
        return string.Concat(normal.AsSpan(0, 5), "-", normal.AsSpan(5));
    }

    /// <summary>
    /// Reads a typed Pairing Code. It ignores the letter case, hyphens and white space, and reads I and L as 1 and O
    /// as 0. It refuses U, each other character outside the alphabet, and a length that is not <see cref="Length"/>.
    /// </summary>
    public static bool TryNormalize(string? input, out string code)
    {
        code = string.Empty;
        if (input == null)
            return false;
        Span<char> result = stackalloc char[Length];
        var count = 0;
        foreach (var raw in input)
        {
            if (raw == '-' || char.IsWhiteSpace(raw))
                continue;
            var c = char.ToUpperInvariant(raw) switch
            {
                'I' or 'L' => '1',
                'O' => '0',
                var other => other,
            };
            if (Alphabet.IndexOf(c) < 0 || count == Length)
                return false;
            result[count++] = c;
        }
        if (count != Length)
            return false;
        code = new string(result);
        return true;
    }
}

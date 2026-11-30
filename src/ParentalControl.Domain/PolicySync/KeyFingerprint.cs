using System.Security.Cryptography;
using ParentalControl.Domain.AdminAccess;

namespace ParentalControl.Domain.PolicySync;

/// <summary>
/// The fingerprint of a public key (design D6): the first 20 bytes of SHA-256 of the DER SubjectPublicKeyInfo, in
/// Base32 of RFC 4648 (upper case, no padding). 20 bytes give 32 characters; the text has 4 groups of 8 characters,
/// with one space between two groups. The Admin app and the server web admin show it at the Pairing, and the parent
/// compares the two.
/// </summary>
public static class KeyFingerprint
{
    public const int HashBytes = 20;
    public const int GroupLength = 8;

    /// <summary>The fingerprint of a SubjectPublicKeyInfo, for example <c>ABCDEFGH IJKLMNOP QRSTUVWX YZ234567</c>.</summary>
    public static string Of(ReadOnlySpan<byte> subjectPublicKeyInfo)
    {
        var hash = SHA256.HashData(subjectPublicKeyInfo);
        var text = TotpSecret.Encode(hash.AsSpan(0, HashBytes));
        return string.Join(' ', text.Chunk(GroupLength).Select(group => new string(group)));
    }
}

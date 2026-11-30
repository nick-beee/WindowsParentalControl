using System.Security.Cryptography;

namespace ParentalControl.Domain.PolicySync;

/// <summary>
/// ECDSA P-256 with SHA-256, the one signature of the Policy Server protocol (design D5, D6). A signature is always
/// the IEEE P1363 form: r and s of 32 bytes each, 64 bytes in total (the default of .NET and of CNG). A public key
/// is always the DER SubjectPublicKeyInfo.
/// </summary>
public static class P256Signature
{
    public const int SignatureLength = 64;

    public const DSASignatureFormat Format = DSASignatureFormat.IeeeP1363FixedFieldConcatenation;

    private const string P256Oid = "1.2.840.10045.3.1.7";

    /// <summary>True if <paramref name="subjectPublicKeyInfo"/> is a complete P-256 public key.</summary>
    public static bool IsValidPublicKey(ReadOnlySpan<byte> subjectPublicKeyInfo)
    {
        using var key = TryImportPublicKey(subjectPublicKeyInfo);
        return key != null;
    }

    /// <summary>
    /// Verifies a signature over <paramref name="data"/>. Returns false for a key that is not P-256, for a signature
    /// of a wrong length, and for each signature that is not valid. It never throws for bad input.
    /// </summary>
    public static bool Verify(ReadOnlySpan<byte> subjectPublicKeyInfo, ReadOnlySpan<byte> data, ReadOnlySpan<byte> signature)
    {
        if (signature.Length != SignatureLength)
            return false;
        using var key = TryImportPublicKey(subjectPublicKeyInfo);
        if (key == null)
            return false;
        try
        {
            return key.VerifyData(data, signature, HashAlgorithmName.SHA256, Format);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    /// <summary>Signs <paramref name="data"/> with a P-256 key in the IEEE P1363 form.</summary>
    public static byte[] Sign(ECDsa key, ReadOnlySpan<byte> data) =>
        key.SignData(data, HashAlgorithmName.SHA256, Format);

    /// <summary>True if the key is on the curve P-256.</summary>
    public static bool IsP256(ECDsa key)
    {
        if (key.KeySize != 256)
            return false;
        var curve = key.ExportParameters(false).Curve;
        if (!curve.IsNamed)
            return false;
        if (curve.Oid.Value is { } value)
            return value == P256Oid;
        return curve.Oid.FriendlyName is "nistP256" or "ECDSA_P256" or "secp256r1";
    }

    /// <summary>Imports a P-256 SubjectPublicKeyInfo. Returns null for bad DER, trailing bytes or another curve.</summary>
    public static ECDsa? TryImportPublicKey(ReadOnlySpan<byte> subjectPublicKeyInfo)
    {
        if (subjectPublicKeyInfo.IsEmpty)
            return null;
        var key = ECDsa.Create();
        try
        {
            key.ImportSubjectPublicKeyInfo(subjectPublicKeyInfo, out var read);
            if (read == subjectPublicKeyInfo.Length && IsP256(key))
                return key;
        }
        catch (CryptographicException)
        {
        }
        key.Dispose();
        return null;
    }
}

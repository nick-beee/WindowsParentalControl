using System.Security.Cryptography;

namespace ParentalControl.Domain.PolicySync;

/// <summary>
/// The Device Key, as the Domain sees it (design D5). On the PC it is a CNG machine key that is not exportable;
/// the Domain needs only a sign operation and the public key, so it has no CNG code.
/// </summary>
public interface IDeviceKey
{
    /// <summary>
    /// Signs <paramref name="data"/> with ECDSA P-256 over SHA-256 and returns the IEEE P1363 form (64 bytes,
    /// <see cref="P256Signature.Format"/>).
    /// </summary>
    byte[] Sign(byte[] data);

    /// <summary>The DER SubjectPublicKeyInfo of the public key.</summary>
    byte[] PublicKey { get; }
}

/// <summary>
/// An <see cref="IDeviceKey"/> for an <see cref="ECDsa"/> key, for example an <c>ECDsaCng</c> of the CNG machine key.
/// The caller owns the key and disposes it.
/// </summary>
public sealed class EcdsaDeviceKey : IDeviceKey
{
    private readonly ECDsa _key;

    public EcdsaDeviceKey(ECDsa key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (!P256Signature.IsP256(key))
            throw new ArgumentException("The Device Key must be an ECDSA P-256 key.", nameof(key));
        _key = key;
        PublicKey = key.ExportSubjectPublicKeyInfo();
    }

    public byte[] PublicKey { get; }

    public byte[] Sign(byte[] data) => P256Signature.Sign(_key, data);
}

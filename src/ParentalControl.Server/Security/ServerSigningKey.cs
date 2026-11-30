using System.Security.Cryptography;
using ParentalControl.Domain.PolicySync;

namespace ParentalControl.Server.Security;

/// <summary>
/// The Server Signing Key (design D6): an ECDSA P-256 key in <c>keys/signing.pem</c> (PKCS#8, mode 0600). The server
/// makes it at the first start and keeps it, so a new container with the same volume signs with the same key. It
/// signs each Policy Revision and each Server Command (<see cref="Sign"/>). The PC pins <see cref="PublicKey"/> at the
/// Pairing; the parent compares <see cref="Fingerprint"/>.
/// </summary>
public sealed class ServerSigningKey : IDisposable
{
    public const string FileName = "signing.pem";

    private readonly ECDsa _key;
    private readonly Lock _gate = new();

    private ServerSigningKey(ECDsa key)
    {
        _key = key;
        PublicKey = key.ExportSubjectPublicKeyInfo();
        Fingerprint = KeyFingerprint.Of(PublicKey);
    }

    /// <summary>The DER SubjectPublicKeyInfo (the value of <c>PairResponse.ServerSigningKey</c>).</summary>
    public byte[] PublicKey { get; }

    /// <summary>The fingerprint of <see cref="PublicKey"/> (<see cref="KeyFingerprint"/>).</summary>
    public string Fingerprint { get; }

    /// <summary>Signs the exact bytes of a document (IEEE P1363, 64 bytes; <see cref="P256Signature"/>).</summary>
    public byte[] Sign(ReadOnlySpan<byte> document)
    {
        // An ECDsa object is not safe for parallel use.
        lock (_gate)
            return P256Signature.Sign(_key, document);
    }

    /// <summary>Reads <c>signing.pem</c> from <paramref name="keysDir"/>, or makes it if it does not exist.</summary>
    public static ServerSigningKey LoadOrCreate(string keysDir)
    {
        PrivateFiles.EnsureDirectory(keysDir);
        var path = Path.Combine(keysDir, FileName);
        var key = ECDsa.Create();
        try
        {
            if (File.Exists(path))
            {
                key.ImportFromPem(File.ReadAllText(path));
                if (!P256Signature.IsP256(key))
                    throw new InvalidOperationException($"{path} is not an ECDSA P-256 key.");
            }
            else
            {
                key.GenerateKey(ECCurve.NamedCurves.nistP256);
                PrivateFiles.WriteAllText(path, key.ExportPkcs8PrivateKeyPem());
            }
            return new ServerSigningKey(key);
        }
        catch
        {
            key.Dispose();
            throw;
        }
    }

    public void Dispose() => _key.Dispose();
}

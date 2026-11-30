using System.Security.AccessControl;
using System.Security.Cryptography;
using ParentalControl.Domain.PolicySync;

namespace ParentalControl.Core.ServerSync;

/// <summary>An open Device Key. Dispose it to close the key.</summary>
public sealed class DeviceKeyHandle(IDeviceKey key, IDisposable? owner) : IDisposable
{
    public IDeviceKey Key { get; } = key;

    public void Dispose() => owner?.Dispose();
}

/// <summary>
/// The Device Key of the PC (central-policy-server, design D5): the CNG machine key <c>ParentalControl-Device</c>, ECDSA
/// P-256, in the Microsoft Software Key Storage Provider. The elevated Admin app makes it at the Pairing and deletes it at
/// the cancel and at the unpair. The service only opens it to sign. The key is not exportable, and its DACL gives full
/// access to SYSTEM and to the Administrators group only, so a Restricted User cannot open it.
/// <para>
/// The key name is a parameter only for the tests on the VM, which use another name. The Admin app and the service use
/// <see cref="KeyName"/>.
/// </para>
/// </summary>
public static class DeviceKeyStore
{
    public const string KeyName = "ParentalControl-Device";

    /// <summary>The CNG property of the security descriptor of a key (<c>NCRYPT_SECURITY_DESCR_PROPERTY</c>).</summary>
    public const string SecurityDescriptorProperty = "Security Descr";

    /// <summary>
    /// <c>DACL_SECURITY_INFORMATION</c> (0x4). <c>NCryptSetProperty</c> and <c>NCryptGetProperty</c> take it in
    /// <c>dwFlags</c> for <see cref="SecurityDescriptorProperty"/>; .NET passes <see cref="CngProperty.Options"/> there.
    /// </summary>
    public const CngPropertyOptions DaclSecurityInformation = (CngPropertyOptions)0x4;

    /// <summary>
    /// The DACL of the key: protected (no inherited entries), Generic All for SYSTEM (<c>SY</c>, S-1-5-18) and for the
    /// Administrators group (<c>BA</c>, S-1-5-32-544), and no entry for another account.
    /// </summary>
    public const string KeySddl = "D:P(A;;GA;;;SY)(A;;GA;;;BA)";

    /// <summary>The provider of the key. The create and the open must use the same provider.</summary>
    public static CngProvider Provider => CngProvider.MicrosoftSoftwareKeyStorageProvider;

    /// <summary>
    /// True if the machine key exists. WinAPI: <c>NCryptOpenStorageProvider</c> and <c>NCryptOpenKey</c> with
    /// <c>NCRYPT_MACHINE_KEY_FLAG</c>, through <see cref="CngKey.Exists(string, CngProvider, CngKeyOpenOptions)"/>.
    /// </summary>
    public static bool Exists(string name = KeyName) => CngKey.Exists(name, Provider, CngKeyOpenOptions.MachineKey);

    /// <summary>
    /// Makes the machine key (design D5). The security descriptor is a creation parameter, so the key file never exists
    /// with the default DACL. WinAPI, through <see cref="CngKey.Create(CngAlgorithm, string, CngKeyCreationParameters)"/>:
    /// <c>NCryptOpenStorageProvider</c>; <c>NCryptCreatePersistedKey</c> with <c>NCRYPT_MACHINE_KEY_FLAG</c>;
    /// <c>NCryptSetProperty</c> for <c>Export Policy</c> (0, no export), <c>Key Usage</c> (signing) and
    /// <c>Security Descr</c> with <c>DACL_SECURITY_INFORMATION</c>; <c>NCryptFinalizeKey</c>.
    /// Throws <see cref="CryptographicException"/> if a key with this name exists or the process is not elevated.
    /// </summary>
    public static DeviceKeyHandle CreateMachineKey(string name = KeyName)
    {
        var descriptor = new RawSecurityDescriptor(KeySddl);
        var descriptorBytes = new byte[descriptor.BinaryLength];
        descriptor.GetBinaryForm(descriptorBytes, 0);

        var parameters = new CngKeyCreationParameters
        {
            Provider = Provider,
            KeyCreationOptions = CngKeyCreationOptions.MachineKey,
            ExportPolicy = CngExportPolicies.None,
            KeyUsage = CngKeyUsages.Signing,
        };
        parameters.Parameters.Add(new CngProperty(SecurityDescriptorProperty, descriptorBytes, DaclSecurityInformation));
        var cngKey = CngKey.Create(CngAlgorithm.ECDsaP256, name, parameters);
        return Wrap(cngKey);
    }

    /// <summary>
    /// Opens the machine key. WinAPI: <c>NCryptOpenStorageProvider</c> (Microsoft Software Key Storage Provider) and
    /// <c>NCryptOpenKey</c> with <c>NCRYPT_MACHINE_KEY_FLAG</c>, through <see cref="CngKey.Open(string, CngProvider, CngKeyOpenOptions)"/>.
    /// The signature then uses <c>NCryptSignHash</c> through <see cref="ECDsaCng"/>.
    /// Throws <see cref="CryptographicException"/> if the key does not exist or the process has no access.
    /// </summary>
    public static DeviceKeyHandle OpenMachineKey(string name = KeyName) =>
        Wrap(CngKey.Open(name, Provider, CngKeyOpenOptions.MachineKey));

    /// <summary>
    /// Deletes the machine key, if it exists (the cancel of a Pairing and the unpair, design D7, D12). Returns true if
    /// a key was deleted. WinAPI: <c>NCryptOpenKey</c>, then <c>NCryptDeleteKey</c> through <see cref="CngKey.Delete"/>.
    /// Throws <see cref="CryptographicException"/> if the key exists and the delete fails.
    /// </summary>
    public static bool DeleteMachineKey(string name = KeyName)
    {
        if (!Exists(name))
            return false;
        var cngKey = CngKey.Open(name, Provider, CngKeyOpenOptions.MachineKey);
        cngKey.Delete(); // NCryptDeleteKey; it also frees the handle
        return true;
    }

    /// <summary>
    /// Reads the DACL of the machine key. WinAPI: <c>NCryptGetProperty</c> for <c>Security Descr</c> with
    /// <c>DACL_SECURITY_INFORMATION</c>, through <see cref="CngKey.GetProperty(string, CngPropertyOptions)"/>.
    /// </summary>
    public static RawSecurityDescriptor ReadSecurityDescriptor(string name = KeyName)
    {
        using var cngKey = CngKey.Open(name, Provider, CngKeyOpenOptions.MachineKey);
        var bytes = cngKey.GetProperty(SecurityDescriptorProperty, DaclSecurityInformation).GetValue()
            ?? throw new CryptographicException("The key has no security descriptor.");
        return new RawSecurityDescriptor(bytes, 0);
    }

    private static DeviceKeyHandle Wrap(CngKey cngKey)
    {
        try
        {
            var ecdsa = new ECDsaCng(cngKey);
            return new DeviceKeyHandle(new EcdsaDeviceKey(ecdsa), new CompositeDisposable(ecdsa, cngKey));
        }
        catch
        {
            cngKey.Dispose();
            throw;
        }
    }

    private sealed class CompositeDisposable(params IDisposable[] items) : IDisposable
    {
        public void Dispose()
        {
            foreach (var item in items)
                item.Dispose();
        }
    }
}

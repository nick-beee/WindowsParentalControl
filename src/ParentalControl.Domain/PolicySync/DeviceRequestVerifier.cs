using System.Text;

namespace ParentalControl.Domain.PolicySync;

/// <summary>The result of the check of a device request on the server.</summary>
public enum DeviceRequestVerdict
{
    Valid,

    /// <summary>The signature is not valid for the Device Key (a changed request or another key).</summary>
    BadSignature,

    /// <summary>The request time is more than <see cref="DeviceRequestSignature.MaxClockSkew"/> from the server clock.</summary>
    TimeOutOfRange,

    /// <summary>The server saw the nonce of this device before (a replayed request).</summary>
    ReplayedNonce,
}

/// <summary>The nonces that the server saw, per device (table <c>seen_nonces</c>).</summary>
public interface IRequestNonceStore
{
    /// <summary>
    /// Records the nonce of a device in one atomic step. Returns false if the store has the same nonce for the same
    /// device from the last <see cref="DeviceRequestSignature.NonceRetention"/>. The store can delete older entries.
    /// </summary>
    bool TryRecord(string deviceId, string nonce, DateTimeOffset serverNow);
}

/// <summary>
/// The check of a device request on the server (design D5; spec "Each device request is signed"). The server first
/// parses the header with <see cref="DeviceAuthorization.TryParse"/> and finds the device and its key by
/// <see cref="DeviceAuthorization.DeviceId"/>; an unknown or a removed device stops there. The order of this check is
/// the signature, then the time, then the nonce. The nonce goes into the store only after the signature and the time
/// are valid, so a sender without the Device Key cannot fill the store.
/// </summary>
public static class DeviceRequestVerifier
{
    /// <param name="devicePublicKey">The SubjectPublicKeyInfo of the Device Key that the Pairing saved.</param>
    /// <param name="serverNow">The clock of the server.</param>
    public static DeviceRequestVerdict Verify(DeviceAuthorization authorization, ReadOnlySpan<byte> devicePublicKey,
        string method, string pathAndQuery, ReadOnlySpan<byte> body, DateTimeOffset serverNow, IRequestNonceStore nonces)
    {
        ArgumentNullException.ThrowIfNull(authorization);
        ArgumentNullException.ThrowIfNull(nonces);

        var canonical = DeviceRequestSignature.CanonicalString(method, pathAndQuery, authorization.UnixSeconds, authorization.Nonce, body);
        if (!P256Signature.Verify(devicePublicKey, Encoding.UTF8.GetBytes(canonical), authorization.Signature))
            return DeviceRequestVerdict.BadSignature;

        var skewSeconds = Math.Abs((double)authorization.UnixSeconds - serverNow.ToUnixTimeSeconds());
        if (skewSeconds > DeviceRequestSignature.MaxClockSkew.TotalSeconds)
            return DeviceRequestVerdict.TimeOutOfRange;

        if (!nonces.TryRecord(authorization.DeviceId, authorization.Nonce, serverNow))
            return DeviceRequestVerdict.ReplayedNonce;

        return DeviceRequestVerdict.Valid;
    }
}

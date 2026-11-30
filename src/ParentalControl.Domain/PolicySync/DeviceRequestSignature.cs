using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace ParentalControl.Domain.PolicySync;

/// <summary>
/// The signature of a device request (design D5). The PC signs the canonical string
/// <c>METHOD\npath-and-query\nts\nnonce\nbase64(SHA-256(body))</c> with the Device Key and sends it in the header
/// <c>Authorization: PC-Device id=&lt;deviceId&gt;, ts=&lt;unix seconds&gt;, nonce=&lt;base64url&gt;, sig=&lt;base64url&gt;</c>.
/// The body hash is standard Base64 with padding; the nonce and the signature in the header are Base64url without
/// padding.
/// </summary>
public static class DeviceRequestSignature
{
    public const string Scheme = "PC-Device";

    /// <summary>The length of a nonce in bytes (16 random bytes, 22 Base64url characters).</summary>
    public const int NonceBytes = 16;

    /// <summary>The server accepts a request time up to this far from its own clock, in each direction.</summary>
    public static readonly TimeSpan MaxClockSkew = TimeSpan.FromMinutes(5);

    /// <summary>The server keeps each nonce this long. It covers the full window of <see cref="MaxClockSkew"/>.</summary>
    public static readonly TimeSpan NonceRetention = TimeSpan.FromMinutes(10);

    /// <summary>
    /// The canonical string of a request. The method is in upper case. The path and query are exactly as sent, for
    /// example <c>/api/device/poll?after=7</c>. An empty body (a GET) gives the hash of zero bytes. The server must use
    /// the raw request target (not a decoded path), so that both sides sign the same characters.
    /// </summary>
    public static string CanonicalString(string method, string pathAndQuery, long unixSeconds, string nonce, ReadOnlySpan<byte> body) =>
        string.Join('\n',
            method.ToUpperInvariant(),
            pathAndQuery,
            unixSeconds.ToString(CultureInfo.InvariantCulture),
            nonce,
            Convert.ToBase64String(SHA256.HashData(body)));

    /// <summary>Makes the value of the <c>Authorization</c> header with a new random nonce.</summary>
    /// <param name="requestTime">The request time of <see cref="DeviceRequestClock.RequestTime"/>.</param>
    public static string CreateAuthorization(IDeviceKey key, string deviceId, string method, string pathAndQuery,
        DateTimeOffset requestTime, ReadOnlySpan<byte> body) =>
        CreateAuthorization(key, deviceId, method, pathAndQuery, requestTime, body, RandomNumberGenerator.GetBytes(NonceBytes));

    /// <summary>Makes the value of the <c>Authorization</c> header with a given nonce of <see cref="NonceBytes"/> bytes.</summary>
    public static string CreateAuthorization(IDeviceKey key, string deviceId, string method, string pathAndQuery,
        DateTimeOffset requestTime, ReadOnlySpan<byte> body, ReadOnlySpan<byte> nonce)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (!DeviceIds.IsValid(deviceId))
            throw new ArgumentException("The Device ID is not valid.", nameof(deviceId));
        if (nonce.Length != NonceBytes)
            throw new ArgumentException($"The nonce must have {NonceBytes} bytes.", nameof(nonce));

        var ts = requestTime.ToUnixTimeSeconds();
        var nonceText = Base64Url.EncodeToString(nonce);
        var canonical = CanonicalString(method, pathAndQuery, ts, nonceText, body);
        var signature = key.Sign(Encoding.UTF8.GetBytes(canonical));
        return new DeviceAuthorization(deviceId, ts, nonceText, signature).ToHeaderValue();
    }
}

/// <summary>
/// The format of a Device ID in the protocol: 1 to 64 characters of <c>A-Z a-z 0-9 - _</c>. So a Device ID never
/// contains a separator of the <c>Authorization</c> header. The Policy Server makes each Device ID in this format.
/// </summary>
public static class DeviceIds
{
    public const int MaxLength = 64;

    public static bool IsValid(string? deviceId) =>
        !string.IsNullOrEmpty(deviceId)
        && deviceId.Length <= MaxLength
        && deviceId.All(c => c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-' or '_');
}

/// <summary>The fields of a <c>PC-Device</c> <c>Authorization</c> header.</summary>
/// <param name="Nonce">The nonce as Base64url text, exactly as in the header.</param>
/// <param name="Signature">The decoded signature (64 bytes).</param>
public sealed record DeviceAuthorization(string DeviceId, long UnixSeconds, string Nonce, byte[] Signature)
{
    public string ToHeaderValue() =>
        $"{DeviceRequestSignature.Scheme} id={DeviceId}, ts={UnixSeconds.ToString(CultureInfo.InvariantCulture)}, " +
        $"nonce={Nonce}, sig={Base64Url.EncodeToString(Signature)}";

    /// <summary>
    /// Parses the header value. It refuses a missing, unknown or duplicate field, a Device ID outside
    /// <see cref="DeviceIds"/>, a time that is not a plain number, a nonce that is not canonical Base64url of 16 bytes,
    /// and a signature that is not canonical Base64url of 64 bytes. The fields can come in any order.
    /// </summary>
    public static bool TryParse(string? headerValue, out DeviceAuthorization? authorization)
    {
        authorization = null;
        var prefix = DeviceRequestSignature.Scheme + " ";
        if (headerValue == null || !headerValue.StartsWith(prefix, StringComparison.Ordinal))
            return false;

        string? id = null, ts = null, nonce = null, sig = null;
        foreach (var part in headerValue[prefix.Length..].Split(','))
        {
            var field = part.Trim();
            var eq = field.IndexOf('=');
            if (eq <= 0)
                return false;
            var name = field[..eq];
            var value = field[(eq + 1)..];
            switch (name)
            {
                case "id" when id == null: id = value; break;
                case "ts" when ts == null: ts = value; break;
                case "nonce" when nonce == null: nonce = value; break;
                case "sig" when sig == null: sig = value; break;
                default: return false; // an unknown or a duplicate field
            }
        }

        if (id == null || ts == null || nonce == null || sig == null)
            return false;
        if (!DeviceIds.IsValid(id))
            return false;
        if (ts.Length is 0 or > 19 || !long.TryParse(ts, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds))
            return false;
        if (CanonicalBase64Url.Decode(nonce, DeviceRequestSignature.NonceBytes) == null)
            return false;
        var signature = CanonicalBase64Url.Decode(sig, P256Signature.SignatureLength);
        if (signature == null)
            return false;

        authorization = new DeviceAuthorization(id, seconds, nonce, signature);
        return true;
    }
}

/// <summary>Base64url without padding, with the one canonical form of the bytes only.</summary>
internal static class CanonicalBase64Url
{
    /// <summary>Decodes exactly <paramref name="length"/> bytes. Returns null for each other text, also for padding.</summary>
    public static byte[]? Decode(string text, int length)
    {
        if (text.Length != Base64Url.GetEncodedLength(length))
            return null;
        var bytes = new byte[length];
        try
        {
            if (!Base64Url.TryDecodeFromChars(text, bytes, out var written) || written != length)
                return null;
        }
        catch (FormatException)
        {
            return null; // TryDecodeFromChars throws for a character outside the alphabet
        }
        return Base64Url.EncodeToString(bytes) == text ? bytes : null;
    }
}

using System.Security.Cryptography;
using ParentalControl.Domain.PolicySync;
using static ParentalControl.Domain.Tests.PolicySync.PolicySyncTestData;

namespace ParentalControl.Domain.Tests.PolicySync;

/// <summary>Design D5; spec policy-server "Each device request is signed".</summary>
public class DeviceRequestSignatureTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 30, 18, 0, 0, TimeSpan.Zero);
    private static readonly byte[] FixedNonce = Enumerable.Range(1, 16).Select(i => (byte)i).ToArray();

    private readonly ECDsa _ecdsa = NewP256Key();
    private readonly EcdsaDeviceKey _key;
    private readonly MemoryNonceStore _nonces = new();

    public DeviceRequestSignatureTests() => _key = new EcdsaDeviceKey(_ecdsa);

    private DeviceRequestVerdict Verify(string header, string method, string path, byte[] body, DateTimeOffset serverNow)
    {
        Assert.True(DeviceAuthorization.TryParse(header, out var auth));
        return DeviceRequestVerifier.Verify(auth!, _key.PublicKey, method, path, body, serverNow, _nonces);
    }

    [Fact]
    public void Canonical_string_has_a_fixed_form()
    {
        Assert.Equal(
            "GET\n/api/device/poll?after=7\n1796061600\nAQIDBAUGBwgJCgsMDQ4PEA\n47DEQpj8HBSa+/TImW+5JCeuQeRkm5NMpJWZG3hSuFU=",
            DeviceRequestSignature.CanonicalString("get", "/api/device/poll?after=7", 1796061600, "AQIDBAUGBwgJCgsMDQ4PEA", []));
        Assert.Equal(
            "POST\n/api/device/usage\n1\nn\nAVq9f1zFei3ZS3WQ8ErYCEJzkF7jPsXOvq5iJ2qX+GI=",
            DeviceRequestSignature.CanonicalString("POST", "/api/device/usage", 1, "n", Utf8("""{"a":1}""")));
    }

    [Fact]
    public void Poll_target_with_the_features_passes_the_check_of_the_server()
    {
        // category-breaks 4.7 (ADR 0017, decision 2): the features are part of the signed target. An older server reads
        // only "after" and checks the raw target, so the signature still passes there.
        var target = DeviceRoutes.PollAfter(7, PolicyFeatures.PollQueryValue);
        Assert.Equal("/api/device/poll?after=7&features=breaks_off_today%2Ccategory_breaks%2Ccategory_modes", target);
        var header = DeviceRequestSignature.CreateAuthorization(_key, DeviceId, "GET", target, Now, [], FixedNonce);
        Assert.Equal(DeviceRequestVerdict.Valid, Verify(header, "GET", target, [], Now));
        // A changed list fails: the server can trust the features as the statement of the device.
        Assert.NotEqual(DeviceRequestVerdict.Valid,
            Verify(header, "GET", "/api/device/poll?after=7&features=category_breaks,later", [], Now.AddSeconds(1)));
    }

    [Fact]
    public void Poll_target_without_a_feature_is_the_old_target()
    {
        Assert.Equal(DeviceRoutes.PollAfter(7), DeviceRoutes.PollAfter(7, ""));
    }

    [Fact]
    public void Header_has_the_fixed_format()
    {
        var header = DeviceRequestSignature.CreateAuthorization(_key, DeviceId, "GET", "/api/device/poll?after=7", Now, [], FixedNonce);

        Assert.StartsWith($"PC-Device id={DeviceId}, ts={Now.ToUnixTimeSeconds()}, nonce=AQIDBAUGBwgJCgsMDQ4PEA, sig=", header);
        Assert.True(DeviceAuthorization.TryParse(header, out var auth));
        Assert.Equal(64, auth!.Signature.Length);
        Assert.Equal(header, auth.ToHeaderValue());
    }

    [Fact]
    public void Valid_request_passes()
    {
        var body = Utf8("""{"days":[]}""");
        var header = DeviceRequestSignature.CreateAuthorization(_key, DeviceId, "POST", "/api/device/usage", Now, body);

        Assert.Equal(DeviceRequestVerdict.Valid, Verify(header, "POST", "/api/device/usage", body, Now.AddSeconds(2)));
    }

    [Fact]
    public void Request_at_the_edge_of_the_window_passes()
    {
        var old = DeviceRequestSignature.CreateAuthorization(_key, DeviceId, "GET", "/p", Now.AddMinutes(-5), []);
        var early = DeviceRequestSignature.CreateAuthorization(_key, DeviceId, "GET", "/p", Now.AddMinutes(5), []);

        Assert.Equal(DeviceRequestVerdict.Valid, Verify(old, "GET", "/p", [], Now));
        Assert.Equal(DeviceRequestVerdict.Valid, Verify(early, "GET", "/p", [], Now));
    }

    [Theory]
    [InlineData(-6)]
    [InlineData(6)]
    [InlineData(-120)]
    public void Old_or_future_request_is_refused(int minutes)
    {
        var header = DeviceRequestSignature.CreateAuthorization(_key, DeviceId, "GET", "/p", Now.AddMinutes(minutes), []);

        Assert.Equal(DeviceRequestVerdict.TimeOutOfRange, Verify(header, "GET", "/p", [], Now));
        Assert.Empty(_nonces.Recorded);
    }

    [Fact]
    public void Replayed_request_is_refused()
    {
        var header = DeviceRequestSignature.CreateAuthorization(_key, DeviceId, "GET", "/p", Now, []);

        Assert.Equal(DeviceRequestVerdict.Valid, Verify(header, "GET", "/p", [], Now));
        Assert.Equal(DeviceRequestVerdict.ReplayedNonce, Verify(header, "GET", "/p", [], Now.AddSeconds(30)));
    }

    [Theory]
    [InlineData("POST", "/api/device/usage", """{"days":[1]}""")] // the body changed
    [InlineData("POST", "/api/device/edits", """{"days":[]}""")] // the path changed
    [InlineData("PUT", "/api/device/usage", """{"days":[]}""")] // the method changed
    [InlineData("POST", "/api/device/usage?x=1", """{"days":[]}""")] // the query changed
    public void Changed_request_is_a_bad_signature(string method, string path, string body)
    {
        var header = DeviceRequestSignature.CreateAuthorization(_key, DeviceId, "POST", "/api/device/usage", Now, Utf8("""{"days":[]}"""));

        Assert.Equal(DeviceRequestVerdict.BadSignature, Verify(header, method, path, Utf8(body), Now));
        Assert.Empty(_nonces.Recorded);
    }

    [Fact]
    public void Changed_time_in_the_header_is_a_bad_signature()
    {
        var header = DeviceRequestSignature.CreateAuthorization(_key, DeviceId, "GET", "/p", Now.AddMinutes(-20), []);
        Assert.True(DeviceAuthorization.TryParse(header, out var auth));
        var moved = auth! with { UnixSeconds = Now.ToUnixTimeSeconds() };

        Assert.Equal(DeviceRequestVerdict.BadSignature,
            DeviceRequestVerifier.Verify(moved, _key.PublicKey, "GET", "/p", [], Now, _nonces));
    }

    [Fact]
    public void Request_of_another_key_is_a_bad_signature()
    {
        using var other = NewP256Key();
        var header = DeviceRequestSignature.CreateAuthorization(new EcdsaDeviceKey(other), DeviceId, "GET", "/p", Now, []);

        Assert.Equal(DeviceRequestVerdict.BadSignature, Verify(header, "GET", "/p", [], Now));
    }

    [Fact]
    public void Same_nonce_of_another_device_is_not_a_replay()
    {
        var first = DeviceRequestSignature.CreateAuthorization(_key, DeviceId, "GET", "/p", Now, [], FixedNonce);
        var second = DeviceRequestSignature.CreateAuthorization(_key, "dev-other", "GET", "/p", Now, [], FixedNonce);

        Assert.Equal(DeviceRequestVerdict.Valid, Verify(first, "GET", "/p", [], Now));
        Assert.Equal(DeviceRequestVerdict.Valid, Verify(second, "GET", "/p", [], Now));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Bearer abc")]
    [InlineData("PC-Device id=dev-1, ts=1, nonce=AQIDBAUGBwgJCgsMDQ4PEA")] // no sig
    [InlineData("PC-Device id=dev-1, id=dev-2, ts=1, nonce=AQIDBAUGBwgJCgsMDQ4PEA, sig=SIG")] // a duplicate field
    [InlineData("PC-Device id=dev-1, ts=1, nonce=AQIDBAUGBwgJCgsMDQ4PEA, sig=SIG, x=1")] // an unknown field
    [InlineData("PC-Device id=dev 1, ts=1, nonce=AQIDBAUGBwgJCgsMDQ4PEA, sig=SIG")] // white space in the Device ID
    [InlineData("PC-Device id=, ts=1, nonce=AQIDBAUGBwgJCgsMDQ4PEA, sig=SIG")] // an empty Device ID
    [InlineData("PC-Device id=dev-1, ts=-1, nonce=AQIDBAUGBwgJCgsMDQ4PEA, sig=SIG")] // a negative time
    [InlineData("PC-Device id=dev-1, ts=1.5, nonce=AQIDBAUGBwgJCgsMDQ4PEA, sig=SIG")] // a time that is not a whole number
    [InlineData("PC-Device id=dev-1, ts=1, nonce=AQIDBAUGBwgJCgsMDQ4P, sig=SIG")] // a nonce of 12 bytes
    [InlineData("PC-Device id=dev-1, ts=1, nonce=AQIDBAUGBwgJCgsMDQ4PEB, sig=SIG")] // a nonce that is not canonical
    [InlineData("PC-Device id=dev-1, ts=1, nonce=AQIDBAUGBwgJCgsMDQ4PEA==, sig=SIG")] // a nonce with padding
    [InlineData("PC-Device id=dev-1, ts=1, nonce=AQIDBAUGBwgJCgsMDQ4PEA, sig=AAAA")] // a short signature
    public void Bad_header_does_not_parse(string? header)
    {
        Assert.False(DeviceAuthorization.TryParse(header?.Replace("SIG", new string('A', 86)), out var auth));
        Assert.Null(auth);
    }

    [Fact]
    public void Fields_in_another_order_parse()
    {
        var header = DeviceRequestSignature.CreateAuthorization(_key, DeviceId, "GET", "/p", Now, [], FixedNonce);
        Assert.True(DeviceAuthorization.TryParse(header, out var auth));
        var reordered = $"PC-Device sig={header[(header.IndexOf("sig=") + 4)..]}, nonce={auth!.Nonce}, ts={auth.UnixSeconds}, id={auth.DeviceId}";

        Assert.True(DeviceAuthorization.TryParse(reordered, out var again));
        Assert.Equal(auth.Signature, again!.Signature);
    }

    [Fact]
    public void Device_key_of_another_curve_is_refused()
    {
        using var p384 = ECDsa.Create(ECCurve.NamedCurves.nistP384);

        Assert.Throws<ArgumentException>(() => new EcdsaDeviceKey(p384));
    }

    [Fact]
    public void Header_needs_a_valid_device_id_and_nonce()
    {
        Assert.Throws<ArgumentException>(() => DeviceRequestSignature.CreateAuthorization(_key, "a,b", "GET", "/p", Now, []));
        Assert.Throws<ArgumentException>(() => DeviceRequestSignature.CreateAuthorization(_key, DeviceId, "GET", "/p", Now, [], new byte[8]));
    }

    /// <summary>A nonce store in memory, per device.</summary>
    private sealed class MemoryNonceStore : IRequestNonceStore
    {
        public HashSet<(string, string)> Recorded { get; } = [];

        public bool TryRecord(string deviceId, string nonce, DateTimeOffset serverNow) => Recorded.Add((deviceId, nonce));
    }
}

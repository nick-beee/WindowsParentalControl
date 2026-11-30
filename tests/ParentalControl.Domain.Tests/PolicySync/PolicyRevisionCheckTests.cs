using System.Security.Cryptography;
using ParentalControl.Domain.PolicySync;
using static ParentalControl.Domain.Tests.PolicySync.PolicySyncTestData;

namespace ParentalControl.Domain.Tests.PolicySync;

/// <summary>Spec server-mode: "Only a valid and newer Policy Revision applies", "Secrets are not in the policy".</summary>
public class PolicyRevisionCheckTests
{
    private readonly ECDsa _server = NewP256Key();
    private byte[] ServerKey => _server.ExportSubjectPublicKeyInfo();

    private (byte[] Document, byte[] Signature) Signed(PolicyRevisionDocument revision)
    {
        var bytes = PolicyJson.Serialize(revision);
        return (bytes, Sign(_server, bytes));
    }

    [Fact]
    public void Valid_newer_revision_applies()
    {
        var (document, signature) = Signed(Revision(8));

        var result = PolicyRevisionCheck.Check(document, signature, ServerKey, DeviceId, appliedRevision: 7);

        Assert.True(result.IsValid);
        Assert.Equal(PolicyRevisionRefusal.None, result.Refusal);
        Assert.Equal(8, result.Document!.Revision);
        Assert.Null(result.Detail);
    }

    [Fact]
    public void First_revision_applies_on_a_new_pairing()
    {
        var (document, signature) = Signed(Revision(1));

        Assert.True(PolicyRevisionCheck.Check(document, signature, ServerKey, DeviceId, appliedRevision: 0).IsValid);
    }

    [Fact]
    public void Replay_of_an_older_revision_is_refused()
    {
        var (document, signature) = Signed(Revision(5));

        var result = PolicyRevisionCheck.Check(document, signature, ServerKey, DeviceId, appliedRevision: 7);

        Assert.Equal(PolicyRevisionRefusal.NotNewer, result.Refusal);
        Assert.False(result.IsValid);
        Assert.Null(result.Document);
        Assert.Contains("5", result.Detail);
    }

    [Fact]
    public void Same_revision_again_is_refused()
    {
        var (document, signature) = Signed(Revision(7));

        Assert.Equal(PolicyRevisionRefusal.NotNewer, PolicyRevisionCheck.Check(document, signature, ServerKey, DeviceId, 7).Refusal);
    }

    [Fact]
    public void Changed_byte_in_the_document_is_a_bad_signature()
    {
        var (document, signature) = Signed(Revision(8));
        document[document.Length / 2] ^= 0x01;

        Assert.Equal(PolicyRevisionRefusal.BadSignature, PolicyRevisionCheck.Check(document, signature, ServerKey, DeviceId, 7).Refusal);
    }

    [Fact]
    public void Changed_signature_is_a_bad_signature()
    {
        var (document, signature) = Signed(Revision(8));
        signature[10] ^= 0x80;

        Assert.Equal(PolicyRevisionRefusal.BadSignature, PolicyRevisionCheck.Check(document, signature, ServerKey, DeviceId, 7).Refusal);
    }

    [Fact]
    public void Signature_of_another_key_is_a_bad_signature()
    {
        using var other = NewP256Key();
        var document = PolicyJson.Serialize(Revision(8));

        var result = PolicyRevisionCheck.Check(document, Sign(other, document), ServerKey, DeviceId, 7);

        Assert.Equal(PolicyRevisionRefusal.BadSignature, result.Refusal);
    }

    [Fact]
    public void Signature_in_DER_form_is_a_bad_signature()
    {
        var document = PolicyJson.Serialize(Revision(8));
        var der = _server.SignData(document, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);

        Assert.Equal(PolicyRevisionRefusal.BadSignature, PolicyRevisionCheck.Check(document, der, ServerKey, DeviceId, 7).Refusal);
    }

    [Fact]
    public void Saved_key_on_another_curve_is_a_bad_signature()
    {
        using var p384 = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        var document = PolicyJson.Serialize(Revision(8));
        var signature = p384.SignData(document, HashAlgorithmName.SHA256, P256Signature.Format);

        var result = PolicyRevisionCheck.Check(document, signature, p384.ExportSubjectPublicKeyInfo(), DeviceId, 7);

        Assert.Equal(PolicyRevisionRefusal.BadSignature, result.Refusal);
    }

    [Fact]
    public void Empty_saved_key_is_a_bad_signature()
    {
        var (document, signature) = Signed(Revision(8));

        Assert.Equal(PolicyRevisionRefusal.BadSignature, PolicyRevisionCheck.Check(document, signature, [], DeviceId, 7).Refusal);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"deviceId":"dev-7Kq2","revision":8}""")]
    [InlineData("""{"deviceId":"dev-7Kq2","revision":0,"createdUtc":"2026-11-30T00:00:00+00:00","policy":{"users":[],"appCategories":[],"appRules":[],"settings":{},"bonusGrants":[]}}""")]
    [InlineData("""{"deviceId":"dev-7Kq2","revision":8,"createdUtc":"2026-11-30T00:00:00+00:00","policy":{"users":[null],"appCategories":[],"appRules":[],"settings":{},"bonusGrants":[]}}""")]
    [InlineData("""{"deviceId":"dev-7Kq2","revision":8,"createdUtc":"2026-11-30T00:00:00+00:00","policy":{"users":[],"appCategories":[],"appRules":[],"settings":{"alert_intervals":null},"bonusGrants":[]}}""")]
    [InlineData("""{"deviceId":"dev-7Kq2","revision":8,"createdUtc":"2026-11-30T00:00:00+00:00","policy":{"users":[],"appCategories":[],"appRules":[],"settings":{},"bonusGrants":[{"id":"","sid":"S-1","date":"2026-11-30","minutes":5}]}}""")]
    public void Signed_bytes_that_are_not_a_revision_are_malformed(string json)
    {
        var document = Utf8(json);

        var result = PolicyRevisionCheck.Check(document, Sign(_server, document), ServerKey, DeviceId, 7);

        Assert.Equal(PolicyRevisionRefusal.Malformed, result.Refusal);
    }

    [Fact]
    public void Revision_for_another_PC_is_refused()
    {
        var (document, signature) = Signed(Revision(8, deviceId: "dev-other"));

        var result = PolicyRevisionCheck.Check(document, signature, ServerKey, DeviceId, 7);

        Assert.Equal(PolicyRevisionRefusal.OtherDevice, result.Refusal);
    }

    [Theory]
    [InlineData("totp_secret")]
    [InlineData("telegram_bot_token")]
    [InlineData("admin_session_epoch")]
    [InlineData("data_folder_setup_lock")]
    public void Revision_with_a_secret_or_local_key_is_refused_as_a_whole(string key)
    {
        var settings = new Dictionary<string, string> { ["alert_intervals"] = "15,5,1", [key] = "x" };
        var (document, signature) = Signed(Revision(8, settings: settings));

        var result = PolicyRevisionCheck.Check(document, signature, ServerKey, DeviceId, 7);

        Assert.Equal(PolicyRevisionRefusal.SettingNotAllowed, result.Refusal);
        Assert.Null(result.Document);
        Assert.Contains(key, result.Detail);
    }
}

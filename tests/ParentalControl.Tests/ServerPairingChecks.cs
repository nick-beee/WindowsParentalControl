using System.Diagnostics;
using System.Net;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ParentalControl.Core;
using ParentalControl.Core.Data;
using ParentalControl.Core.Models;
using ParentalControl.Core.Security;
using ParentalControl.Core.ServerSync;
using ParentalControl.Core.Services;
using ParentalControl.Domain.AdminAccess;
using ParentalControl.Domain.Categories;
using ParentalControl.Domain.PolicySync;
using ParentalControl.Service;
using ParentalControl.Service.ServerSync;
using ParentalControl.Service.Web;

/// <summary>
/// The Windows checks of the second PC part of central-policy-server: the reader of the local policy and the Device Key
/// (task 5.2), the Pairing against a fake Policy Server with a self-signed certificate (5.2), the unpair (7.3), the
/// Telegram schedule changes in Server Mode (8.1) and the usage upload (9.1). The pure checks have xUnit tests in
/// ParentalControl.Domain.Tests.
/// </summary>
static class ServerPairingChecks
{
    // A test name, so the checks never touch the key of an installed Parental Control.
    private const string TestKeyName = "ParentalControl-Device-Test";
    private const string KidSid = "S-1-5-21-525252-1-1-1001";
    private const string AdultSid = "S-1-5-21-525252-1-1-1002";
    private const string SystemSid = "S-1-5-18";
    private const string AdministratorsSid = "S-1-5-32-544";
    private const string ReasonMarker = "SECRET-REASON-7Q";
    private const string DeclineMarker = "SECRET-DECLINE-7Q";
    private const string CaptureMarker = "SECRET-CAPTURE-7Q";

    private static readonly Serilog.ILogger Logger = new Serilog.LoggerConfiguration().CreateLogger();

    public static async Task RunAsync()
    {
        Console.WriteLine("\nTesting the Pairing, the unpair, the Telegram edits and the usage upload (central-policy-server)...");
        ServerLinkRepository.Delete();
        DeviceKeyStore.DeleteMachineKey(TestKeyName);
        var kid = UserRepository.Upsert(KidSid, "PairKid", true);
        var adult = UserRepository.Upsert(AdultSid, "PairAdult", false);
        try
        {
            SeedPolicy(kid, adult);
            CheckReaderRoundTrip(kid);
            CheckDeviceKey();
            await CheckPairingAsync(kid);
            await CheckPolicyEditsAsync(kid);
            await CheckUsageUploadAsync(kid);
            CheckStatusText();
        }
        finally
        {
            ScheduleChangeApproval.SendPolicyEdit = null;
            ServerLinkRepository.Delete();
            try { DeviceKeyStore.DeleteMachineKey(TestKeyName); } catch (CryptographicException) { }
            DeleteRowsOf(kid.Id);
            DeleteRowsOf(adult.Id);
            UserRepository.DeleteBySid(KidSid);
            UserRepository.DeleteBySid(AdultSid);
        }
        Console.WriteLine("✅ Pairing, unpair, Telegram edits and usage upload Passed.");
    }

    // ── 5.2 The policy of the PC as PolicyContent ──

    private static void SeedPolicy(User kid, User adult)
    {
        var today = ControlTime.Current.Today;
        LimitRepository.Upsert(new LimitConfig { UserId = kid.Id, DailyMinutes = 95, ScheduleStart = new TimeOnly(7, 30), ScheduleEnd = new TimeOnly(20, 15) });
        ScheduleRepository.SaveDaySchedule(new DaySchedule { UserId = kid.Id, DayOfWeek = DayOfWeek.Saturday, DailyMinutes = 180, ScheduleStart = new TimeOnly(9, 0), ScheduleEnd = new TimeOnly(21, 0) });
        ScheduleRepository.SaveDaySchedule(new DaySchedule { UserId = kid.Id, DayOfWeek = DayOfWeek.Monday, DailyMinutes = 60, ScheduleStart = new TimeOnly(14, 0), ScheduleEnd = new TimeOnly(19, 0) });
        ScheduleExceptionRepository.Upsert(new ScheduleException { UserId = kid.Id, ExceptionDate = today.AddDays(3), DailyMinutes = 240, ScheduleStart = new TimeOnly(8, 0), ScheduleEnd = new TimeOnly(22, 0), CreatedAt = DateTime.Now });
        ScheduleExceptionRepository.Upsert(new ScheduleException { UserId = kid.Id, ExceptionDate = today.AddDays(-2), DailyMinutes = 10, ScheduleStart = new TimeOnly(8, 0), ScheduleEnd = new TimeOnly(9, 0), CreatedAt = DateTime.Now });
        BreakRepository.SetRule(kid.Id, new ParentalControl.Domain.Breaks.BreakRule(true, 45, 10));
        CategoryRepository.SetLimit(AppCategory.Games, new DailyLimit(70, 100));
        if (!AppRuleRepository.GetAllRows().Any(r => r.Rule.Pattern == "pairgame.exe"))
            AppRuleRepository.Insert(RuleMatchType.File, "pairgame.exe", AppCategory.Games, new DailyLimit(25, null));
        SettingsRepository.Set(SettingsRepository.KeyAlertIntervals, "12,4,1");
        SettingsRepository.Set(SettingsRepository.KeyTotpSecret, "PAIRSECRETVALUE");
        SettingsRepository.Set(SettingsRepository.KeyTelegramBotToken, "123:PAIRTOKEN");
        _ = adult;
    }

    private static byte[] ReadPolicyBytes() => PolicyJson.Serialize(PolicyContentReader.Read(ControlTime.Current.Today));

    private static void CheckReaderRoundTrip(User kid)
    {
        var today = ControlTime.Current.Today;
        var content = PolicyContentReader.Read(today);
        var user = content.Users.Single(u => u.Sid == KidSid);
        Debug.Assert(user is { IsRestricted: true, Limit: { DailyMinutes: 95, ScheduleStart: "07:30", ScheduleEnd: "20:15" } },
            "5.2: the reader should give the limit of the user");
        Debug.Assert(user.ScheduleDays.Select(d => d.DayOfWeek).SequenceEqual([1, 6]), "5.2: the day schedules should be sorted by weekday (0 = Sunday)");
        Debug.Assert(user.ScheduleExceptions.Count == 1 && user.ScheduleExceptions[0].Date == today.AddDays(3),
            "5.2: only the exceptions from today on should be in the policy");
        Debug.Assert(user.BreakRule == new PolicyBreakRule(true, 45, 10), "5.2: the Break Rule should be in the policy");
        Debug.Assert(content.Users.Single(u => u.Sid == AdultSid) is { IsRestricted: false, Limit: null }, "5.2: a user without a restriction should be in the policy");
        Debug.Assert(content.AppCategories.Count == AppCategories.All.Count
                     && content.AppCategories.Single(c => c.Category == "Games") is { WeekdayMinutes: 70, WeekendMinutes: 100 },
            "5.2: each App Category should be in the policy with its limit");
        Debug.Assert(content.AppRules.Any(r => r is { Pattern: "pairgame.exe", MatchType: "file", Category: "Games", WeekdayMinutes: 25 }),
            "5.2: the App Rules should be in the policy");
        Debug.Assert(content.Settings.TryGetValue("alert_intervals", out var alerts) && alerts == "12,4,1", "5.2: an allowlisted setting should be in the policy");
        Debug.Assert(content.Settings.Keys.All(PolicySettings.IsAllowed), "5.2: only allowlisted keys should be in the policy");
        var json = Encoding.UTF8.GetString(PolicyJson.Serialize(content));
        Debug.Assert(!json.Contains("PAIRSECRETVALUE") && !json.Contains("PAIRTOKEN"), "5.2: no secret should be in the policy");
        Debug.Assert(content.BonusGrants.Count == 0, "5.2: the policy of the PC should have no Bonus Grants");
        Debug.Assert(PolicyContentValidator.Validate(content, CategoryRepository.LocalProtectedPrograms()).IsValid,
            "5.2: the policy of the PC should pass the revision check: " + PolicyContentValidator.Validate(content, CategoryRepository.LocalProtectedPrograms()).Error);

        // The round trip: local tables → PolicyContent → apply → the same policy.
        var before = PolicyJson.Serialize(content);
        var limitsBefore = CategoryRepository.GetLimits();
        var rulesBefore = AppRuleRepository.GetAllRows().Select(r => (r.Rule.Id, r.Rule.Pattern)).ToList();
        ServerLinkRepository.Save(new ServerLink("https://roundtrip.test", "dev-roundtrip", new byte[] { 1 }, null));
        try
        {
            PolicyRevisionStore.Apply(new PolicyRevisionDocument("dev-roundtrip", 1, DateTimeOffset.UtcNow, content));
            var after = ReadPolicyBytes();
            Debug.Assert(before.AsSpan().SequenceEqual(after),
                "5.2: an apply of the policy of the PC should give the same policy:\n" + Encoding.UTF8.GetString(before) + "\n" + Encoding.UTF8.GetString(after));
            Debug.Assert(AppCategories.All.All(c => CategoryRepository.GetLimits()[c] == limitsBefore[c]), "5.2: the Category Limits should stay");
            Debug.Assert(AppRuleRepository.GetAllRows().Select(r => (r.Rule.Id, r.Rule.Pattern)).SequenceEqual(rulesBefore),
                "5.2: the App Rules should keep their rows and ids");
            Debug.Assert(SettingsRepository.Get(SettingsRepository.KeyTotpSecret) == "PAIRSECRETVALUE", "5.2: the apply should keep the secret");
            Debug.Assert(ScheduleExceptionRepository.GetForDate(kid.Id, today.AddDays(3)) is { DailyMinutes: 240 }, "5.2: the exception should stay");
        }
        finally
        {
            ServerLinkRepository.Delete();
        }
    }

    // ── 5.2 The Device Key ──

    private static void CheckDeviceKey()
    {
        Debug.Assert(!DeviceKeyStore.Exists(TestKeyName), "5.2: the test key should not exist before the check");
        using (var handle = DeviceKeyStore.CreateMachineKey(TestKeyName))
        {
            var data = Encoding.UTF8.GetBytes("signed by the Device Key");
            Debug.Assert(P256Signature.Verify(handle.Key.PublicKey, data, handle.Key.Sign(data)), "5.2: the new key should sign with ECDSA P-256");
        }
        Debug.Assert(DeviceKeyStore.Exists(TestKeyName), "5.2: the machine key should exist after the create");

        CheckKeyAccess("5.2 (create)");

        // A second create with the same name fails; the delete works while another handle (the service) holds the key.
        var duplicate = false;
        try { DeviceKeyStore.CreateMachineKey(TestKeyName).Dispose(); }
        catch (CryptographicException) { duplicate = true; }
        Debug.Assert(duplicate, "5.2: a second key with the same name should be refused");
        using (var held = DeviceKeyStore.OpenMachineKey(TestKeyName))
        {
            Debug.Assert(DeviceKeyStore.DeleteMachineKey(TestKeyName), "7.3: the delete should work while another handle holds the key");
            Debug.Assert(!DeviceKeyStore.Exists(TestKeyName), "7.3: the key should be gone after the delete");
        }
        Debug.Assert(!DeviceKeyStore.DeleteMachineKey(TestKeyName), "7.3: a second delete should find no key");
    }

    /// <summary>
    /// The DACL of the key (NCryptGetProperty "Security Descr") and the ACL of its file under
    /// ProgramData\Microsoft\Crypto\Keys (the "icacls" check of task 5.2): only SYSTEM and Administrators, only allow
    /// entries. The private key is not exportable.
    /// </summary>
    private static void CheckKeyAccess(string step)
    {
        var descriptor = DeviceKeyStore.ReadSecurityDescriptor(TestKeyName);
        var generic = descriptor.DiscretionaryAcl!.Cast<GenericAce>().ToList();
        var aces = generic.OfType<CommonAce>().ToList();
        var sids = aces.Select(a => a.SecurityIdentifier.Value).ToHashSet();
        Debug.Assert(aces.Count == generic.Count && aces.All(a => a.AceQualifier == AceQualifier.AccessAllowed) && sids.SetEquals([SystemSid, AdministratorsSid]),
            step + ": the key DACL should allow only SYSTEM and Administrators: " + descriptor.GetSddlForm(AccessControlSections.Access));

        using var cngKey = CngKey.Open(TestKeyName, DeviceKeyStore.Provider, CngKeyOpenOptions.MachineKey);
        Debug.Assert(cngKey.ExportPolicy == CngExportPolicies.None && cngKey.IsMachineKey, step + ": the key should be a machine key without export: " + cngKey.ExportPolicy);
        foreach (var format in new[] { CngKeyBlobFormat.EccPrivateBlob, CngKeyBlobFormat.Pkcs8PrivateBlob })
        {
            var refused = false;
            try { cngKey.Export(format); }
            catch (CryptographicException) { refused = true; }
            Debug.Assert(refused, step + ": the export of the private key should fail: " + format.Format);
        }

        var keyFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Microsoft", "Crypto", "Keys", cngKey.UniqueName!);
        Debug.Assert(File.Exists(keyFile), step + ": the key file should be under C:\\ProgramData\\Microsoft\\Crypto\\Keys: " + keyFile);
        var rules = new FileInfo(keyFile).GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().ToList();
        var fileSids = rules.Where(r => r.AccessControlType == AccessControlType.Allow).Select(r => r.IdentityReference.Value).ToHashSet();
        Debug.Assert(fileSids.SetEquals([SystemSid, AdministratorsSid]) && rules.All(r => r.AccessControlType == AccessControlType.Allow),
            step + ": the ACL of the key file should list only SYSTEM and Administrators: " + string.Join(", ", rules.Select(r => $"{r.IdentityReference} {r.AccessControlType} {r.FileSystemRights}")));
        Console.WriteLine($"  {step}: Device Key file {keyFile}: {string.Join(", ", rules.Select(r => $"{Name(r.IdentityReference)}:{r.FileSystemRights}"))}");
    }

    private static string Name(IdentityReference sid)
    {
        try { return sid.Translate(typeof(NTAccount)).Value; }
        catch (IdentityNotMappedException) { return sid.Value; }
    }

    // ── 5.2 and 7.3 The Pairing and the unpair against a fake Policy Server with a self-signed certificate ──

    private sealed class FakePolicyServer
    {
        public readonly ECDsa SigningKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        public string Code = "ABCDE-FGHJK";
        public string DeviceId = "dev-pair-1";
        public bool SignWithOtherKey;
        public bool ChangeLimit;
        public PairRequest? LastPair;
        public byte[]? LastPairBody;
        public readonly List<(string Method, string Target, bool Valid)> Deletes = [];
        private readonly HashSet<string> _nonces = [];

        public byte[] SigningSpki => SigningKey.ExportSubjectPublicKeyInfo();

        public void Map(WebApplication app)
        {
            app.MapPost(DeviceRoutes.Pair, async (HttpContext ctx) =>
            {
                using var buffer = new MemoryStream();
                await ctx.Request.Body.CopyToAsync(buffer);
                LastPairBody = buffer.ToArray();
                var request = PolicyJson.Deserialize<PairRequest>(LastPairBody);
                LastPair = request;
                if (!PairingCode.TryNormalize(request.PairingCode, out var sent) || !PairingCode.TryNormalize(Code, out var expected) || sent != expected)
                    return Results.StatusCode(404);
                var policy = request.Policy;
                if (ChangeLimit)
                {
                    // A server error: one daily limit differs from the policy that the PC sent.
                    policy = policy with
                    {
                        Users = policy.Users.Select(u => u.Sid == KidSid && u.Limit is { } limit
                            ? u with { Limit = limit with { DailyMinutes = limit.DailyMinutes + 30 } }
                            : u).ToList(),
                    };
                }
                var document = PolicyJson.Serialize(new PolicyRevisionDocument(DeviceId, 1, DateTimeOffset.UtcNow, policy));
                using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
                var signature = P256Signature.Sign(SignWithOtherKey ? other : SigningKey, document);
                var body = PolicyJson.Serialize(new PairResponse(DeviceId, SigningSpki, new SignedDocument(document, signature)));
                return Results.Bytes(body, "application/json");
            });
            app.MapDelete(DeviceRoutes.Pair + "/{deviceId}", (HttpContext ctx) => Delete(ctx));
            app.MapDelete(DeviceRoutes.Device, (HttpContext ctx) => Delete(ctx));
        }

        private IResult Delete(HttpContext ctx)
        {
            var target = ctx.Features.Get<IHttpRequestFeature>()!.RawTarget;
            var valid = LastPair is not null
                        && DeviceAuthorization.TryParse(ctx.Request.Headers.Authorization.ToString(), out var auth) && auth is not null
                        && auth.DeviceId == DeviceId
                        && DeviceRequestVerifier.Verify(auth, LastPair.DevicePublicKey, "DELETE", target, [], DateTimeOffset.UtcNow, new Nonces(_nonces))
                            == DeviceRequestVerdict.Valid;
            lock (Deletes)
                Deletes.Add(("DELETE", target, valid));
            return valid ? Results.StatusCode(204) : Results.StatusCode(401);
        }
    }

    private sealed class Nonces(HashSet<string> seen) : IRequestNonceStore
    {
        public bool TryRecord(string deviceId, string nonce, DateTimeOffset serverNow) => seen.Add(deviceId + "/" + nonce);
    }

    private static X509Certificate2 SelfSignedCertificate()
    {
        using var certKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=pcs-pairing-test", certKey, HashAlgorithmName.SHA256);
        using var ephemeral = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
        // SslStream on Windows needs a key that is not ephemeral; an SSH session can need the machine store.
        var pfx = ephemeral.Export(X509ContentType.Pfx);
        try { return X509CertificateLoader.LoadPkcs12(pfx, null); }
        catch (CryptographicException) { return X509CertificateLoader.LoadPkcs12(pfx, null, X509KeyStorageFlags.MachineKeySet); }
    }

    private static async Task<PairingException?> PairingError(Func<Task> step)
    {
        try { await step(); return null; }
        catch (PairingException ex) { return ex; }
    }

    private static async Task CheckPairingAsync(User kid)
    {
        using var certificate = SelfSignedCertificate();
        var server = new FakePolicyServer();
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.ConfigureKestrel(o => o.Listen(IPAddress.Loopback, 0, l => l.UseHttps(certificate)));
        builder.Logging.ClearProviders();
        await using var app = builder.Build();
        server.Map(app);
        await app.StartAsync();
        var port = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First()).Port;
        var url = $"https://127.0.0.1:{port}";
        var pairing = new ServerPairing
        {
            KeyName = TestKeyName,
            ControlTimeZone = () => "W. Europe Standard Time",
            MachineName = () => "PAIR-TEST-PC",
        };
        bool NothingSaved() => ServerLinkRepository.Get() is null && !DeviceKeyStore.Exists(TestKeyName);

        // The address check.
        Debug.Assert(ServerPairing.TryNormalizeServerUrl("pcs.example.ts.net/", out var normal, out _) && normal == "https://pcs.example.ts.net",
            "5.2: an address without a scheme should get https://: " + normal);
        Debug.Assert(!ServerPairing.TryNormalizeServerUrl("http://pcs.example", out _, out var httpError) && httpError!.Contains("https"),
            "5.2: an http:// address should be refused");

        // The certificate before the Pairing Code: Windows does not trust it, the fingerprint is of its SPKI.
        var probe = await ServerPairing.ProbeCertificateAsync(url, CancellationToken.None);
        var spki = certificate.PublicKey.ExportSubjectPublicKeyInfo();
        Debug.Assert(!probe.TrustedByOs && probe.SpkiPin.AsSpan().SequenceEqual(ServerDeviceClient.SpkiPin(certificate))
                     && probe.Fingerprint == KeyFingerprint.Of(spki), "5.2: the probe should give the pin and the fingerprint of the certificate");
        Debug.Assert(server.LastPair is null, "5.2: the probe should send no request");

        // Without the confirmed pin the Pairing does not connect, and nothing stays.
        var noPin = await PairingError(() => pairing.StartAsync(url, server.Code, null, CancellationToken.None));
        Debug.Assert(noPin is not null && NothingSaved() && server.LastPair is null, "5.2: an unconfirmed certificate should stop the Pairing: " + noPin?.Message);

        // A wrong code: the server refuses, nothing stays.
        var wrongCode = await PairingError(() => pairing.StartAsync(url, "ZZZZZ-ZZZZZ", probe.SpkiPin, CancellationToken.None));
        Debug.Assert(wrongCode is not null && wrongCode.Message.Contains("Pairing-Code") && NothingSaved(), "5.2: a wrong code should leave no key and no row: " + wrongCode?.Message);

        // Accept: the key exists and the row does not until the confirmation.
        var policyBefore = ReadPolicyBytes();
        using (var pending = await pairing.StartAsync(url, server.Code, probe.SpkiPin, CancellationToken.None))
        {
            Debug.Assert(DeviceKeyStore.Exists(TestKeyName) && ServerLinkRepository.Get() is null, "5.2: before the confirmation the key exists and no row");
            Debug.Assert(pending.ServerKeyFingerprint == KeyFingerprint.Of(server.SigningSpki), "5.2: the fingerprint should be of the Server Signing Key");
            var sent = server.LastPair!;
            Debug.Assert(sent.MachineName == "PAIR-TEST-PC" && sent.ControlTimeZone == "W. Europe Standard Time"
                         && sent.Users.Any(u => u.Sid == KidSid && u.IsRestricted) && sent.Users.Any(u => u.Sid == AdultSid && !u.IsRestricted),
                "5.2: the PairRequest should carry the machine name, the Control Time Zone and the users");
            Debug.Assert(PolicyJson.Serialize(sent.Policy).AsSpan().SequenceEqual(policyBefore), "5.2: the PairRequest should carry the policy of the PC");
            using (var held = DeviceKeyStore.OpenMachineKey(TestKeyName))
                Debug.Assert(held.Key.PublicKey.AsSpan().SequenceEqual(sent.DevicePublicKey), "5.2: the PairRequest should carry the public key of the machine key");
            var sentText = Encoding.UTF8.GetString(server.LastPairBody!);
            Debug.Assert(!sentText.Contains("PAIRSECRETVALUE") && !sentText.Contains("PAIRTOKEN"), "5.2: the PairRequest should contain no secret");

            var revision = await pairing.ConfirmAsync(pending, CancellationToken.None);
            var link = ServerLinkRepository.Get();
            Debug.Assert(revision == 1 && link is { DeviceId: "dev-pair-1", AppliedRevision: 1 } && link.ServerUrl == url
                         && link.TlsPin!.AsSpan().SequenceEqual(probe.SpkiPin) && link.ServerKey.AsSpan().SequenceEqual(server.SigningSpki),
                "5.2: the confirmation should save server_link and apply revision 1");
            Debug.Assert(ServerMode.IsServerMode && DeviceKeyStore.Exists(TestKeyName), "5.2: after the Pairing the PC is in Server Mode with the key");
            CheckKeyAccess("5.2 (after the Pairing)");
            Debug.Assert(ReadPolicyBytes().AsSpan().SequenceEqual(policyBefore), "5.2: the first revision should give the same policy as before");
        }

        // A second Pairing in Server Mode is refused.
        var twice = await PairingError(() => pairing.StartAsync(url, server.Code, probe.SpkiPin, CancellationToken.None));
        Debug.Assert(twice is not null && ServerLinkRepository.Get()?.DeviceId == "dev-pair-1", "5.2: a Pairing in Server Mode should be refused");

        // 7.3: the unpair in the local web admin (in process, as the gate test of 7.1).
        await CheckUnpairAsync(pairing, server, kid, policyBefore);

        // Cancel at the fingerprint: the signed cancel goes to the server, then the key goes; no row.
        server.DeviceId = "dev-pair-2";
        using (var pending = await pairing.StartAsync(url, server.Code, probe.SpkiPin, CancellationToken.None))
        {
            var confirmed = await pairing.CancelAsync(pending, CancellationToken.None);
            Debug.Assert(confirmed && server.Deletes.Last() is { Target: "/api/pair/dev-pair-2", Valid: true },
                "5.2: Cancel should send the signed DELETE /api/pair/{deviceId}: " + server.Deletes.LastOrDefault());
        }
        Debug.Assert(NothingSaved() && !ServerMode.IsServerMode, "5.4: Cancel should leave no server_link row and no key");

        // A first revision with a bad signature: the confirmation fails, sends the cancel and saves nothing.
        server.DeviceId = "dev-pair-3";
        server.SignWithOtherKey = true;
        using (var pending = await pairing.StartAsync(url, server.Code, probe.SpkiPin, CancellationToken.None))
        {
            var badRevision = await PairingError(() => pairing.ConfirmAsync(pending, CancellationToken.None));
            Debug.Assert(badRevision is not null && badRevision.Message.Contains("BadSignature"), "5.2: a bad first revision should fail: " + badRevision?.Message);
        }
        Debug.Assert(NothingSaved() && server.Deletes.Last() is { Target: "/api/pair/dev-pair-3", Valid: true },
            "5.2: a bad first revision should cancel and leave no row and no key");
        server.SignWithOtherKey = false;

        // A first revision that changes one limit: the Pairing stops, sends the cancel and keeps the policy of the PC.
        server.DeviceId = "dev-pair-4";
        server.ChangeLimit = true;
        using (var pending = await pairing.StartAsync(url, server.Code, probe.SpkiPin, CancellationToken.None))
        {
            var changed = await PairingError(() => pairing.ConfirmAsync(pending, CancellationToken.None));
            Debug.Assert(changed is not null && changed.Message.Contains("weicht") && changed.Message.Contains("daily limit"),
                "5.2: a first revision with another limit should stop the Pairing: " + changed?.Message);
        }
        Debug.Assert(NothingSaved() && server.Deletes.Last() is { Target: "/api/pair/dev-pair-4", Valid: true }
                     && LimitRepository.GetByUserId(kid.Id) is { DailyMinutes: 95 },
            "5.2: a changed first revision should cancel, leave no row and no key, and keep the limit");
        server.ChangeLimit = false;

        // A failure inside the apply (the transaction rolls back): the row of the Pairing goes, the cancel goes, the key goes.
        server.DeviceId = "dev-pair-5";
        using (var pending = await pairing.StartAsync(url, server.Code, probe.SpkiPin, CancellationToken.None))
        {
            PolicyRevisionStore.InsideTransactionForTest = () => throw new InvalidOperationException("test failure inside the apply");
            PairingException? applyFailed;
            try { applyFailed = await PairingError(() => pairing.ConfirmAsync(pending, CancellationToken.None)); }
            finally { PolicyRevisionStore.InsideTransactionForTest = null; }
            Debug.Assert(applyFailed is not null && applyFailed.Message.Contains("test failure inside the apply"),
                "5.2: a failed apply should fail the Pairing: " + applyFailed?.Message);
        }
        Debug.Assert(NothingSaved() && !ServerMode.IsServerMode && server.Deletes.Last() is { Target: "/api/pair/dev-pair-5", Valid: true }
                     && ReadPolicyBytes().AsSpan().SequenceEqual(policyBefore),
            "5.2: a failed apply should leave no row and no key, send the cancel and keep the policy");

        // A server error after the request (5xx): the message tells the parent to remove the PC on the server.
        var failing = new ServerPairing
        {
            KeyName = TestKeyName,
            CreateHandler = _ => new StatusHandler(HttpStatusCode.InternalServerError),
        };
        var serverError = await PairingError(() => failing.StartAsync("https://pcs.invalid", server.Code, null, CancellationToken.None));
        Debug.Assert(serverError is not null && serverError.Message.Contains("Web-Admin des Servers") && NothingSaved(),
            "5.2: a 5xx should name the removal in the server web admin: " + serverError?.Message);

        await app.StopAsync();
    }

    private static async Task CheckUnpairAsync(ServerPairing pairing, FakePolicyServer server, User kid, byte[] policyBefore)
    {
        var tracker = new SessionTracker(Logger);
        var telegram = new TelegramBotService(Logger);
        var history = new ForegroundHistory();
        var enforcer = new CategoryEnforcer(tracker, history, telegram, Logger);
        var tokens = new ParentalControl.Domain.Requests.RequestTokenStore(new ParentalControl.Domain.Sessions.AgentLaunchRegistry());
        var locker = new SessionLocker(Logger);
        var breaks = new BreakEnforcer(Logger);
        var requests = new AgentRequests(tracker, enforcer, breaks, locker, telegram, Logger, tokens);
        var host = new WebServerHost(tracker, telegram, Logger, history, enforcer, breaks, sessionLocker: locker, agentRequests: requests);
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        await using var web = builder.Build();
        host.ConfigureApp(web);
        await web.StartAsync();
        var baseUrl = web.Urls.First().TrimEnd('/');
        using var http = new HttpClient(new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false });

        var secret = TotpService.GenerateSecret();
        TotpSecret.TryDecode(secret, out var secretKey);
        var now = DateTimeOffset.UtcNow;
        AdminAccessRepository.CompleteSetup(secret, Totp.StepAt(now) - 3, now);
        HttpContent Json(string json) => new StringContent(json, Encoding.UTF8, "application/json");
        HttpRequestMessage Put(string? cookie) => new(HttpMethod.Put, baseUrl + "/api/admin/categories")
        {
            Content = Json("""{"category":"Video","weekdayMinutes":33,"weekendMinutes":44}"""),
            Headers = { { "Cookie", cookie is null ? "x=1" : $"{AdminAccessService.CookieName}={cookie}" } },
        };

        try
        {
            // In Server Mode the local web admin is off.
            var videoBefore = CategoryRepository.GetLimits()[AppCategory.Video];
            var login = await http.PostAsync(baseUrl + "/api/admin/login", Json($$"""{"code":"{{Totp.ComputeCode(secretKey, Totp.StepAt(DateTimeOffset.UtcNow))}}"}"""));
            Debug.Assert((int)login.StatusCode == 403, "7.3: in Server Mode the local login should answer 403: " + login.StatusCode);
            Debug.Assert((int)(await http.SendAsync(Put(null))).StatusCode == 403 && CategoryRepository.GetLimits()[AppCategory.Video] == videoBefore,
                "7.3: in Server Mode a limit change should answer 403");

            static bool IsManaged(string page) =>
                page.Contains("content=\"managed\"", StringComparison.Ordinal) || page.Contains("web admin is not part of this build", StringComparison.Ordinal);
            var managedPage = await (await http.GetAsync(baseUrl + "/admin")).Content.ReadAsStringAsync();
            Debug.Assert(IsManaged(managedPage), "7.3: in Server Mode /admin should show only the server text (view managed)");
            // Task 10.2: the page names the server address in the meta tag pc-server-url, attribute-encoded.
            var serverUrlMeta = $"name=\"pc-server-url\" content=\"{WebUtility.HtmlEncode(ServerMode.Link!.ServerUrl)}\"";
            Debug.Assert(managedPage.Contains("web admin is not part of this build", StringComparison.Ordinal)
                         || managedPage.Contains(serverUrlMeta, StringComparison.Ordinal),
                "10.2: in Server Mode the meta tag pc-server-url should name the server: " + serverUrlMeta);

            // The unpair: a signed DELETE /api/device, the key and the row go, the tables stay.
            var deletesBefore = server.Deletes.Count;
            var result = await pairing.UnpairAsync(CancellationToken.None);
            Debug.Assert(result is { WasPaired: true, ServerConfirmed: true, KeyError: null }, "7.3: the unpair should succeed: " + result);
            Debug.Assert(server.Deletes.Count == deletesBefore + 1 && server.Deletes.Last() is { Target: "/api/device", Valid: true },
                "7.3: the unpair should send the signed DELETE /api/device");
            Debug.Assert(ServerLinkRepository.Get() is null && !ServerMode.IsServerMode && !DeviceKeyStore.Exists(TestKeyName),
                "7.3: the unpair should delete the row and the key");
            Debug.Assert(ReadPolicyBytes().AsSpan().SequenceEqual(policyBefore), "7.3: the policy tables should keep the last revision");
            Debug.Assert(LimitRepository.GetByUserId(kid.Id) is { DailyMinutes: 95 }, "7.3: the limit of the child should stay after the unpair");
            var localPage = await (await http.GetAsync(baseUrl + "/admin")).Content.ReadAsStringAsync();
            Debug.Assert(!localPage.Contains("content=\"managed\"", StringComparison.Ordinal), "7.3: after the unpair /admin should not be managed");

            // The local web admin works again with the same TOTP secret, and a limit change saves.
            var loginAgain = await http.PostAsync(baseUrl + "/api/admin/login", Json($$"""{"code":"{{Totp.ComputeCode(secretKey, Totp.StepAt(DateTimeOffset.UtcNow))}}"}"""));
            var cookie = loginAgain.Headers.TryGetValues("Set-Cookie", out var values)
                ? values.Select(v => v.Split(';')[0]).Where(v => v.StartsWith(AdminAccessService.CookieName + "=", StringComparison.Ordinal))
                    .Select(v => v[(AdminAccessService.CookieName.Length + 1)..]).FirstOrDefault(v => v.Length > 0)
                : null;
            Debug.Assert((int)loginAgain.StatusCode == 302 && cookie is not null, "7.3: after the unpair the local login should work: " + loginAgain.StatusCode);
            var put = await http.SendAsync(Put(cookie));
            Debug.Assert((int)put.StatusCode == 200 && CategoryRepository.GetLimits()[AppCategory.Video] == new DailyLimit(33, 44),
                "7.3: after the unpair the local web admin should change a limit: " + put.StatusCode);
            CategoryRepository.SetLimit(AppCategory.Video, videoBefore);

            // A second unpair in Local Mode does nothing.
            Debug.Assert(!(await pairing.UnpairAsync(CancellationToken.None)).WasPaired, "7.3: an unpair in Local Mode should do nothing");
        }
        finally
        {
            await web.StopAsync();
        }
    }

    private sealed class StatusHandler(HttpStatusCode status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new ByteArrayContent([]) });
    }

    // ── 8.1 Telegram schedule changes in Server Mode ──

    /// <summary>A fake server in memory for the signed device routes: it records each request and gives the set answer.</summary>
    private sealed class FakeDeviceServer(byte[] devicePublicKey) : HttpMessageHandler
    {
        private readonly HashSet<string> _nonces = [];
        public readonly List<(string Path, byte[] Body, bool Valid)> Requests = [];
        public Func<string, byte[], HttpResponseMessage> Answer = (_, _) => new HttpResponseMessage(HttpStatusCode.NoContent);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync(cancellationToken);
            var path = request.RequestUri!.PathAndQuery;
            DeviceAuthorization.TryParse(request.Headers.TryGetValues("Authorization", out var values) ? values.First() : null, out var auth);
            var valid = auth is not null && DeviceRequestVerifier.Verify(auth, devicePublicKey, request.Method.Method, path, body,
                DateTimeOffset.FromUnixTimeSeconds(auth.UnixSeconds), new Nonces(_nonces)) == DeviceRequestVerdict.Valid;
            lock (Requests)
                Requests.Add((path, body, valid));
            var response = Answer(path, body);
            response.Headers.Date = DateTimeOffset.UtcNow;
            return response;
        }
    }

    private static HttpResponseMessage JsonAnswer(object value, int status = 200) =>
        new((HttpStatusCode)status)
        {
            Content = new ByteArrayContent(value switch
            {
                DevicePolicyEditResult edit => PolicyJson.Serialize(edit),
                UsageUploadResult usage => PolicyJson.Serialize(usage),
                _ => [],
            }),
        };

    private static async Task CheckPolicyEditsAsync(User kid)
    {
        Debug.Assert(ServerModeTexts.PolicyEditUnreachable == "Der Server ist nicht erreichbar. Die Änderung gilt nicht.", "8.1: the German text of D13");
        using var deviceEcdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var deviceKey = new EcdsaDeviceKey(deviceEcdsa);
        var server = new FakeDeviceServer(deviceKey.PublicKey);
        var link = new ServerLink("https://edits.test", "dev-edits", new byte[] { 1 }, null);
        using var client = new ServerDeviceClient(link, deviceKey, DeviceRequestClock.CreateDefault(), server);
        ScheduleChangeApproval.SendPolicyEdit = (edit, ct) => ServerPolicyEditSender.SendAsync(client, edit, ct);
        ServerLinkRepository.Save(link);

        var today = ControlTime.Current.Today;
        var target = today.AddDays(5);
        GraceRequest NewRequest() => GraceRequestRepository.CreateScheduleChange(kid.Id, today, target, 150, new TimeOnly(10, 0), new TimeOnly(19, 30), ReasonMarker);
        var exceptionBefore = ScheduleExceptionRepository.GetForDate(kid.Id, target);
        var daysBefore = ScheduleRepository.GetWeeklySchedule(kid.Id).Select(d => (d.DayOfWeek, d.DailyMinutes)).ToList();
        bool NoLocalWrite() => ScheduleExceptionRepository.GetForDate(kid.Id, target)?.DailyMinutes == exceptionBefore?.DailyMinutes
                               && ScheduleRepository.GetWeeklySchedule(kid.Id).Select(d => (d.DayOfWeek, d.DailyMinutes)).SequenceEqual(daysBefore);
        string Status(GraceRequest r) => GraceRequestRepository.GetById(r.Id)!.Status;

        try
        {
            // The row exists, but the copy in memory is of an older read (Local Mode), as right after a Pairing in the
            // Admin app: the approval reads the row and goes to the server.
            ServerLinkRepository.Delete();
            Sql("INSERT INTO server_link (id, server_url, device_id, server_key) VALUES (1, @u, @d, @k)",
                ("@u", link.ServerUrl), ("@d", link.DeviceId), ("@k", link.ServerKey));
            server.Answer = (_, _) => JsonAnswer(new DevicePolicyEditResult(true, 6));
            var fresh = NewRequest();
            var freshResult = await ScheduleChangeApproval.ApproveAsync(fresh, permanent: false, CancellationToken.None);
            Debug.Assert(freshResult.Outcome == ScheduleChangeOutcome.AcceptedByServer && NoLocalWrite(),
                "8.1: an approval right after a Pairing should read the row and go to the server: " + freshResult.Outcome);

            // Accepted (one day): a signed Device Policy Edit, no local write, the request is resolved.
            server.Answer = (_, _) => JsonAnswer(new DevicePolicyEditResult(true, 7));
            var request = NewRequest();
            var result = await ScheduleChangeApproval.ApproveAsync(request, permanent: false, CancellationToken.None);
            var sent = server.Requests.Last();
            var edit = PolicyJson.Deserialize<DevicePolicyEdit>(sent.Body);
            Debug.Assert(result is { Outcome: ScheduleChangeOutcome.AcceptedByServer, Revision: 7 } && Status(request) == "APPROVED",
                "8.1: an accepted edit should resolve the request: " + result);
            Debug.Assert(sent.Path == DeviceRoutes.Edits && sent.Valid, "8.1: the edit should be a signed POST /api/device/edits");
            Debug.Assert(edit is { Kind: DevicePolicyEdit.KindScheduleException, Sid: KidSid, DayOfWeek: null, DailyMinutes: 150, ScheduleStart: "10:00", ScheduleEnd: "19:30" }
                         && edit.Date == target && edit.GraceRequestId == request.Id && edit.HasValidShape,
                "8.1: the edit should carry the schedule exception: " + Encoding.UTF8.GetString(sent.Body));
            Debug.Assert(!Encoding.UTF8.GetString(sent.Body).Contains(ReasonMarker), "8.1: the edit should not carry the reason text");
            Debug.Assert(NoLocalWrite(), "8.1: in Server Mode an accepted edit should not write the schedule tables");

            // Accepted (permanent): kind schedule_day with the weekday, no local write.
            request = NewRequest();
            result = await ScheduleChangeApproval.ApproveAsync(request, permanent: true, CancellationToken.None);
            edit = PolicyJson.Deserialize<DevicePolicyEdit>(server.Requests.Last().Body);
            Debug.Assert(result.Outcome == ScheduleChangeOutcome.AcceptedByServer && edit is { Kind: DevicePolicyEdit.KindScheduleDay, Date: null }
                         && edit.DayOfWeek == (int)target.DayOfWeek && NoLocalWrite(), "8.1: a permanent approval should send a schedule_day edit and write nothing");

            // The server is down: the German text, no write, the request stays open.
            server.Answer = (_, _) => throw new HttpRequestException("connection refused");
            request = NewRequest();
            result = await ScheduleChangeApproval.ApproveAsync(request, permanent: false, CancellationToken.None);
            Debug.Assert(result.Outcome == ScheduleChangeOutcome.ServerUnreachable && Status(request) == "PENDING" && NoLocalWrite(),
                "8.1: a server that is down should give 'not reachable' and change nothing: " + result.Outcome);

            // A 5xx and no connection at all (no hook) count as not reachable too.
            server.Answer = (_, _) => new HttpResponseMessage(HttpStatusCode.BadGateway);
            Debug.Assert((await ScheduleChangeApproval.ApproveAsync(request, false, CancellationToken.None)).Outcome == ScheduleChangeOutcome.ServerUnreachable,
                "8.1: a 502 should be 'not reachable'");
            ScheduleChangeApproval.SendPolicyEdit = (edit2, ct) => ServerPolicyEditSender.SendAsync(null, edit2, ct);
            Debug.Assert((await ScheduleChangeApproval.ApproveAsync(request, false, CancellationToken.None)).Outcome == ScheduleChangeOutcome.ServerUnreachable
                         && Status(request) == "PENDING" && NoLocalWrite(), "8.1: no connection should be 'not reachable'");
            ScheduleChangeApproval.SendPolicyEdit = (edit2, ct) => ServerPolicyEditSender.SendAsync(client, edit2, ct);

            // A refusal of the server: no write, the request stays open.
            server.Answer = (_, _) => JsonAnswer(new DevicePolicyEditResult(false, null));
            Debug.Assert((await ScheduleChangeApproval.ApproveAsync(request, false, CancellationToken.None)).Outcome == ScheduleChangeOutcome.RefusedByServer
                         && Status(request) == "PENDING" && NoLocalWrite(), "8.1: a refused edit should change nothing");
            server.Answer = (_, _) => new HttpResponseMessage(HttpStatusCode.BadRequest);
            Debug.Assert((await ScheduleChangeApproval.ApproveAsync(request, false, CancellationToken.None)).Outcome == ScheduleChangeOutcome.RefusedByServer,
                "8.1: a 400 should be a refusal");

            // Local Mode: unchanged, the exception is written and no request goes out.
            ServerLinkRepository.Delete();
            var count = server.Requests.Count;
            result = await ScheduleChangeApproval.ApproveAsync(request, permanent: false, CancellationToken.None);
            Debug.Assert(result.Outcome == ScheduleChangeOutcome.AppliedLocally && server.Requests.Count == count && Status(request) == "APPROVED"
                         && ScheduleExceptionRepository.GetForDate(kid.Id, target) is { DailyMinutes: 150 },
                "8.1: in Local Mode the approval should write the exception as before");
        }
        finally
        {
            ScheduleChangeApproval.SendPolicyEdit = null;
            ServerLinkRepository.Delete();
        }
    }

    // ── 9.1 The usage upload ──

    private static async Task CheckUsageUploadAsync(User kid)
    {
        var day = new DateOnly(2031, 5, 20); // "today" of the test
        using var deviceEcdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var deviceKey = new EcdsaDeviceKey(deviceEcdsa);
        var server = new FakeDeviceServer(deviceKey.PublicKey);
        var link = new ServerLink("https://usage.test", "dev-usage", new byte[] { 1 }, null, UsageConfirmedThrough: day.AddDays(-3));
        using var client = new ServerDeviceClient(link, deviceKey, DeviceRequestClock.CreateDefault(), server);
        ServerLinkRepository.Save(link);

        // Two offline days and today, with each kind of data, a free-text reason and a screen capture.
        UsageRepository.AddMinutes(kid.Id, day.AddDays(-2), 40);
        UsageRepository.AddBonusMinutes(kid.Id, day.AddDays(-2), 15);
        UsageRepository.AddMinutes(kid.Id, day.AddDays(-1), 55);
        UsageRepository.AddMinutes(kid.Id, day, 5);
        CategoryUsageRepository.AddMinutes(kid.Id, day.AddDays(-2), AppCategory.Games, 30);
        CategoryUsageRepository.AddMinutes(kid.Id, day.AddDays(-1), AppCategory.Video, 20);
        Sql("INSERT INTO app_activity_hourly (user_id, date, hour, process_name, minutes) VALUES (@u, @d, 16, 'minecraft.exe', 25)",
            ("@u", kid.Id), ("@d", Date(day.AddDays(-2))));
        Sql("""
            INSERT INTO blocked_starts (user_id, date, file_name, exe_path, closed_count, suspended_count, first_at, last_at)
            VALUES (@u, @d, 'chrome.exe', 'C:\Program Files\Google\Chrome\chrome.exe', 2, 0, @first, @last)
            """, ("@u", kid.Id), ("@d", Date(day.AddDays(-1))), ("@first", "2031-05-19T08:00:00.0000000Z"), ("@last", "2031-05-19T09:30:00.0000000Z"));
        var grace = GraceRequestRepository.Create(kid.Id, day.AddDays(-1), 30, ReasonMarker);
        GraceRequestRepository.Resolve(grace.Id, "DECLINED", DeclineMarker);
        Sql("""
            INSERT INTO screen_captures (user_id, timestamp, file_path, width, height, file_size_bytes, trigger_type)
            VALUES (@u, @t, @p, 1920, 1080, 12345, 'MANUAL')
            """, ("@u", kid.Id), ("@t", "2031-05-19T10:00:00"), ("@p", $@"C:\ProgramData\ParentalControl\captures\{CaptureMarker}.png"));

        server.Answer = (_, _) => JsonAnswer(new UsageUploadResult(day));
        var uploader = new ServerUsageUploader(Logger) { Today = () => day };
        try
        {
            await uploader.UploadAsync(client, CancellationToken.None);
            var upload = server.Requests.Single();
            var text = Encoding.UTF8.GetString(upload.Body);
            Debug.Assert(upload.Path == DeviceRoutes.Usage && upload.Valid, "9.1: the upload should be a signed POST /api/device/usage");
            var parsed = PolicyJson.Deserialize<UsageUpload>(upload.Body);
            Debug.Assert(parsed.ControlTimeZone == ControlTime.Zone.Id, "9.1: the upload should carry the Control Time Zone: " + parsed.ControlTimeZone);
            var kidDays = parsed.Days.Where(d => d.Sid == KidSid).ToList();
            Debug.Assert(kidDays.Select(d => d.Date).SequenceEqual([day.AddDays(-2), day.AddDays(-1), day]),
                "9.1: the two offline days and today should upload: " + string.Join(", ", kidDays.Select(d => d.Date)));
            Debug.Assert(parsed.Days.All(d => d.Sid != AdultSid), "9.1: only Restricted Users should upload");
            var first = kidDays[0];
            Debug.Assert(first is { MinutesUsed: 40, BonusMinutes: 15 } && first.CategoryUsage["Games"] == 30
                         && first.AppActivity.Single() is { ProcessName: "minecraft.exe", Hour: 16, Minutes: 25 },
                "9.1: the first offline day should have its minutes, Category Usage and App Activity");
            var second = kidDays[1];
            Debug.Assert(second.MinutesUsed == 55 && second.CategoryUsage["Video"] == 20
                         && second.BlockedStarts.Single() is { FileName: "chrome.exe", ClosedCount: 2 } blocked
                         && blocked.FirstAt == new DateTimeOffset(2031, 5, 19, 8, 0, 0, TimeSpan.Zero),
                "9.1: the second offline day should have its minutes and the Blocked Starts with the parsed time");
            Debug.Assert(second.GraceRequests.Single() is { Kind: "extension", Status: "DECLINED", RequestedMinutes: 30 } summary
                         && summary.Id == grace.Id && summary.ResolvedAt is not null, "9.1: the Grace Request should be in the summary");
            Debug.Assert(!text.Contains(ReasonMarker) && !text.Contains(DeclineMarker), "9.1: no free-text reason should upload");
            Debug.Assert(!text.Contains(CaptureMarker) && !text.Contains("captures", StringComparison.OrdinalIgnoreCase)
                         && !text.Contains("screen", StringComparison.OrdinalIgnoreCase), "9.1: no capture data should upload");

            // The server confirmed today; the PC saves yesterday, so the next upload sends only today.
            Debug.Assert(ServerLinkRepository.Get()!.UsageConfirmedThrough == day.AddDays(-1), "9.1: confirmedThrough should be saved as at most yesterday");
            await uploader.UploadAsync(client, CancellationToken.None);
            var next = PolicyJson.Deserialize<UsageUpload>(server.Requests.Last().Body);
            Debug.Assert(next.Days.Where(d => d.Sid == KidSid).Select(d => d.Date).SequenceEqual([day]), "9.1: the next upload should send only today");

            // A failed upload keeps the saved day, so the days go again later.
            ServerLinkRepository.SetUsageConfirmedThrough(day.AddDays(-3));
            server.Answer = (_, _) => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            var failed = false;
            try { await uploader.UploadAsync(client, CancellationToken.None); }
            catch (HttpRequestException) { failed = true; }
            Debug.Assert(failed && ServerLinkRepository.Get()!.UsageConfirmedThrough == day.AddDays(-3), "9.1: a failed upload should keep confirmedThrough");
        }
        finally
        {
            ServerLinkRepository.Delete();
        }
    }

    // ── 7.2 The status text of the Admin app ──

    private static void CheckStatusText()
    {
        var now = new DateTime(2031, 5, 20, 12, 0, 0, DateTimeKind.Utc);
        var link = new ServerLink("https://pcs.example", "dev-status", new byte[] { 1, 2, 3 }, null, AppliedRevision: 12,
            AppliedAtUtc: now.AddHours(-3), LastContactUtc: now.AddHours(-2), LastError: "Network: connection refused", RemovedByServer: true);
        var text = ServerLinkStatus.Describe(link, now, TimeZoneInfo.Utc);
        Debug.Assert(text.Contains("https://pcs.example") && text.Contains("12") && text.Contains("vor 2 Stunden") && text.Contains("connection refused"),
            "7.2: the status should show the address, the revision, the last contact and the error:\n" + text);
        Debug.Assert(ServerLinkStatus.RemovedWarning(link) is { } warning && warning.Contains("entfernt"), "7.2: the status should show 'removed by the server'");
        Debug.Assert(ServerLinkStatus.Describe(null, now, TimeZoneInfo.Utc).Contains("lokal"), "7.2: Local Mode should show the local mode");
    }

    // ── Helpers ──

    private static string Date(DateOnly day) => day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    private static void Sql(string sql, params (string Name, object Value)[] parameters)
    {
        using var connection = DatabaseManager.CreateConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters)
            cmd.Parameters.AddWithValue(name, value);
        cmd.ExecuteNonQuery();
    }

    private static void DeleteRowsOf(int userId)
    {
        foreach (var table in new[] { "limits", "schedule_days", "schedule_exceptions", "break_rules", "break_state", "usage", "category_usage",
                     "app_activity_hourly", "blocked_starts", "grace_requests", "screen_captures" })
            Sql($"DELETE FROM {table} WHERE user_id = @u", ("@u", userId));
    }
}

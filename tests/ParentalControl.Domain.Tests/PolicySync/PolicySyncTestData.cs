using System.Security.Cryptography;
using System.Text;
using ParentalControl.Domain.PolicySync;

namespace ParentalControl.Domain.Tests.PolicySync;

/// <summary>Keys and documents for the tests of the policy sync.</summary>
internal static class PolicySyncTestData
{
    public const string DeviceId = "dev-7Kq2";

    public static ECDsa NewP256Key() => ECDsa.Create(ECCurve.NamedCurves.nistP256);

    public static byte[] Sign(ECDsa key, byte[] data) => P256Signature.Sign(key, data);

    public static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

    public static PolicyRevisionDocument Revision(long number, string deviceId = DeviceId,
        IReadOnlyDictionary<string, string>? settings = null) =>
        new(deviceId, number, new DateTimeOffset(2026, 11, 30, 18, 0, 0, TimeSpan.Zero), new PolicyContent(
            Users:
            [
                new PolicyUser("S-1-5-21-1-2-3-1001", "Kid", IsRestricted: true,
                    Limit: new PolicyLimit(120, "08:00", "20:00"),
                    ScheduleDays: [new PolicyScheduleDay(6, 180, "09:00", "21:00")],
                    ScheduleExceptions: [new PolicyScheduleException(new DateOnly(2026, 12, 24), 240, "08:00", "22:00")],
                    BreakRule: new PolicyBreakRule(true, 45, 10)),
                new PolicyUser("S-1-5-21-1-2-3-1002", "Old", IsRestricted: false, Limit: null, ScheduleDays: [],
                    ScheduleExceptions: [], BreakRule: null, Removed: true),
            ],
            AppCategories: [new PolicyAppCategory("Games", 60, 120), new PolicyAppCategory("School", null, null)],
            AppRules:
            [
                new PolicyAppRule("file", "RobloxPlayerBeta.exe", "Games", 30, null, IsDefault: true, IsBlocked: false),
                new PolicyAppRule("folder", @"D:\SteamLibrary\steamapps\common\", "Games", null, null, IsDefault: false, IsBlocked: false),
                new PolicyAppRule("package", "Microsoft.MinecraftUWP_8wekyb3d8bbwe", "Games", null, null, IsDefault: false, IsBlocked: true),
            ],
            Settings: settings ?? new Dictionary<string, string>
            {
                ["alert_intervals"] = "15,5,1",
                ["msg_limit_warn"] = "Noch {minutes} Minuten.",
            },
            BonusGrants: [new PolicyBonusGrant("G1", "S-1-5-21-1-2-3-1001", new DateOnly(2026, 11, 30), 30)]));
}

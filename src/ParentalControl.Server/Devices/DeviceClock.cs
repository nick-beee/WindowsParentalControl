namespace ParentalControl.Server.Devices;

/// <summary>The time zone that the server uses for the dates of one device, and whether it is a fallback.</summary>
/// <param name="IsFallback">True if the device sent no Control Time Zone or an unknown one: the server uses UTC and
/// the web admin shows a warning (design D8).</param>
public sealed record DeviceZone(TimeZoneInfo Zone, bool IsFallback)
{
    /// <summary>The day of <paramref name="utcNow"/> in this zone.</summary>
    public DateOnly Today(DateTimeOffset utcNow) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utcNow, Zone).DateTime);
}

/// <summary>
/// The dates of a device in its Control Time Zone (design D8; spec "Dates in the time zone of the PC"). The PC sends a
/// Windows time zone ID, for example "W. Europe Standard Time". .NET on Linux and macOS converts a Windows ID to an
/// IANA zone with ICU, so the container finds the same zone.
/// </summary>
public static class DeviceClock
{
    public const int MaxZoneIdLength = 128;

    /// <summary>The zone of a stored ID. A missing or unknown ID gives UTC with <see cref="DeviceZone.IsFallback"/>.</summary>
    public static DeviceZone ZoneOf(string? controlTimeZone)
    {
        if (string.IsNullOrWhiteSpace(controlTimeZone) || controlTimeZone.Length > MaxZoneIdLength)
            return new DeviceZone(TimeZoneInfo.Utc, true);
        return TimeZoneInfo.TryFindSystemTimeZoneById(controlTimeZone.Trim(), out var zone)
            ? new DeviceZone(zone, false)
            : new DeviceZone(TimeZoneInfo.Utc, true);
    }

    /// <summary>True if the ID names a zone that the server knows.</summary>
    public static bool IsKnown(string? controlTimeZone) => !ZoneOf(controlTimeZone).IsFallback;
}

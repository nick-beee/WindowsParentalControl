using ParentalControl.Domain.PolicySync;
using ParentalControl.Server.Devices;
using ParentalControl.Server.Policy;

namespace ParentalControl.Server.Data;

/// <summary>The rows that <see cref="Retention.Run"/> deleted, per table.</summary>
public sealed record RetentionResult(int Commands, int UsageDays, int ScheduleExceptions, int BonusGrants, int Nonces, int PairingRows);

/// <summary>
/// The retention of the server tables, so that <c>server.db</c> does not grow without end:
/// <list type="bullet">
/// <item>Server Commands: 30 days after the send (the PC keeps their ids for 7 days).</item>
/// <item>Day summaries and Bonus Grants: 400 days (a year to compare, as on the PC).</item>
/// <item>Schedule exceptions: 30 days after their day. A revision carries only the exceptions from today on.</item>
/// <item>The nonces after <see cref="DeviceRequestSignature.NonceRetention"/>, the wrong Pairing Codes after one hour
/// and the Pairing Codes one day after their expiry.</item>
/// </list>
/// The days are compared with the UTC day: one day of difference to the Control Time Zone does not matter here.
/// </summary>
public static class Retention
{
    public static readonly TimeSpan CommandAge = TimeSpan.FromDays(30);
    public const int UsageDays = 400;
    public const int PastExceptionDays = 30;

    public static RetentionResult Run(ServerDatabase database, DateTimeOffset nowUtc) => database.Write(db =>
    {
        var today = DateOnly.FromDateTime(nowUtc.UtcDateTime);
        var commands = db.Execute("DELETE FROM commands WHERE created_at_utc < $before", ("$before", DbSession.Time(nowUtc - CommandAge)));
        var usage = db.Execute("DELETE FROM usage_days WHERE date < $before", ("$before", PolicyRepository.Date(today.AddDays(-UsageDays))));
        var grants = db.Execute("DELETE FROM bonus_grants WHERE date < $before", ("$before", PolicyRepository.Date(today.AddDays(-UsageDays))));
        var exceptions = db.Execute("DELETE FROM schedule_exceptions WHERE exception_date < $before",
            ("$before", PolicyRepository.Date(today.AddDays(-PastExceptionDays))));
        var nonces = db.Execute("DELETE FROM seen_nonces WHERE seen_at_utc < $before",
            ("$before", DbSession.Time(nowUtc - DeviceRequestSignature.NonceRetention)));
        var pairing = db.Execute("DELETE FROM pairing_failures WHERE failed_at_utc <= $before",
                          ("$before", DbSession.Time(nowUtc - PairingService.FailureWindow)))
                      + db.Execute("DELETE FROM pairing_codes WHERE expires_at_utc < $before",
                          ("$before", DbSession.Time(nowUtc - TimeSpan.FromDays(1))));
        return new RetentionResult(commands, usage, exceptions, grants, nonces, pairing);
    });
}

/// <summary>Runs <see cref="Retention.Run"/> at the start and then one time per hour.</summary>
public sealed class RetentionService(ServerDatabase database, TimeProvider time, ILogger<RetentionService> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval, time);
        do
        {
            try
            {
                var result = Retention.Run(database, time.GetUtcNow());
                if (result.Commands + result.UsageDays + result.ScheduleExceptions + result.BonusGrants > 0)
                    logger.LogInformation("Retention: deleted {Result}", result);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Retention: the cleanup of old rows failed");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}

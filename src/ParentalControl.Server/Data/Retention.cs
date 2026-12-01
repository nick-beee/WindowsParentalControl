using ParentalControl.Domain.PolicySync;
using ParentalControl.Server.Devices;
using ParentalControl.Server.Policy;

namespace ParentalControl.Server.Data;

/// <summary>The rows that <see cref="Retention.Run"/> deleted, per table.</summary>
public sealed record RetentionResult(int Commands, int UsageDays, int ScheduleExceptions, int BonusGrants, int Nonces, int PairingRows,
    int Telegram = 0);

/// <summary>
/// The retention of the server tables, so that <c>server.db</c> does not grow without end:
/// <list type="bullet">
/// <item>Server Commands: 30 days after the send (the PC keeps their ids for 7 days).</item>
/// <item>Day summaries and Bonus Grants: 400 days (a year to compare, as on the PC).</item>
/// <item>Schedule exceptions: 30 days after their day. A revision carries only the exceptions from today on.</item>
/// <item>The nonces after <see cref="DeviceRequestSignature.NonceRetention"/>, the wrong Pairing Codes after one hour
/// and the Pairing Codes one day after their expiry.</item>
/// <item>server-telegram (design "New tables and columns"): sent alerts after 30 days, unsent alerts after 7 days (with an
/// audit entry), tickets 7 days after their expiry, Grace Requests and decisions after 30 days, Break notices after
/// 1 day, binding codes and wrong codes after 1 hour, offers at their expiry, the alert counts after 1 day.</item>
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
        var telegram = RunTelegram(db, nowUtc);
        return new RetentionResult(commands, usage, exceptions, grants, nonces, pairing, telegram);
    });

    public static readonly TimeSpan SentAlertAge = TimeSpan.FromDays(30);
    public static readonly TimeSpan GraceAge = TimeSpan.FromDays(30);

    private static int RunTelegram(DbSession db, DateTimeOffset nowUtc)
    {
        string Before(TimeSpan age) => DbSession.Time(nowUtc - age);
        var unsent = db.Execute("DELETE FROM parent_alerts WHERE sent_at_utc IS NULL AND dropped = 0 AND received_at_utc < $before",
            ("$before", Before(ParentAlertCheck.MaxAge)));
        if (unsent > 0)
            AuditLog.Write(db, nowUtc, "server", "alerts.expired", null, $"{unsent} alerts not sent in 7 days");
        return unsent
            + db.Execute("DELETE FROM parent_alerts WHERE (sent_at_utc IS NOT NULL OR dropped = 1) AND received_at_utc < $before",
                ("$before", Before(SentAlertAge)))
            + db.Execute("DELETE FROM telegram_tickets WHERE expires_at_utc < $before", ("$before", Before(TimeSpan.FromDays(7))))
            + db.Execute("DELETE FROM request_decisions WHERE created_at_utc < $before", ("$before", Before(GraceAge)))
            + db.Execute("DELETE FROM grace_requests WHERE received_at_utc < $before", ("$before", Before(GraceAge)))
            + db.Execute("DELETE FROM break_notices WHERE ends_utc < $before", ("$before", Before(TimeSpan.FromDays(1))))
            + db.Execute("DELETE FROM telegram_binding_codes WHERE expires_at_utc < $before", ("$before", Before(TimeSpan.FromHours(1))))
            + db.Execute("DELETE FROM telegram_binding_failures WHERE at_utc < $before", ("$before", Before(TimeSpan.FromHours(1))))
            + db.Execute("DELETE FROM telegram_bot_offers WHERE expires_at_utc <= $now", ("$now", DbSession.Time(nowUtc)))
            + db.Execute("DELETE FROM alert_rate WHERE hour_utc < $before",
                ("$before", (nowUtc - TimeSpan.FromDays(1)).UtcDateTime.ToString("yyyy-MM-ddTHH", System.Globalization.CultureInfo.InvariantCulture)));
    }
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
                if (result.Commands + result.UsageDays + result.ScheduleExceptions + result.BonusGrants + result.Telegram > 0)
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

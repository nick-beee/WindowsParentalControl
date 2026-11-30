using ParentalControl.Domain.AdminAccess;

namespace ParentalControl.Server.Data;

/// <summary>The one row of <c>admin</c>.</summary>
public sealed record AdminRow(
    string? TotpSecret,
    long LastUsedStep,
    long SessionEpoch,
    byte[]? SetupTokenHash,
    DateTimeOffset? SetupTokenCreatedUtc,
    string? PendingSecret,
    DateTimeOffset? PendingCreatedUtc)
{
    /// <summary>The sign-in is set up when the stored secret is valid (<see cref="Domain.AdminAccess.TotpSecret"/>).</summary>
    public bool IsSetUp => Domain.AdminAccess.TotpSecret.IsValid(TotpSecret);
}

/// <summary>The admin data of the server (table <c>admin</c>) and the failed logins (<c>admin_login_failures</c>).</summary>
public static class AdminRepository
{
    public static AdminRow Get(DbSession db) => db.QuerySingle(
        """
        SELECT totp_secret, last_used_step, session_epoch, setup_token_hash, setup_token_created_utc,
               pending_secret, pending_created_utc
        FROM admin WHERE id = 1
        """,
        r => new AdminRow(
            r.IsDBNull(0) ? null : r.GetString(0),
            r.IsDBNull(1) ? Totp.NoStepUsed : r.GetInt64(1),
            r.GetInt64(2),
            r.IsDBNull(3) ? null : (byte[])r[3],
            r.IsDBNull(4) ? null : DbSession.ParseTime(r.GetString(4)),
            r.IsDBNull(5) ? null : r.GetString(5),
            r.IsDBNull(6) ? null : DbSession.ParseTime(r.GetString(6))))
        ?? throw new InvalidOperationException("The admin row is missing.");

    public static void SetSetupToken(DbSession db, byte[] tokenHash, DateTimeOffset createdUtc) => db.Execute(
        "UPDATE admin SET setup_token_hash = $hash, setup_token_created_utc = $created, pending_secret = NULL, pending_created_utc = NULL WHERE id = 1",
        ("$hash", tokenHash), ("$created", DbSession.Time(createdUtc)));

    public static void SetPendingSecret(DbSession db, string secret, DateTimeOffset createdUtc) => db.Execute(
        "UPDATE admin SET pending_secret = $secret, pending_created_utc = $created WHERE id = 1",
        ("$secret", secret), ("$created", DbSession.Time(createdUtc)));

    /// <summary>Saves the secret of a finished setup, uses up the Setup Token and starts a new session epoch.</summary>
    public static void CompleteSetup(DbSession db, string secret, long usedStep, DateTimeOffset nowUtc) => db.Execute(
        """
        UPDATE admin SET totp_secret = $secret, last_used_step = $step, session_epoch = session_epoch + 1,
               setup_token_hash = NULL, setup_token_created_utc = NULL, pending_secret = NULL, pending_created_utc = NULL,
               set_up_at_utc = $now
        WHERE id = 1
        """,
        ("$secret", secret), ("$step", usedStep), ("$now", DbSession.Time(nowUtc)));

    /// <summary>
    /// <c>pcserver reset-admin</c>: deletes the secret, ends all Admin Sessions (a new epoch) and saves a new Setup Token.
    /// </summary>
    public static void Reset(DbSession db, byte[] tokenHash, DateTimeOffset nowUtc) => db.Execute(
        """
        UPDATE admin SET totp_secret = NULL, last_used_step = NULL, session_epoch = session_epoch + 1,
               setup_token_hash = $hash, setup_token_created_utc = $now, pending_secret = NULL, pending_created_utc = NULL,
               set_up_at_utc = NULL
        WHERE id = 1
        """,
        ("$hash", tokenHash), ("$now", DbSession.Time(nowUtc)));

    public static void SetLastUsedStep(DbSession db, long step) =>
        db.Execute("UPDATE admin SET last_used_step = $step WHERE id = 1", ("$step", step));

    public static List<LoginFailure> GetRecentFailures(DbSession db, DateTimeOffset nowUtc) => db.Query(
        "SELECT source, failed_at_utc FROM admin_login_failures WHERE failed_at_utc > $since",
        r => new LoginFailure(r.GetString(0), DbSession.ParseTime(r.GetString(1))),
        ("$since", DbSession.Time(nowUtc - LoginThrottle.Window)));

    public static void AddFailure(DbSession db, string source, DateTimeOffset nowUtc) => db.Execute(
        "INSERT INTO admin_login_failures (source, failed_at_utc) VALUES ($source, $at)",
        ("$source", source), ("$at", DbSession.Time(nowUtc)));

    public static void DeleteFailuresOfSource(DbSession db, string source) =>
        db.Execute("DELETE FROM admin_login_failures WHERE source = $source", ("$source", source));

    public static void DeleteFailuresOlderThanWindow(DbSession db, DateTimeOffset nowUtc) => db.Execute(
        "DELETE FROM admin_login_failures WHERE failed_at_utc <= $since",
        ("$since", DbSession.Time(nowUtc - LoginThrottle.Window)));
}

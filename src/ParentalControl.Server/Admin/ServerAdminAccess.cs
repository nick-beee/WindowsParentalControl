using System.Net;
using ParentalControl.Domain.AdminAccess;
using ParentalControl.Server.Data;

namespace ParentalControl.Server.Admin;

public enum ServerLoginOutcome
{
    Success,
    NotSetUp,
    InvalidCode,
    Blocked,
}

/// <param name="Token">The token of the new Admin Session, for <see cref="ServerLoginOutcome.Success"/> only.</param>
/// <param name="Limit">The login limit that applies, for <see cref="ServerLoginOutcome.Blocked"/> only.</param>
public sealed record ServerLoginResult(ServerLoginOutcome Outcome, string? Token = null, LoginLimitStatus? Limit = null);

public enum SetupOutcome
{
    Success,
    /// <summary>The token is wrong, used or older than 24 hours.</summary>
    InvalidToken,
    /// <summary>The sign-in is set up already: only <c>pcserver reset-admin</c> starts a new setup.</summary>
    AlreadySetUp,
    /// <summary>The second step came without a first step for this token.</summary>
    NoPendingSecret,
    InvalidCode,
}

/// <param name="Secret">The new TOTP secret (Base32), for the first step only.</param>
/// <param name="SessionToken">The token of the new Admin Session, after the second step only.</param>
public sealed record SetupResult(SetupOutcome Outcome, string? Secret = null, string? SessionToken = null);

/// <summary>
/// The admin sign-in of the Policy Server (design D15; spec "Admin setup with a one-time Setup Token", "Admin sign-in
/// with TOTP"). The rules are the ones of the PC (<c>AdminAccessService</c>), with the pure parts of the Domain:
/// <see cref="Totp"/> (one use of each code), <see cref="LoginThrottle"/> (10 per source, 30 in total in 24 hours) and
/// <see cref="AdminSessionStore"/> (12 hours). All state that <c>pcserver reset-admin</c> changes is in the database,
/// because that command runs in another process: each check reads the secret and the session epoch again.
/// </summary>
public sealed class ServerAdminAccess
{
    /// <summary>
    /// The cookie of the Admin Session. The prefix <c>__Host-</c> makes the browser accept it only with Secure, the path
    /// <c>/</c> and no domain.
    /// </summary>
    public const string CookieName = "__Host-pcs_admin_session";

    public const string TotpIssuer = "Parental Control Server";
    public const string TotpAccount = "Admin";

    private readonly ServerDatabase _db;
    private readonly TimeProvider _time;
    private readonly ISetupTokenSink _tokenSink;
    private readonly ILogger<ServerAdminAccess> _logger;
    private readonly AdminSessionStore _sessions;
    private readonly Lock _gate = new();

    public ServerAdminAccess(ServerDatabase db, TimeProvider time, ISetupTokenSink tokenSink, ILogger<ServerAdminAccess> logger)
    {
        _db = db;
        _time = time;
        _tokenSink = tokenSink;
        _logger = logger;
        _sessions = new AdminSessionStore(time);
    }

    public bool IsSetUp => _db.Read(AdminRepository.Get).IsSetUp;

    /// <summary>
    /// At each start: if the sign-in is not set up, the server writes a new Setup Token. The old token is then not
    /// valid any more, because the server keeps only the hash of the newest one.
    /// </summary>
    public void IssueSetupTokenIfNotSetUp()
    {
        if (IsSetUp)
            return;
        var now = _time.GetUtcNow();
        var token = SetupToken.Generate();
        _db.Write(db =>
        {
            AdminRepository.SetSetupToken(db, SetupToken.Hash(token), now);
            AuditLog.Write(db, now, "server", "setup_token_issued");
        });
        _tokenSink.Publish(token, now + SetupToken.Lifetime);
    }

    /// <summary>
    /// <c>pcserver reset-admin</c>: a new Setup Token, no secret, and the end of all Admin Sessions. A running server
    /// sees the change at the next request.
    /// </summary>
    public static void ResetAdmin(ServerDatabase db, TimeProvider time, ISetupTokenSink tokenSink)
    {
        var now = time.GetUtcNow();
        var token = SetupToken.Generate();
        db.Write(session =>
        {
            AdminRepository.Reset(session, SetupToken.Hash(token), now);
            AuditLog.Write(session, now, AuditLog.CliActor, "reset_admin");
        });
        tokenSink.Publish(token, now + SetupToken.Lifetime);
    }

    /// <summary>The first step of the setup: checks the token and makes a new secret for it.</summary>
    public SetupResult StartSetup(string? token)
    {
        var now = _time.GetUtcNow();
        lock (_gate)
        {
            return _db.Write(db =>
            {
                var row = AdminRepository.Get(db);
                if (row.IsSetUp)
                    return new SetupResult(SetupOutcome.AlreadySetUp);
                if (!SetupToken.Matches(token, row.SetupTokenHash, row.SetupTokenCreatedUtc, now))
                    return new SetupResult(SetupOutcome.InvalidToken);
                var secret = TotpSecret.Generate();
                AdminRepository.SetPendingSecret(db, secret, now);
                return new SetupResult(SetupOutcome.Success, Secret: secret);
            });
        }
    }

    /// <summary>
    /// The second step: checks the token again and a code of the new secret. Then it saves the secret, uses up the token
    /// and starts an Admin Session, all in one transaction.
    /// </summary>
    public SetupResult CompleteSetup(string? token, string? code, string source)
    {
        var now = _time.GetUtcNow();
        lock (_gate)
        {
            var (result, epoch) = _db.Write(db =>
            {
                var row = AdminRepository.Get(db);
                if (row.IsSetUp)
                    return (new SetupResult(SetupOutcome.AlreadySetUp), 0L);
                if (!SetupToken.Matches(token, row.SetupTokenHash, row.SetupTokenCreatedUtc, now))
                    return (new SetupResult(SetupOutcome.InvalidToken), 0L);
                if (row.PendingSecret is null)
                    return (new SetupResult(SetupOutcome.NoPendingSecret), 0L);
                if (!Totp.TryVerify(row.PendingSecret, code, now, Totp.NoStepUsed, out var step))
                    return (new SetupResult(SetupOutcome.InvalidCode), 0L);

                AdminRepository.CompleteSetup(db, row.PendingSecret, step, now);
                AuditLog.Write(db, now, AuditLog.AdminActor(source), "setup_completed");
                return (new SetupResult(SetupOutcome.Success), row.SessionEpoch + 1);
            });

            if (result.Outcome != SetupOutcome.Success)
            {
                _logger.LogWarning("Admin setup from {Source} refused: {Outcome}", source, result.Outcome);
                return result;
            }
            _logger.LogInformation("Admin setup from {Source} completed", source);
            return result with { SessionToken = _sessions.Issue(epoch) };
        }
    }

    /// <summary>The TOTP login with the replay guard and the login limit, as on the PC.</summary>
    public ServerLoginResult TryLogin(string? code, string source)
    {
        var now = _time.GetUtcNow();
        lock (_gate)
        {
            var (outcome, limit, epoch) = _db.Write(db =>
            {
                AdminRepository.DeleteFailuresOlderThanWindow(db, now);
                var row = AdminRepository.Get(db);
                if (!row.IsSetUp)
                    return (ServerLoginOutcome.NotSetUp, LoginLimitStatus.Open, 0L);

                // While a limit applies, the code is not checked and the refused login is not a new failure.
                var failures = AdminRepository.GetRecentFailures(db, now);
                var status = LoginThrottle.Check(failures, source, now);
                if (status.Blocked)
                    return (ServerLoginOutcome.Blocked, status, 0L);

                if (Totp.TryVerify(row.TotpSecret, code, now, row.LastUsedStep, out var step))
                {
                    AdminRepository.SetLastUsedStep(db, step);
                    AdminRepository.DeleteFailuresOfSource(db, source);
                    AuditLog.Write(db, now, AuditLog.AdminActor(source), "login");
                    return (ServerLoginOutcome.Success, LoginLimitStatus.Open, row.SessionEpoch);
                }

                AdminRepository.AddFailure(db, source, now);
                // The limit that this failure reached, for the log.
                return (ServerLoginOutcome.InvalidCode, LoginThrottle.AfterFailure(failures, source, now), 0L);
            });

            switch (outcome)
            {
                case ServerLoginOutcome.Success:
                    _logger.LogInformation("Admin login from source {Source} succeeded", source);
                    return new ServerLoginResult(outcome, Token: _sessions.Issue(epoch));
                case ServerLoginOutcome.Blocked:
                    return new ServerLoginResult(outcome, Limit: limit);
                case ServerLoginOutcome.InvalidCode:
                    _logger.LogWarning("Admin login from source {Source} failed: invalid code", source);
                    if (limit.Blocked)
                        _logger.LogWarning("Admin login limit reached ({Scope}) by source {Source}. Logins are blocked until {Until:u}",
                            limit.Scope, source, limit.BlockedUntilUtc);
                    return new ServerLoginResult(outcome);
                default:
                    return new ServerLoginResult(outcome);
            }
        }
    }

    /// <summary>True if the token is a valid Admin Session of the current session epoch and the sign-in is set up.</summary>
    public bool IsSessionValid(string? token)
    {
        if (string.IsNullOrEmpty(token))
            return false;
        var row = _db.Read(AdminRepository.Get);
        return row.IsSetUp && _sessions.IsValid(token, row.SessionEpoch);
    }

    public void Logout(string? token) => _sessions.End(token);

    /// <summary>
    /// The source of a request for the login limit and the audit log: the client address. Behind the trusted proxy the
    /// forwarded-headers step has set it from <c>X-Forwarded-For</c> already (design D15).
    /// </summary>
    public static string SourceOf(IPAddress? remote) => LoginSource.Of(remote, []);
}

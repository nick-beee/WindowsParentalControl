using ParentalControl.Core;
using ParentalControl.Core.Data;
using ParentalControl.Core.ServerSync;
using ParentalControl.Core.Models;
using ParentalControl.Core.Services;
using ParentalControl.Domain.Breaks;
using ParentalControl.Domain.PolicySync;

namespace ParentalControl.Service.ServerSync;

/// <summary>Runs a checked Server Command and gives its result (design D18).</summary>
public interface IServerCommandRunner
{
    Task<ServerCommandResult> RunAsync(ServerCommand command, CancellationToken cancellationToken);
}

/// <summary>
/// Runs the Server Commands through <see cref="ParentActions"/>, the code of the local routes <c>lock-session</c>,
/// <c>force-logoff</c> and <c>breaks/{userId}/end</c>. A command names a user by SID; <c>lock</c> and <c>sign_out</c>
/// apply to each session of that user that the tracker knows. <c>end_break</c> needs no session.
/// </summary>
public sealed class ServerCommandRunner(ParentActions actions, Serilog.ILogger logger) : IServerCommandRunner
{
    public Task<ServerCommandResult> RunAsync(ServerCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        try
        {
            return Task.FromResult(Run(command));
        }
        catch (Exception ex)
        {
            logger.Error(ex, "Server Command {Kind} {CommandId} failed", command.Kind, command.CommandId);
            return Task.FromResult(new ServerCommandResult(ServerCommandResult.Failed, ex.GetType().Name));
        }
    }

    private ServerCommandResult Run(ServerCommand command)
    {
        if (command.Kind == ServerCommandKind.EndBreak)
        {
            // A SID has no letter case meaning: the same compare as ParentActions.SessionsOf.
            var user = UserRepository.GetBySid(command.Sid)
                ?? UserRepository.GetAll().FirstOrDefault(u => string.Equals(u.Sid, command.Sid, StringComparison.OrdinalIgnoreCase));
            if (user is not { IsRestricted: true })
                return new ServerCommandResult(ServerCommandResult.Failed, "No Restricted User with this SID.");
            return actions.EndBreak(user) == ParentEndOutcome.Ended
                ? new ServerCommandResult(ServerCommandResult.Done)
                : new ServerCommandResult(ServerCommandResult.NoBreak);
        }

        var sessions = actions.SessionsOf(command.Sid);
        if (sessions.Count == 0)
            return new ServerCommandResult(ServerCommandResult.NotSignedIn);

        foreach (var sessionId in sessions)
        {
            if (command.Kind == ServerCommandKind.Lock)
                actions.LockWithCountdown(sessionId, command.Message, command.LockSeconds!.Value, "Policy Server");
            else
                actions.ForceLogoff(sessionId);
        }
        logger.Information("Server Command {Kind} {CommandId} ran for {Count} session(s)", command.Kind, command.CommandId, sessions.Count);
        return new ServerCommandResult(ServerCommandResult.Done);
    }
}

/// <summary>
/// The apply of a checked Policy Revision in the service: <see cref="PolicyRevisionStore.Apply"/> (one transaction,
/// then the category cache and the bonus event), then the break rule path for each changed Break Rule (design D8).
/// </summary>
public sealed class ServerPolicySync(BreakEnforcer breakEnforcer, Serilog.ILogger logger)
{
    public PolicyApplyResult Apply(PolicyRevisionDocument revision)
    {
        var result = PolicyRevisionStore.Apply(revision);
        foreach (var change in result.BreakRuleChanges)
        {
            try
            {
                if (UserRepository.GetById(change.UserId) is { IsRestricted: true } user)
                    breakEnforcer.ApplyStoredRuleChange(user, change.OldRule);
            }
            catch (Exception ex)
            {
                logger.Error(ex, "The break rule path after revision {Revision} failed for user {UserId}", revision.Revision, change.UserId);
            }
        }
        foreach (var error in result.NoticeErrors)
            logger.Error("Revision {Revision} is applied, but a notice after the commit failed: {Error}", revision.Revision, error);
        if (result.SkippedGrants.Count > 0)
            logger.Warning("Revision {Revision}: Bonus Grants for a SID without a user row skipped: {Grants}",
                revision.Revision, string.Join(", ", result.SkippedGrants));
        logger.Information("Policy Revision {Revision} applied ({Grants} new Bonus Grants, {Rules} Break Rule changes)",
            revision.Revision, result.GrantsApplied, result.BreakRuleChanges.Count);
        return result;
    }

    /// <summary>
    /// The notices for a revision that another process applied (the Admin app applies the first revision of a Pairing,
    /// design D7). The sync worker calls it when it starts a new or a changed connection: the category cache reads the
    /// tables again, the category enforcer checks the Bonus Minutes, and the break rule path runs for each changed rule.
    /// It never throws.
    /// </summary>
    public void OnAppliedElsewhere()
    {
        Try(CategoryConfigCache.Invalidate, "category cache");
        Try(UsageRepository.NotifyBonusMinutesAdded, "bonus event");
        Try(() =>
        {
            var changed = breakEnforcer.RecheckStoredRules();
            if (changed > 0)
                logger.Information("{Count} Break Rule(s) changed by another process; the break rule path ran", changed);
        }, "break rule path");

        void Try(Action action, string name)
        {
            try { action(); }
            catch (Exception ex) { logger.Error(ex, "The {Notice} for a revision of another process failed", name); }
        }
    }
}

/// <summary>
/// The slot of the usage upload (design D14, task 9.1). The sync worker calls it every
/// <see cref="ServerSyncWorker.UsageUploadInterval"/> while it is connected. The default does nothing.
/// </summary>
public interface IServerUsageUploader
{
    Task UploadAsync(ServerDeviceClient client, CancellationToken cancellationToken);
}

/// <summary>No usage upload. The tests of the sync use it; the service uses <see cref="ServerUsageUploader"/>.</summary>
public sealed class NoServerUsageUploader : IServerUsageUploader
{
    public Task UploadAsync(ServerDeviceClient client, CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>
/// The usage upload of Server Mode (design D14, task 9.1). Each call sends today and each earlier day from
/// <c>server_link.usage_confirmed_through</c> (or from the first day with data) in requests of at most
/// <see cref="UsageUploadPlan.MaxDaysPerRequest"/> days, and saves the confirmed day, at most yesterday
/// (<see cref="UsageUploadPlan"/>). The summaries come from <see cref="UsageSummaryReader"/>: no screen capture, no file
/// of <c>captures/</c>, no free text of a Grace Request. A failure throws; the sync worker logs it and tries again after
/// <see cref="ServerSyncWorker.UsageUploadInterval"/>.
/// </summary>
public sealed class ServerUsageUploader(Serilog.ILogger logger) : IServerUsageUploader
{
    /// <summary>"Today" for the tests. Null: the server time of the client in the Control Time Zone.</summary>
    public Func<DateOnly>? Today { get; init; }

    public async Task UploadAsync(ServerDeviceClient client, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        if (ServerLinkRepository.Get() is not { } link)
            return;
        var today = Today?.Invoke() ?? TodayOf(client.Clock);
        var days = UsageUploadPlan.Days(link.UsageConfirmedThrough, UsageSummaryReader.FirstDayWithData(), today, DatabaseManager.RetentionDays);
        var zone = ControlTime.Zone.Id;
        foreach (var batch in days.Chunk(UsageUploadPlan.MaxDaysPerRequest))
        {
            var upload = new UsageUpload(zone, UsageSummaryReader.Read(batch));
            var answer = await client.UploadUsageAsync(upload, cancellationToken);
            if (answer.Status != 200)
                throw new HttpRequestException($"The usage upload got the status {answer.Status}.");
            var result = PolicyJson.Deserialize<UsageUploadResult>(answer.Body);
            var save = UsageUploadPlan.ConfirmedToSave(result.ConfirmedThrough, today);
            if (link.UsageConfirmedThrough != save)
            {
                ServerLinkRepository.SetUsageConfirmedThrough(save);
                link = link with { UsageConfirmedThrough = save };
            }
            var lastSent = batch[^1];
            if (result.ConfirmedThrough < lastSent && lastSent < today)
            {
                logger.Warning("The server confirmed the usage through {Confirmed}, not through {Sent}; the next upload sends the rest again",
                    result.ConfirmedThrough, lastSent);
                return;
            }
        }
    }

    /// <summary>
    /// Today in the Control Time Zone, from the server time (design D5) if the PC has it: the child can change the system
    /// clock. Before the first server answer, the date of <see cref="ControlTime"/>.
    /// </summary>
    private static DateOnly TodayOf(DeviceRequestClock clock) =>
        clock.ServerNow is { } serverNow
            ? DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(serverNow, ControlTime.Zone).DateTime)
            : ControlTime.Current.Today;
}

/// <summary>
/// Sends a Device Policy Edit of the Telegram bot (design D13, task 8.1) through the client of the running connection.
/// The sync worker connects it to <see cref="ScheduleChangeApproval.SendPolicyEdit"/>.
/// </summary>
public static class ServerPolicyEditSender
{
    /// <summary>
    /// The answer of the server, or null if it did not answer: no connection (<paramref name="client"/> is null), a network
    /// or TLS error, the timeout, a 5xx, 401 (signature or time), 408, 429, 410 (removed device) or a body that is not
    /// valid. Another 4xx is a refusal: <c>Accepted = false</c>.
    /// </summary>
    public static async Task<DevicePolicyEditResult?> SendAsync(ServerDeviceClient? client, DevicePolicyEdit edit, CancellationToken cancellationToken)
    {
        if (client is null)
            return null;
        ServerResponse answer;
        try
        {
            answer = await client.SendPolicyEditAsync(edit, cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or TimeoutException)
        {
            return null;
        }

        if (answer.Status == 200)
        {
            try { return PolicyJson.Deserialize<DevicePolicyEditResult>(answer.Body); }
            catch (System.Text.Json.JsonException) { return null; }
        }
        return answer.Status is >= 400 and < 500 and not 401 and not 408 and not 429 and not DeviceRoutes.RemovedStatus
            ? new DevicePolicyEditResult(false, null)
            : null;
    }
}

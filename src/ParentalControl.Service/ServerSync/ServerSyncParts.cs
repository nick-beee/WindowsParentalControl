using System.Security.Cryptography;
using ParentalControl.Core.Data;
using ParentalControl.Core.Models;
using ParentalControl.Domain.Breaks;
using ParentalControl.Domain.PolicySync;

namespace ParentalControl.Service.ServerSync;

/// <summary>An open Device Key. Dispose it to close the key.</summary>
public sealed class DeviceKeyHandle(IDeviceKey key, IDisposable? owner) : IDisposable
{
    public IDeviceKey Key { get; } = key;

    public void Dispose() => owner?.Dispose();
}

/// <summary>
/// The Device Key of the PC (design D5): the CNG machine key <c>ParentalControl-Device</c> that the Admin app makes at
/// the Pairing. The service only opens it to sign; it never makes, exports or deletes it.
/// </summary>
public static class DeviceKeyStore
{
    public const string KeyName = "ParentalControl-Device";

    /// <summary>
    /// Opens the machine key. WinAPI: <c>NCryptOpenStorageProvider</c> (Microsoft Software Key Storage Provider) and
    /// <c>NCryptOpenKey</c> with <c>NCRYPT_MACHINE_KEY_FLAG</c>, through <see cref="CngKey.Open(string, CngProvider, CngKeyOpenOptions)"/>.
    /// Throws <see cref="CryptographicException"/> if the key does not exist or the process has no access.
    /// </summary>
    public static DeviceKeyHandle OpenMachineKey()
    {
        var cngKey = CngKey.Open(KeyName, CngProvider.MicrosoftSoftwareKeyStorageProvider, CngKeyOpenOptions.MachineKey);
        try
        {
            var ecdsa = new ECDsaCng(cngKey);
            return new DeviceKeyHandle(new EcdsaDeviceKey(ecdsa), new CompositeDisposable(ecdsa, cngKey));
        }
        catch
        {
            cngKey.Dispose();
            throw;
        }
    }

    private sealed class CompositeDisposable(params IDisposable[] items) : IDisposable
    {
        public void Dispose()
        {
            foreach (var item in items)
                item.Dispose();
        }
    }
}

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

/// <summary>No usage upload (until task 9.1).</summary>
public sealed class NoServerUsageUploader : IServerUsageUploader
{
    public Task UploadAsync(ServerDeviceClient client, CancellationToken cancellationToken) => Task.CompletedTask;
}

using ParentalControl.Server.Data;
using ParentalControl.Server.Devices;
using ParentalControl.Server.Security;

namespace ParentalControl.Server.Policy;

/// <summary>The devices that a policy change affects (design D10, D11).</summary>
public sealed record ChangeScope(bool AllDevices, string? DeviceId)
{
    /// <summary>No policy change: no revision (for example a refusal or a change of a removed device).</summary>
    public static ChangeScope None { get; } = new(false, null);

    /// <summary>A global change (App Categories, settings, a rule without a device scope): each device that is not removed.</summary>
    public static ChangeScope All { get; } = new(true, null);

    /// <summary>A change of one device (per-user policy, a device-scoped rule, a Bonus Grant, a Device Policy Edit).</summary>
    public static ChangeScope Device(string deviceId) => new(false, deviceId);
}

/// <summary>The result of the work of a change. <see cref="Refused"/> rolls back each write of the work.</summary>
public sealed record PolicyChange<T>(T Value, ChangeScope Scope, bool Refused);

public static class PolicyChange
{
    public static PolicyChange<T> ForDevice<T>(string deviceId, T value) => new(value, ChangeScope.Device(deviceId), false);
    public static PolicyChange<T> ForAll<T>(T value) => new(value, ChangeScope.All, false);
    public static PolicyChange<T> NoRevision<T>(T value) => new(value, ChangeScope.None, false);
    public static PolicyChange<T> Refuse<T>(T value) => new(value, ChangeScope.None, true);
}

/// <summary>The outcome of <see cref="PolicyService.Change{T}"/>.</summary>
/// <param name="Revisions">The new revision number of each affected device.</param>
/// <param name="InvalidPolicy">The reason if the full policy of a device is not valid; then nothing changed.</param>
public sealed record PolicyChangeOutcome<T>(T? Value, IReadOnlyDictionary<string, long> Revisions, string? InvalidPolicy, bool Refused);

/// <summary>
/// Runs each policy change of the server (tasks 4.1, 4.2, 4.4, 5.1). The work, the new revision of each affected device
/// and the audit entry of the work run in one <c>BEGIN IMMEDIATE</c> transaction. After the commit, the open polls of
/// these devices wake up, so the change reaches a connected PC in seconds.
/// </summary>
public sealed class PolicyService(ServerDatabase database, ServerSigningKey key, DeviceSignals signals, TimeProvider time)
{
    public PolicyChangeOutcome<T> Change<T>(Func<DbSession, DateTimeOffset, PolicyChange<T>> work)
    {
        var now = time.GetUtcNow();
        var revisions = new Dictionary<string, long>(StringComparer.Ordinal);
        PolicyChange<T> change;
        try
        {
            change = database.Write(db =>
            {
                var result = work(db, now);
                if (result.Refused)
                    throw new RefusedChangeException<T>(result.Value);
                foreach (var deviceId in Affected(db, result.Scope))
                    revisions[deviceId] = RevisionBuilder.BuildAndStore(db, key, deviceId, now);
                return result;
            });
        }
        catch (PolicyRefusedException ex)
        {
            return new PolicyChangeOutcome<T>(default, new Dictionary<string, long>(), ex.Message, false);
        }
        catch (RefusedChangeException<T> ex)
        {
            return new PolicyChangeOutcome<T>(ex.Value, new Dictionary<string, long>(), null, true);
        }

        signals.Wake(revisions.Keys);
        return new PolicyChangeOutcome<T>(change.Value, revisions, null, false);
    }

    private static List<string> Affected(DbSession db, ChangeScope scope)
    {
        if (scope.AllDevices)
            return DeviceRepository.ActiveIds(db);
        if (scope.DeviceId is { } id && DeviceRepository.Get(db, id) is { IsRemoved: false })
            return [id];
        return [];
    }

    // Rolls back the transaction of a refused change and carries its value out of it.
    private sealed class RefusedChangeException<T>(T value) : Exception("The change was refused.")
    {
        public T Value { get; } = value;
    }
}

using ParentalControl.Domain.PolicySync;
using ParentalControl.Server.Data;

namespace ParentalControl.Server.Devices;

/// <summary>
/// The nonces of the device requests in the table <c>seen_nonces</c> (design D5). Each record runs in its own
/// <c>BEGIN IMMEDIATE</c> transaction, so two requests with the same nonce cannot both pass. Entries older than
/// <see cref="DeviceRequestSignature.NonceRetention"/> are deleted at each record.
/// </summary>
public sealed class SqliteNonceStore(ServerDatabase database) : IRequestNonceStore
{
    public bool TryRecord(string deviceId, string nonce, DateTimeOffset serverNow) => database.Write(db =>
    {
        db.Execute("DELETE FROM seen_nonces WHERE seen_at_utc < $since",
            ("$since", DbSession.Time(serverNow - DeviceRequestSignature.NonceRetention)));
        var inserted = db.Execute(
            "INSERT OR IGNORE INTO seen_nonces (device_id, nonce, seen_at_utc) VALUES ($id, $nonce, $now)",
            ("$id", deviceId), ("$nonce", nonce), ("$now", DbSession.Time(serverNow)));
        return inserted == 1;
    });
}

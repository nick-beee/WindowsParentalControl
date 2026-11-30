using System.Globalization;
using ParentalControl.Domain.PolicySync;

namespace ParentalControl.Core.Data;

/// <summary>A Server Command with a result that the PC did not send to the server yet.</summary>
public sealed record UnsentCommandResult(string CommandId, string Result, string? Detail);

/// <summary>
/// The ids of the Server Commands that the PC got (table <c>server_commands</c>, design D18). The PC writes the id before
/// it runs the command, so a replay or a second delivery never runs it again. It keeps the ids for
/// <see cref="Retention"/>; a command that is older is past its expiry anyway.
/// </summary>
public sealed class ServerCommandRepository : IServerCommandLog
{
    public static readonly TimeSpan Retention = TimeSpan.FromDays(7);

    /// <summary>The time of the receipt: the server time of the request clock, else the system clock.</summary>
    private readonly Func<DateTimeOffset> _now;

    public ServerCommandRepository(Func<DateTimeOffset> now) => _now = now ?? throw new ArgumentNullException(nameof(now));

    /// <summary>Writes the id in one statement. False if the id is already in the table.</summary>
    public bool TryRecord(ServerCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        using var connection = DatabaseManager.CreateConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT OR IGNORE INTO server_commands (command_id, kind, user_sid, received_at_utc, result, result_detail, result_sent)
            VALUES (@id, @kind, @sid, @at, NULL, NULL, 0)
            """;
        cmd.Parameters.AddWithValue("@id", command.CommandId);
        cmd.Parameters.AddWithValue("@kind", ServerCommandCheck.WireName(command.Kind));
        cmd.Parameters.AddWithValue("@sid", command.Sid);
        cmd.Parameters.AddWithValue("@at", ToDb(_now()));
        return cmd.ExecuteNonQuery() == 1;
    }

    /// <summary>Saves the result of a command. The worker sends it to the server, now or later.</summary>
    public static void SetResult(string commandId, string result, string? detail)
    {
        using var connection = DatabaseManager.CreateConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "UPDATE server_commands SET result = @result, result_detail = @detail, result_sent = 0 WHERE command_id = @id";
        cmd.Parameters.AddWithValue("@id", commandId);
        cmd.Parameters.AddWithValue("@result", result);
        cmd.Parameters.AddWithValue("@detail", (object?)detail ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    /// <summary>The server has the result of the command.</summary>
    public static void MarkResultSent(string commandId)
    {
        using var connection = DatabaseManager.CreateConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "UPDATE server_commands SET result_sent = 1 WHERE command_id = @id";
        cmd.Parameters.AddWithValue("@id", commandId);
        cmd.ExecuteNonQuery();
    }

    /// <summary>The results that the server does not have yet, oldest first.</summary>
    public static List<UnsentCommandResult> GetUnsentResults()
    {
        using var connection = DatabaseManager.CreateConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT command_id, result, result_detail FROM server_commands
            WHERE result IS NOT NULL AND result_sent = 0 ORDER BY received_at_utc
            """;
        var list = new List<UnsentCommandResult>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
            list.Add(new UnsentCommandResult(reader.GetString(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2)));
        return list;
    }

    /// <summary>
    /// The service starts: a command with an id but without a result did not run to its end (the service stopped). It
    /// never runs again; it gets the result <paramref name="result"/>, so the server does not wait for it.
    /// </summary>
    public static int FailUnfinished(string result, string detail)
    {
        using var connection = DatabaseManager.CreateConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "UPDATE server_commands SET result = @result, result_detail = @detail, result_sent = 0 WHERE result IS NULL";
        cmd.Parameters.AddWithValue("@result", result);
        cmd.Parameters.AddWithValue("@detail", detail);
        return cmd.ExecuteNonQuery();
    }

    /// <summary>Deletes the ids that are older than <see cref="Retention"/> before <paramref name="now"/>.</summary>
    public static int DeleteExpired(DateTimeOffset now)
    {
        using var connection = DatabaseManager.CreateConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "DELETE FROM server_commands WHERE received_at_utc < @cutoff";
        cmd.Parameters.AddWithValue("@cutoff", ToDb(now - Retention));
        return cmd.ExecuteNonQuery();
    }

    /// <summary>True if the table has the id (for the tests and the status).</summary>
    public static bool Contains(string commandId)
    {
        using var connection = DatabaseManager.CreateConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM server_commands WHERE command_id = @id";
        cmd.Parameters.AddWithValue("@id", commandId);
        return Convert.ToInt32(cmd.ExecuteScalar()) > 0;
    }

    // A fixed form in UTC, so the text order is the time order.
    private static string ToDb(DateTimeOffset time) =>
        time.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture);
}

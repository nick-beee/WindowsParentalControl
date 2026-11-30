using Microsoft.Data.Sqlite;
using ParentalControl.Server.Hosting;

namespace ParentalControl.Server.Data;

/// <summary>
/// The database of the Policy Server: one SQLite file <c>server.db</c> in the data folder (design D3). Each request
/// opens its own connection (the pool keeps them open). Use <see cref="Read{T}"/> for reads and
/// <see cref="Write{T}"/> for each change: a write runs in one <c>BEGIN IMMEDIATE</c> transaction, so two writers
/// never interleave. The repositories in this folder take a <see cref="DbSession"/> and never open a connection.
/// </summary>
public sealed class ServerDatabase
{
    private readonly string _connectionString;

    public ServerDatabase(ServerOptions options)
    {
        Path = options.DatabasePath;
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            ForeignKeys = true,
            Pooling = true,
            DefaultTimeout = 30,
        }.ToString();
    }

    public string Path { get; }

    /// <summary>
    /// Makes the data folder and the database file (mode 0700 and 0600: the file holds the TOTP secret) and brings
    /// the schema to <see cref="ServerSchema.CurrentVersion"/>. The server calls it one time at its start.
    /// </summary>
    public void Initialize()
    {
        var folder = System.IO.Path.GetDirectoryName(Path)!;
        PrivateFiles.EnsureDirectory(folder);
        PrivateFiles.EnsureEmptyFile(Path);
        using var connection = OpenConnection();
        ServerSchema.Migrate(connection);
    }

    /// <summary>Runs <paramref name="work"/> on a connection without a transaction (reads only).</summary>
    public T Read<T>(Func<DbSession, T> work)
    {
        using var connection = OpenConnection();
        return work(new DbSession(connection, null));
    }

    /// <summary>Runs <paramref name="work"/> in one <c>BEGIN IMMEDIATE</c> transaction and commits it.</summary>
    public T Write<T>(Func<DbSession, T> work)
    {
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: false);
        var result = work(new DbSession(connection, transaction));
        transaction.Commit();
        return result;
    }

    public void Write(Action<DbSession> work) => Write(db =>
    {
        work(db);
        return true;
    });

    private SqliteConnection OpenConnection()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }
}

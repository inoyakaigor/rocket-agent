using System.Globalization;
using Microsoft.Data.Sqlite;

namespace RocketAgent.Core;

/// <summary>
/// The one SQLite file both binaries share: WAL, <c>busy_timeout=5000</c>, short writes, no
/// coordination between processes (SPEC §1). Two entry points, because schema ownership is
/// the whole point: the watcher creates and migrates, the reader only opens.
/// </summary>
public sealed class SqliteCache : IDisposable
{
    /// <summary>SPEC §1: contention over the single writer is resolved by this timeout alone.</summary>
    private const int BusyTimeoutMs = 5000;

    private readonly SqliteConnection _connection;
    private readonly SqliteRoomStore _rooms;
    private readonly SqliteMessageStore _messages;
    private readonly SqliteFileStore _files;
    private readonly SqliteRunStore _runs;

    private SqliteCache(SqliteConnection connection)
    {
        _connection = connection;
        _rooms = new SqliteRoomStore(connection);
        _messages = new SqliteMessageStore(connection);
        _files = new SqliteFileStore(connection);
        _runs = new SqliteRunStore(connection);
    }

    /// <summary>
    /// Watcher entry point: creates the file if it is not there, applies
    /// <see cref="CacheSchema"/>, turns on WAL and sets <c>busy_timeout</c>. There is exactly
    /// one schema writer and by construction it starts first (SPEC §1).
    /// </summary>
    public static SqliteCache CreateForWatcher(string databasePath)
    {
        var folder = Path.GetDirectoryName(databasePath);
        if (!string.IsNullOrEmpty(folder))
        {
            Directory.CreateDirectory(folder);
        }

        var connection = Open(databasePath, SqliteOpenMode.ReadWriteCreate);
        CacheSchema.Apply(connection);
        return new SqliteCache(connection);
    }

    /// <summary>
    /// Reader entry point: opens an existing file and nothing more. A missing file or a
    /// schema version other than <see cref="CacheSchema.Version"/> is a
    /// <see cref="CacheUnavailableException"/> telling the user to run the watcher first —
    /// never an attempt to create or migrate anything (SPEC §1).
    /// </summary>
    public static SqliteCache OpenForReader(string databasePath)
    {
        if (!File.Exists(databasePath))
        {
            // Checked before opening, and opened without ReadWriteCreate afterwards: a reader
            // that created the file would put a second schema writer into the system (SPEC §1).
            throw new CacheUnavailableException(
                $"no cache at '{databasePath}' — run the watcher first, it owns the schema");
        }

        var connection = Open(databasePath, SqliteOpenMode.ReadWrite);

        var version = CacheSchema.ReadVersion(connection);
        if (version != CacheSchema.Version)
        {
            connection.Dispose();
            throw new CacheUnavailableException(
                $"cache schema version is {version.ToString(CultureInfo.InvariantCulture)}, "
                + $"this build expects {CacheSchema.Version.ToString(CultureInfo.InvariantCulture)} — "
                + "run the watcher first, it owns the schema");
        }

        return new SqliteCache(connection);
    }

    /// <summary>The <c>rooms</c> table behind the interface the in-memory fake also satisfies.</summary>
    public IRoomStore Rooms => _rooms;

    /// <summary>The <c>messages</c> table behind the interface the in-memory fake also satisfies.</summary>
    public IMessageStore Messages => _messages;

    /// <summary>The <c>files</c> table of SPEC §4 — attachment rows, not the bytes.</summary>
    public IFileStore Files => _files;

    /// <summary>The <c>agent_runs</c> table of SPEC §4 — the classification queue and its results.</summary>
    public IRunStore Runs => _runs;

    /// <summary>The underlying connection, open for as long as the cache is.</summary>
    public SqliteConnection Connection => _connection;

    /// <summary>What this connection actually runs with (SPEC §1).</summary>
    public CachePragmas Pragmas() => new()
    {
        JournalMode = ReadPragma("journal_mode") ?? string.Empty,

        // busy_timeout lives on the connection and not in the file, so it is reported as a value
        // rather than being observable by opening the database again (SPEC §1).
        BusyTimeoutMs = int.Parse(ReadPragma("busy_timeout") ?? "0", CultureInfo.InvariantCulture),
    };

    public void Dispose() => _connection.Dispose();

    private static SqliteConnection Open(string databasePath, SqliteOpenMode mode)
    {
        var connection = new SqliteConnection(
            new SqliteConnectionStringBuilder
            {
                DataSource = databasePath,
                Mode = mode,
            }.ToString());

        connection.Open();

        using var command = connection.CreateCommand();

        // SPEC §1: WAL is what makes two writers on one file work at all, and busy_timeout is the
        // only coordination between them. Both are set on every connection — the reader is a
        // writer towards the cache too.
        command.CommandText =
            $"PRAGMA journal_mode = WAL; PRAGMA busy_timeout = {BusyTimeoutMs.ToString(CultureInfo.InvariantCulture)};";
        command.ExecuteNonQuery();

        CacheFunctions.Register(connection);
        return connection;
    }

    private string? ReadPragma(string name)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = $"PRAGMA {name}";
        var value = command.ExecuteScalar();
        return value is null or DBNull ? null : Convert.ToString(value, CultureInfo.InvariantCulture);
    }
}

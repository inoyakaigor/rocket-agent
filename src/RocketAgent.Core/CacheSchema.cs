using System.Globalization;
using Microsoft.Data.Sqlite;

namespace RocketAgent.Core;

/// <summary>
/// The four tables of SPEC §4 and the version stamp that goes with them. The watcher owns
/// this: it is the only component that ever runs <see cref="Apply"/>, which is what removes
/// the race for <c>CREATE TABLE</c> on first start (SPEC §1).
/// </summary>
public static class CacheSchema
{
    /// <summary>
    /// The version the watcher stamps and the reader demands. Stored in
    /// <c>PRAGMA user_version</c> rather than a fifth table: SPEC §4 allows no column that is
    /// not needed right now, and SQLite already carries this one field for free.
    /// </summary>
    public const int Version = 2;

    /// <summary>
    /// SPEC §4 verbatim. <c>IF NOT EXISTS</c> everywhere, because starting the watcher over an
    /// existing file is the normal case and not a migration (SPEC §1).
    /// </summary>
    private const string Ddl =
        """
        CREATE TABLE IF NOT EXISTS rooms (
          id                TEXT PRIMARY KEY,
          kind              TEXT NOT NULL,          -- 'd' | 'c' | 'p'
          name              TEXT,                   -- slug from rooms.get
          fname             TEXT,                   -- what the human sees in the client
          server_updated_at TEXT,                   -- _updatedAt from rooms.get
          synced_from       TEXT,                   -- lower bound of coverage and the walk cursor;
                                                    -- NULL = the walk has not started
          synced_updates_ms INTEGER,                -- watermark of the UPDATED chain, milliseconds
          synced_deletes_ms INTEGER,                -- watermark of the DELETED chain, milliseconds
          checked_at        TEXT,                   -- when the server was last asked about it
          depth             TEXT NOT NULL DEFAULT 'unset',    -- 'unset'|'none'|'recent'|'full'
          attention         TEXT NOT NULL DEFAULT 'mentions', -- 'ignore'|'mentions'|'digest'
          backfill_done     INTEGER NOT NULL DEFAULT 0,
          accessible        INTEGER NOT NULL DEFAULT 1
        );

        CREATE TABLE IF NOT EXISTS messages (
          id          TEXT PRIMARY KEY,
          room_id     TEXT NOT NULL,
          tmid        TEXT,                          -- id of the thread root, NULL for roots
          author      TEXT NOT NULL,
          ts          TEXT NOT NULL,
          updated_at  TEXT NOT NULL,
          text        TEXT,
          mentions_me INTEGER NOT NULL DEFAULT 0,
          deleted     INTEGER NOT NULL DEFAULT 0,
          raw         TEXT NOT NULL                  -- server response verbatim, JSON
        );
        CREATE INDEX IF NOT EXISTS idx_messages_room_ts ON messages(room_id, ts);
        CREATE INDEX IF NOT EXISTS idx_messages_tmid    ON messages(tmid);

        CREATE TABLE IF NOT EXISTS files (
          file_id       TEXT PRIMARY KEY,
          message_id    TEXT NOT NULL,
          room_id       TEXT NOT NULL,
          name          TEXT NOT NULL,
          mime          TEXT,
          size          INTEGER,
          local_path    TEXT,                        -- NULL = not downloaded yet
          downloaded_at TEXT
        );

        CREATE TABLE IF NOT EXISTS agent_runs (
          id          INTEGER PRIMARY KEY AUTOINCREMENT,
          -- SPEC §4, §10: the message of a personal run, the room of a digest one. Named
          -- neutrally because a column called message_id holding a room id would be a lie in
          -- the schema, and a second column for the one case is a column SPEC §4 does not allow.
          subject_id  TEXT NOT NULL,
          category    TEXT NOT NULL,                 -- category name or 'unclassified'
          mode        TEXT,                          -- NULL for 'unclassified'
          status      TEXT NOT NULL,
          report      TEXT,
          -- SPEC §4, §10, §14: two moments and not one. queued_at is when the row was written,
          -- started_at when the classifier actually began; the queue is drained one run at a
          -- time, so the gap between them is the wait and belongs to nobody's duration. One
          -- column called started_at holding the first of the two made the database answer
          -- "25 minutes average" where the log said 15 to 28 seconds.
          queued_at   TEXT NOT NULL,
          started_at  TEXT,                          -- NULL while the run is still pending
          finished_at TEXT
        );
        CREATE INDEX IF NOT EXISTS idx_runs_queued ON agent_runs(queued_at);
        """;

    /// <summary>
    /// From version 1 to 2: <c>started_at</c> held the queueing moment, so it is renamed to what
    /// it always was and a real <c>started_at</c> is added beside it (docs/bugs/14).
    ///
    /// Existing rows get no <c>started_at</c> — <c>NULL</c>, not a guess. The moment was never
    /// recorded, and filling it from <c>queued_at</c> would manufacture exactly the number this
    /// change exists to stop reporting.
    /// </summary>
    private const string ToVersion2 =
        """
        ALTER TABLE agent_runs RENAME COLUMN started_at TO queued_at;
        ALTER TABLE agent_runs ADD COLUMN started_at TEXT;
        DROP INDEX IF EXISTS idx_runs_started;
        CREATE INDEX IF NOT EXISTS idx_runs_queued ON agent_runs(queued_at);
        """;

    /// <summary>The four tables of SPEC §4 — and nothing else.</summary>
    public static IReadOnlyList<string> Tables { get; } = ["rooms", "messages", "files", "agent_runs"];

    /// <summary>The indexes declared in SPEC §4.</summary>
    public static IReadOnlyList<string> Indexes { get; } =
        ["idx_messages_room_ts", "idx_messages_tmid", "idx_runs_queued"];

    /// <summary>
    /// Creates the tables and indexes, brings an older file up to date, and stamps
    /// <see cref="Version"/>. Watcher only — <c>rocket-reader</c> never creates and never
    /// migrates (SPEC §1), which is the whole reason the step lives here and not at both ends.
    /// </summary>
    public static void Apply(SqliteConnection connection)
    {
        // Before the DDL, not after: `CREATE TABLE IF NOT EXISTS` would leave an existing
        // agent_runs untouched and the DDL's own shape would then disagree with the file.
        Migrate(connection);

        using var tables = connection.CreateCommand();
        tables.CommandText = Ddl;
        tables.ExecuteNonQuery();

        // Forward only (docs/bugs/33). Migrate above refuses to downgrade a file a newer build
        // wrote — and this line used to undo that refusal one statement later, stamping its own
        // version over the newer one. An older binary left lying around then poisoned the file
        // for every newer one: the schema stayed migrated, the stamp went back, and the next
        // start tried to apply a migration that had already been applied.
        //
        // Measured 8 October on the live cache: a build published in August, still in
        // bin\…\win-x64 and started by hand, had stamped 1 over a 2, and the current build died
        // on «duplicate column name: queued_at».
        if (ReadVersion(connection) >= Version)
        {
            return;
        }

        // PRAGMA takes no parameter placeholder, so the value is interpolated — it is a compile
        // time constant of ours and never data from outside.
        using var stamp = connection.CreateCommand();
        stamp.CommandText = $"PRAGMA user_version = {Version.ToString(CultureInfo.InvariantCulture)}";
        stamp.ExecuteNonQuery();
    }

    /// <summary>
    /// Brings a file stamped with an earlier version up to <see cref="Version"/>. A file nobody
    /// stamped is version <c>0</c> and needs nothing: either it is empty and the DDL below
    /// creates the current shape, or it predates the stamp entirely, which never shipped.
    ///
    /// Each step runs inside a transaction of its own, so a file is either fully migrated or
    /// untouched — a half-renamed <c>agent_runs</c> is a file neither build can open.
    /// </summary>
    private static void Migrate(SqliteConnection connection)
    {
        var version = ReadVersion(connection);

        // A future file is left alone and not downgraded: the newer build that wrote it knows
        // things this one does not, and OpenForReader refuses it by version anyway.
        if (version is 0 || version >= Version)
        {
            return;
        }

        // Asked of the file and not of the stamp (docs/bugs/33): a stamp can be wrong — an older
        // build used to write its own version over a newer one — and a migration applied twice
        // is a crash at startup, which is the worst place for one. The column is the fact; the
        // number is a claim about it.
        if (version < 2 && !HasColumn(connection, "agent_runs", "queued_at"))
        {
            Step(connection, ToVersion2);
        }
    }

    private static void Step(SqliteConnection connection, string sql)
    {
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();

        command.Transaction = transaction;
        command.CommandText = sql;
        command.ExecuteNonQuery();

        transaction.Commit();
    }

    /// <summary>Reads the stamped version back, <c>0</c> on a database nobody stamped.</summary>
    /// <summary>
    /// Whether the table already has the column — the question that tells a migration which has
    /// run from one which has not, when the stamp cannot be trusted (docs/bugs/33).
    /// </summary>
    private static bool HasColumn(SqliteConnection connection, string table, string column)
    {
        using var command = connection.CreateCommand();

        // No placeholder in a PRAGMA, and both arguments are constants of ours.
        command.CommandText = $"PRAGMA table_info({table})";

        using var reader = command.ExecuteReader();

        while (reader.Read())
        {
            if (string.Equals(reader.GetString(1), column, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    public static int ReadVersion(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version";
        var value = command.ExecuteScalar();
        return value is null or DBNull ? 0 : Convert.ToInt32(value, CultureInfo.InvariantCulture);
    }
}

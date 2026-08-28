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
    public const int Version = 1;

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
          started_at  TEXT NOT NULL,
          finished_at TEXT
        );
        CREATE INDEX IF NOT EXISTS idx_runs_started ON agent_runs(started_at);
        """;

    /// <summary>The four tables of SPEC §4 — and nothing else.</summary>
    public static IReadOnlyList<string> Tables { get; } = ["rooms", "messages", "files", "agent_runs"];

    /// <summary>The indexes declared in SPEC §4.</summary>
    public static IReadOnlyList<string> Indexes { get; } =
        ["idx_messages_room_ts", "idx_messages_tmid", "idx_runs_started"];

    /// <summary>
    /// Creates the tables and indexes and stamps <see cref="Version"/>. Watcher only —
    /// <c>rocket-reader</c> never creates and never migrates (SPEC §1).
    /// </summary>
    public static void Apply(SqliteConnection connection)
    {
        using var tables = connection.CreateCommand();
        tables.CommandText = Ddl;
        tables.ExecuteNonQuery();

        // PRAGMA takes no parameter placeholder, so the value is interpolated — it is a compile
        // time constant of ours and never data from outside.
        using var stamp = connection.CreateCommand();
        stamp.CommandText = $"PRAGMA user_version = {Version.ToString(CultureInfo.InvariantCulture)}";
        stamp.ExecuteNonQuery();
    }

    /// <summary>Reads the stamped version back, <c>0</c> on a database nobody stamped.</summary>
    public static int ReadVersion(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version";
        var value = command.ExecuteScalar();
        return value is null or DBNull ? 0 : Convert.ToInt32(value, CultureInfo.InvariantCulture);
    }
}

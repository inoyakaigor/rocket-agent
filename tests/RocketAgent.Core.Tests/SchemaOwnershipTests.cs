using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §1, §4 — the watcher owns the schema and the reader never touches it. The expected
/// table and column lists are spelled out here rather than read from the code under test: a
/// test that takes its expectation from the thing it checks cannot notice that thing being
/// wrong.
/// </summary>
[Collection(SqliteTests.Name)]
public sealed class SchemaOwnershipTests
{
    [Fact]
    public void WatcherCreatesTheDatabaseFile()
    {
        using var temp = new TempCacheFile();

        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);

        Assert.True(temp.DatabaseExists);
    }

    /// <summary>Four tables — not one more (SPEC §4).</summary>
    [Fact]
    public void WatcherCreatesExactlyTheFourTablesOfTheSpec()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);

        var tables = temp.Column(
            "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%' ORDER BY name");

        Assert.Equal(new[] { "agent_runs", "files", "messages", "rooms" }, tables);
    }

    [Fact]
    public void RoomsTableHasTheColumnsOfTheSpec()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);

        Assert.Equal(
            new[]
            {
                "id", "kind", "name", "fname", "server_updated_at", "synced_from",
                "synced_updates_ms", "synced_deletes_ms", "checked_at", "depth", "attention",
                "backfill_done", "accessible",
            },
            temp.Columns("rooms"));
    }

    [Fact]
    public void MessagesTableHasTheColumnsOfTheSpec()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);

        Assert.Equal(
            new[]
            {
                "id", "room_id", "tmid", "author", "ts", "updated_at", "text", "mentions_me",
                "deleted", "raw",
            },
            temp.Columns("messages"));
    }

    [Fact]
    public void FilesTableHasTheColumnsOfTheSpec()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);

        Assert.Equal(
            new[]
            {
                "file_id", "message_id", "room_id", "name", "mime", "size", "local_path",
                "downloaded_at",
            },
            temp.Columns("files"));
    }

    [Fact]
    public void AgentRunsTableHasTheColumnsOfTheSpec()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);

        Assert.Equal(
            new[]
            {
                "id", "subject_id", "category", "mode", "status", "report", "queued_at",
                "started_at", "finished_at",
            },
            temp.Columns("agent_runs"));
    }

    [Fact]
    public void WatcherCreatesTheThreeIndexesOfTheSpec()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);

        var indexes = temp.Column(
            "SELECT name FROM sqlite_master WHERE type = 'index' AND name NOT LIKE 'sqlite_%' ORDER BY name");

        Assert.Equal(
            new[] { "idx_messages_room_ts", "idx_messages_tmid", "idx_runs_queued" },
            indexes);
    }

    /// <summary>
    /// "Not triaged yet" is the default, so no history is downloaded until a human has looked
    /// at the room (SPEC §4, §9).
    /// </summary>
    [Fact]
    public void NewRoomRowDefaultsToUnsetDepth()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);
        temp.Execute("INSERT INTO rooms (id, kind) VALUES ('r-1', 'c')");

        Assert.Equal("unset", temp.Scalar("SELECT depth FROM rooms WHERE id = 'r-1'"));
    }

    /// <summary>Until triaged a room stays quiet, but a mention is not lost (SPEC §4).</summary>
    [Fact]
    public void NewRoomRowDefaultsToMentionsAttention()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);
        temp.Execute("INSERT INTO rooms (id, kind) VALUES ('r-1', 'c')");

        Assert.Equal("mentions", temp.Scalar("SELECT attention FROM rooms WHERE id = 'r-1'"));
    }

    [Fact]
    public void NewRoomRowDefaultsToBackfillNotDone()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);
        temp.Execute("INSERT INTO rooms (id, kind) VALUES ('r-1', 'c')");

        Assert.Equal("0", temp.Scalar("SELECT backfill_done FROM rooms WHERE id = 'r-1'"));
    }

    /// <summary>
    /// <c>accessible</c> is about losing access, not lacking it: a fresh row starts reachable
    /// (SPEC §4).
    /// </summary>
    [Fact]
    public void NewRoomRowDefaultsToAccessible()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);
        temp.Execute("INSERT INTO rooms (id, kind) VALUES ('r-1', 'c')");

        Assert.Equal("1", temp.Scalar("SELECT accessible FROM rooms WHERE id = 'r-1'"));
    }

    [Fact]
    public void NewMessageRowDefaultsToNotMentioningMe()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);
        temp.Execute(
            """
            INSERT INTO messages (id, room_id, author, ts, updated_at, raw)
            VALUES ('m-1', 'r-1', 'a.petrov', '2026-08-15T16:08:12.933Z', '2026-08-15T16:08:12.933Z', '{}')
            """);

        Assert.Equal("0", temp.Scalar("SELECT mentions_me FROM messages WHERE id = 'm-1'"));
    }

    [Fact]
    public void NewMessageRowDefaultsToNotDeleted()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);
        temp.Execute(
            """
            INSERT INTO messages (id, room_id, author, ts, updated_at, raw)
            VALUES ('m-1', 'r-1', 'a.petrov', '2026-08-15T16:08:12.933Z', '2026-08-15T16:08:12.933Z', '{}')
            """);

        Assert.Equal("0", temp.Scalar("SELECT deleted FROM messages WHERE id = 'm-1'"));
    }

    /// <summary>The version the reader compares against has to be stamped (SPEC §1).</summary>
    [Fact]
    public void WatcherStampsTheSchemaVersion()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);

        Assert.Equal(CacheSchema.Version.ToString(), temp.Scalar("PRAGMA user_version"));
    }

    /// <summary>Running the watcher twice over the same file is normal, not an error (SPEC §1).</summary>
    [Fact]
    public void SecondWatcherStartOverAnExistingFileKeepsTheFourTables()
    {
        using var temp = new TempCacheFile();
        using (var first = SqliteCache.CreateForWatcher(temp.DatabasePath))
        {
        }

        using var second = SqliteCache.CreateForWatcher(temp.DatabasePath);

        var tables = temp.Column(
            "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%' ORDER BY name");

        Assert.Equal(new[] { "agent_runs", "files", "messages", "rooms" }, tables);
    }

    /// <summary>
    /// The reader finds no file and says so, instead of creating one — there is exactly one
    /// schema writer and it is the watcher (SPEC §1).
    /// </summary>
    [Fact]
    public void ReaderRefusesToOpenAMissingDatabase()
    {
        using var temp = new TempCacheFile();

        Assert.Throws<CacheUnavailableException>(() => SqliteCache.OpenForReader(temp.DatabasePath));
    }

    [Fact]
    public void ReaderDoesNotCreateTheDatabaseFileItFailedToFind()
    {
        using var temp = new TempCacheFile();

        Record.Exception(() => SqliteCache.OpenForReader(temp.DatabasePath));

        Assert.False(temp.DatabaseExists);
    }

    /// <summary>The message has to send the human to the watcher, not just report a code.</summary>
    [Fact]
    public void MissingDatabaseErrorNamesTheWatcherAsTheFix()
    {
        using var temp = new TempCacheFile();

        var error = Assert.Throws<CacheUnavailableException>(
            () => SqliteCache.OpenForReader(temp.DatabasePath));

        Assert.Contains("watcher", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A schema of the wrong version is a stop, not a thing to migrate under itself (SPEC §1).
    /// </summary>
    [Fact]
    public void ReaderRefusesADatabaseStampedWithAnotherSchemaVersion()
    {
        using var temp = new TempCacheFile();
        using (var watcher = SqliteCache.CreateForWatcher(temp.DatabasePath))
        {
        }

        temp.Execute($"PRAGMA user_version = {CacheSchema.Version + 1}");

        Assert.Throws<CacheUnavailableException>(() => SqliteCache.OpenForReader(temp.DatabasePath));
    }

    [Fact]
    public void SchemaVersionMismatchErrorReportsBothVersions()
    {
        using var temp = new TempCacheFile();
        using (var watcher = SqliteCache.CreateForWatcher(temp.DatabasePath))
        {
        }

        temp.Execute($"PRAGMA user_version = {CacheSchema.Version + 1}");

        var error = Assert.Throws<CacheUnavailableException>(
            () => SqliteCache.OpenForReader(temp.DatabasePath));

        Assert.Contains((CacheSchema.Version + 1).ToString(), error.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The reader is a writer towards the cache but never towards the schema: opening an
    /// existing database of the right version leaves the version where it was (SPEC §1).
    /// </summary>
    [Fact]
    public void ReaderLeavesTheSchemaVersionAloneOnADatabaseItAccepts()
    {
        using var temp = new TempCacheFile();
        using (var watcher = SqliteCache.CreateForWatcher(temp.DatabasePath))
        {
        }

        using var reader = SqliteCache.OpenForReader(temp.DatabasePath);

        Assert.Equal(CacheSchema.Version.ToString(), temp.Scalar("PRAGMA user_version"));
    }
}

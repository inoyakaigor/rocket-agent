using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §1 — one file, WAL, <c>busy_timeout=5000</c>, two writers and no coordination
/// between them.
/// </summary>
[Collection(SqliteTests.Name)]
public sealed class CacheConnectionModeTests
{
    /// <summary>Two writers on one file only work because of WAL (SPEC §1).</summary>
    [Fact]
    public void CacheConnectionRunsInWalMode()
    {
        using var temp = new TempCacheFile();

        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);

        Assert.Equal("wal", cache.Pragmas().JournalMode, ignoreCase: true);
    }

    /// <summary>
    /// WAL is a property of the file, so the other process sees it without being told —
    /// which is the whole reason it is set at all.
    /// </summary>
    [Fact]
    public void WalModeIsRecordedInTheFileItself()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);

        Assert.Equal("wal", temp.Scalar("PRAGMA journal_mode"), ignoreCase: true);
    }

    /// <summary>
    /// Contention over the writer is resolved by the timeout and nothing else — the literal
    /// comes from SPEC §1, not from the code under test.
    /// </summary>
    [Fact]
    public void CacheConnectionSetsTheBusyTimeoutOfTheSpec()
    {
        using var temp = new TempCacheFile();

        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);

        Assert.Equal(5000, cache.Pragmas().BusyTimeoutMs);
    }

    /// <summary>The reader is a writer towards the cache, so it needs the same timeout (SPEC §1).</summary>
    [Fact]
    public void ReaderConnectionSetsTheBusyTimeoutToo()
    {
        using var temp = new TempCacheFile();
        using (var watcher = SqliteCache.CreateForWatcher(temp.DatabasePath))
        {
        }

        using var reader = SqliteCache.OpenForReader(temp.DatabasePath);

        Assert.Equal(5000, reader.Pragmas().BusyTimeoutMs);
    }

    /// <summary>Both writers reach the same file, so both rows are there afterwards (SPEC §1).</summary>
    [Fact]
    public void TwoWritersOnOneFileBothLandTheirRows()
    {
        using var temp = new TempCacheFile();
        using var watcher = SqliteCache.CreateForWatcher(temp.DatabasePath);
        using var reader = SqliteCache.OpenForReader(temp.DatabasePath);
        watcher.Rooms.Save(CacheRows.Room());

        watcher.Messages.Upsert(CacheRows.Message("m-from-watcher"));
        reader.Messages.Upsert(CacheRows.Message("m-from-reader"));

        Assert.Equal("2", temp.Scalar("SELECT COUNT(*) FROM messages"));
    }

    /// <summary>
    /// A write that meets a held write lock waits it out and goes through. Without
    /// <c>busy_timeout</c> the same call comes back as "database is locked" at once — which is
    /// exactly the failure SPEC §1 buys off, since no coordination between the two processes
    /// exists. One process, two connections: the real two-process case is not reproducible in a
    /// unit test, and the lock is the same lock.
    /// </summary>
    [Fact]
    public async Task WriteThatMeetsAHeldLockWaitsInsteadOfFailing()
    {
        using var temp = new TempCacheFile();
        using var watcher = SqliteCache.CreateForWatcher(temp.DatabasePath);
        using var second = SqliteCache.OpenForReader(temp.DatabasePath);
        watcher.Rooms.Save(CacheRows.Room());

        using var holder = temp.OpenRaw();
        using var held = holder.BeginTransaction();
        using (var takeTheWriteLock = holder.CreateCommand())
        {
            takeTheWriteLock.Transaction = held;
            takeTheWriteLock.CommandText =
                """
                INSERT INTO messages (id, room_id, author, ts, updated_at, raw)
                VALUES ('m-lock', 'room-crm-frontend', 'a.petrov',
                        '2026-08-15T16:08:12.933Z', '2026-08-15T16:08:12.933Z', '{}')
                """;
            takeTheWriteLock.ExecuteNonQuery();
        }

        var blocked = Task.Run(() => second.Messages.Upsert(CacheRows.Message("m-waited")));
        held.Commit();
        await blocked;

        Assert.NotNull(second.Messages.Find("m-waited"));
    }
}

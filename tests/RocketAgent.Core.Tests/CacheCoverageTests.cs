using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §4, §6 — guaranteed coverage of a room is <c>[synced_from, MAX(ts)]</c>. The lower
/// bound is the cursor of the backwards walk and never <c>MIN(ts)</c>: the delta can bring in a
/// message older than the coverage, and reading the column as a minimum would silently widen
/// the promise onto a range nobody read.
/// </summary>
[Collection(SqliteTests.Name)]
public sealed class CacheCoverageTests
{
    [Fact]
    public void MaxTsIsTheNewestTsOfTheRoom()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);
        var newest = CacheRows.Ts;
        cache.Messages.Upsert(CacheRows.Message("m-old", ts: newest.AddDays(-5)));
        cache.Messages.Upsert(CacheRows.Message("m-new", ts: newest));

        Assert.Equal(newest, cache.Messages.MaxTs(CacheRows.RoomId));
    }

    [Fact]
    public void MaxTsIsNullWhenNothingOfTheRoomIsCached()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);

        Assert.Null(cache.Messages.MaxTs(CacheRows.RoomId));
    }

    [Fact]
    public void MaxTsIgnoresMessagesOfOtherRooms()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);
        cache.Messages.Upsert(CacheRows.Message("m-mine", roomId: "room-a", ts: CacheRows.Ts.AddDays(-5)));
        cache.Messages.Upsert(CacheRows.Message("m-theirs", roomId: "room-b", ts: CacheRows.Ts));

        Assert.Equal(CacheRows.Ts.AddDays(-5), cache.Messages.MaxTs("room-a"));
    }

    /// <summary>
    /// A year-old edit arriving through the delta is written, and the boundary stays where the
    /// walk left it (SPEC §6).
    /// </summary>
    [Fact]
    public void WritingAMessageOlderThanCoverageDoesNotMoveSyncedFrom()
    {
        var syncedFrom = CacheRows.Ts.AddDays(-30);
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);
        cache.Rooms.Save(CacheRows.Room(syncedFrom: syncedFrom));

        cache.Messages.Upsert(CacheRows.Message("m-ancient", ts: CacheRows.Ts.AddDays(-400)));

        Assert.Equal(syncedFrom, cache.Rooms.Find(CacheRows.RoomId)!.SyncedFrom);
    }

    /// <summary>
    /// The same fact stated as the rule it protects: after that write the two values differ, so
    /// anything computing coverage from <c>MIN(ts)</c> would report a wider range than was read
    /// (SPEC §4).
    /// </summary>
    [Fact]
    public void SyncedFromIsNotTheMinimumTsOfTheRoom()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);
        cache.Rooms.Save(CacheRows.Room(syncedFrom: CacheRows.Ts.AddDays(-30)));
        cache.Messages.Upsert(CacheRows.Message("m-ancient", ts: CacheRows.Ts.AddDays(-400)));

        Assert.NotEqual(
            temp.Scalar($"SELECT MIN(ts) FROM messages WHERE room_id = '{CacheRows.RoomId}'"),
            temp.Scalar($"SELECT synced_from FROM rooms WHERE id = '{CacheRows.RoomId}'"));
    }

    /// <summary>
    /// <c>NULL</c> means the walk has not started, and it has to survive the round trip:
    /// a zero or an epoch here would read as "coverage begins in 1970" (SPEC §4).
    /// </summary>
    [Fact]
    public void RoomWhoseWalkNeverStartedKeepsANullSyncedFrom()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);

        cache.Rooms.Save(CacheRows.Room(syncedFrom: null));

        Assert.Null(cache.Rooms.Find(CacheRows.RoomId)!.SyncedFrom);
    }

    [Fact]
    public void SavedRoomComesBackWithItsDepth()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);

        cache.Rooms.Save(CacheRows.Room(depth: RoomDepth.Recent));

        Assert.Equal(RoomDepth.Recent, cache.Rooms.Find(CacheRows.RoomId)!.Depth);
    }

    [Fact]
    public void SavedRoomComesBackWithItsAttention()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);

        cache.Rooms.Save(CacheRows.Room(attention: RoomAttention.Digest));

        Assert.Equal(RoomAttention.Digest, cache.Rooms.Find(CacheRows.RoomId)!.Attention);
    }

    /// <summary>
    /// The slug and the display name diverge on rename and in discussions, and the human knows
    /// only the second one — so both survive the round trip (SPEC §4, §12.18).
    /// </summary>
    [Fact]
    public void SavedRoomKeepsTheDisplayNameApartFromTheSlug()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);

        cache.Rooms.Save(CacheRows.Room());

        Assert.Equal("CRM-Frontend", cache.Rooms.Find(CacheRows.RoomId)!.Fname);
    }

    [Fact]
    public void ForRoomReturnsMessagesOldestFirst()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);
        cache.Messages.Upsert(CacheRows.Message("m-new", ts: CacheRows.Ts));
        cache.Messages.Upsert(CacheRows.Message("m-old", ts: CacheRows.Ts.AddDays(-5)));

        Assert.Equal(
            new[] { "m-old", "m-new" },
            cache.Messages.ForRoom(CacheRows.RoomId).Select(m => m.Id).ToArray());
    }

    [Fact]
    public void AllReturnsEveryRoomInTheTable()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);
        cache.Rooms.Save(CacheRows.Room("room-a"));
        cache.Rooms.Save(CacheRows.Room("room-b"));

        Assert.Equal(2, cache.Rooms.All().Count);
    }

    [Fact]
    public void SavingARoomTwiceReplacesTheRowInsteadOfAddingASecondOne()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);
        cache.Rooms.Save(CacheRows.Room(depth: RoomDepth.Unset));

        cache.Rooms.Save(CacheRows.Room(depth: RoomDepth.Full));

        Assert.Equal("1", temp.Scalar("SELECT COUNT(*) FROM rooms"));
    }
}

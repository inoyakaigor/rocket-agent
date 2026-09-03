using System.Globalization;
using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §4 — every time field is stored as <c>yyyy-MM-ddTHH:mm:ss.fffZ</c> in UTC, because
/// every comparison over them is a string comparison. <c>2026-08-15T16:08:12.933Z</c> and
/// <c>2026-08-15T16:08:12.933+00:00</c> are the same instant and sort differently, so
/// normalisation is not tidiness — it is what makes <c>ts BETWEEN</c>, <c>MIN(ts)</c> and
/// <c>MAX(ts)</c> mean anything.
/// </summary>
[Collection(SqliteTests.Name)]
public sealed class CacheTimeNormalisationTests
{
    private const string Normalised = "2026-08-15T16:08:12.933Z";

    /// <summary>
    /// The same instant written three ways the server and the platform both produce: an
    /// explicit zero offset, seven-digit precision, and a local zone three hours ahead.
    /// </summary>
    [Theory]
    [InlineData("2026-08-15T16:08:12.933Z")]
    [InlineData("2026-08-15T16:08:12.933+00:00")]
    [InlineData("2026-08-15T16:08:12.9330000Z")]
    [InlineData("2026-08-15T19:08:12.933+03:00")]
    public void MessageTsIsStoredInTheOneFormatWhateverTheInputLookedLike(string input)
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);
        var ts = DateTimeOffset.Parse(input, CultureInfo.InvariantCulture);

        cache.Messages.Upsert(CacheRows.Message("m-1", ts: ts));

        Assert.Equal(Normalised, temp.Scalar("SELECT ts FROM messages WHERE id = 'm-1'"));
    }

    [Theory]
    [InlineData("2026-08-15T16:08:12.933+00:00")]
    [InlineData("2026-08-15T19:08:12.933+03:00")]
    public void MessageUpdatedAtIsStoredInTheOneFormat(string input)
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);
        var updatedAt = DateTimeOffset.Parse(input, CultureInfo.InvariantCulture);

        cache.Messages.Upsert(CacheRows.Message("m-1", updatedAt: updatedAt));

        Assert.Equal(Normalised, temp.Scalar("SELECT updated_at FROM messages WHERE id = 'm-1'"));
    }

    /// <summary>
    /// <c>synced_from</c> is compared against <c>ts</c> as a string, so a room timestamp that
    /// slipped through unnormalised would break coverage silently (SPEC §4, §6).
    /// </summary>
    [Theory]
    [InlineData("2026-08-15T16:08:12.933+00:00")]
    [InlineData("2026-08-15T19:08:12.933+03:00")]
    public void RoomSyncedFromIsStoredInTheOneFormat(string input)
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);
        var syncedFrom = DateTimeOffset.Parse(input, CultureInfo.InvariantCulture);

        cache.Rooms.Save(CacheRows.Room(syncedFrom: syncedFrom));

        Assert.Equal(Normalised, temp.Scalar($"SELECT synced_from FROM rooms WHERE id = '{CacheRows.RoomId}'"));
    }

    [Fact]
    public void RoomServerUpdatedAtIsStoredInTheOneFormat()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);

        cache.Rooms.Save(CacheRows.Room());

        Assert.Equal(
            RocketTime.ToIso(CacheRows.Ts.AddSeconds(72)),
            temp.Scalar($"SELECT server_updated_at FROM rooms WHERE id = '{CacheRows.RoomId}'"));
    }

    [Fact]
    public void RoomCheckedAtIsStoredInTheOneFormat()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);

        cache.Rooms.Save(CacheRows.Room());

        Assert.Equal(
            RocketTime.ToIso(CacheRows.Ts.AddSeconds(72)),
            temp.Scalar($"SELECT checked_at FROM rooms WHERE id = '{CacheRows.RoomId}'"));
    }

    /// <summary>
    /// Normalisation has to survive the round trip, not just the write: the value read back is
    /// the same instant, in UTC (SPEC §4).
    /// </summary>
    [Fact]
    public void MessageTsComesBackAsTheSameInstantInUtc()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);
        var ts = DateTimeOffset.Parse("2026-08-15T19:08:12.933+03:00", CultureInfo.InvariantCulture);
        cache.Messages.Upsert(CacheRows.Message("m-1", ts: ts));

        Assert.Equal(TimeSpan.Zero, cache.Messages.Find("m-1")!.Ts.Offset);
    }

    /// <summary>
    /// The one exception to the string format: the <c>next</c>/<c>previous</c> cursors accept
    /// nothing but whole milliseconds, so the watermarks are integers (SPEC §4).
    /// </summary>
    [Fact]
    public void UpdatesWatermarkIsStoredAsAnInteger()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);

        cache.Rooms.Save(CacheRows.Room());

        Assert.Equal(
            "integer",
            temp.Scalar($"SELECT typeof(synced_updates_ms) FROM rooms WHERE id = '{CacheRows.RoomId}'"));
    }

    [Fact]
    public void DeletesWatermarkIsStoredAsAnInteger()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);

        cache.Rooms.Save(CacheRows.Room());

        Assert.Equal(
            "integer",
            temp.Scalar($"SELECT typeof(synced_deletes_ms) FROM rooms WHERE id = '{CacheRows.RoomId}'"));
    }

    [Fact]
    public void UpdatesWatermarkKeepsItsExactMillisecondValue()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);

        cache.Rooms.Save(CacheRows.Room(syncedUpdatesMs: 1_755_274_092_933));

        Assert.Equal(
            "1755274092933",
            temp.Scalar($"SELECT synced_updates_ms FROM rooms WHERE id = '{CacheRows.RoomId}'"));
    }

    /// <summary>
    /// And the coverage cursor is not an integer: it is compared against <c>ts</c>, which is
    /// text (SPEC §4).
    /// </summary>
    [Fact]
    public void SyncedFromIsStoredAsText()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);

        cache.Rooms.Save(CacheRows.Room(syncedFrom: CacheRows.Ts.AddDays(-30)));

        Assert.Equal(
            "text",
            temp.Scalar($"SELECT typeof(synced_from) FROM rooms WHERE id = '{CacheRows.RoomId}'"));
    }

    /// <summary>
    /// Normalisation is what makes the string range query correct: a row written from a
    /// <c>+03:00</c> input is found by a UTC range that contains its instant (SPEC §4, §6).
    /// </summary>
    [Fact]
    public void StringRangeQueryFindsARowWrittenFromANonUtcInput()
    {
        using var temp = new TempCacheFile();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);
        var ts = DateTimeOffset.Parse("2026-08-15T19:08:12.933+03:00", CultureInfo.InvariantCulture);
        cache.Messages.Upsert(CacheRows.Message("m-1", ts: ts));

        var found = temp.Scalar(
            """
            SELECT COUNT(*) FROM messages
            WHERE ts BETWEEN '2026-08-15T16:00:00.000Z' AND '2026-08-15T17:00:00.000Z'
            """);

        Assert.Equal("1", found);
    }
}

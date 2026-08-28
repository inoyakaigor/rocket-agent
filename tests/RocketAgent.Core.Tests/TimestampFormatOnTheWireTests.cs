using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §5, §12.1 — the one place in the client where a typo produces neither an error
/// nor an empty answer: the server silently ignores a malformed <c>oldest</c>/<c>latest</c>
/// and returns an unfiltered page with HTTP 200.
/// </summary>
public sealed class TimestampFormatOnTheWireTests
{
    [Fact]
    public async Task LatestIsSentAsIso8601WithMillisecondsAndZSuffix()
    {
        var world = new TestWorld();
        var latest = new DateTimeOffset(2026, 5, 18, 7, 16, 54, 321, TimeSpan.Zero);

        await world.Server.GetHistoryAsync("room-c", RoomKind.Channel, latest, 200);

        Assert.Equal("2026-05-18T07:16:54.321Z", Assert.Single(world.HistoryRequests()).Query("latest"));
    }

    [Fact]
    public async Task LatestIsConvertedToUtcBeforeItIsSerialised()
    {
        var world = new TestWorld();
        var sameInstantInMoscow = new DateTimeOffset(2026, 5, 18, 10, 16, 54, 321, TimeSpan.FromHours(3));

        await world.Server.GetHistoryAsync("room-c", RoomKind.Channel, sameInstantInMoscow, 200);

        Assert.Equal("2026-05-18T07:16:54.321Z", Assert.Single(world.HistoryRequests()).Query("latest"));
    }

    /// <summary>
    /// A millisecond number here is a defect, not an alternative encoding: the server
    /// accepts it with 200 and ignores the filter, so the room would be re-downloaded
    /// whole on every tick (SPEC §12.1).
    /// </summary>
    [Fact]
    public async Task LatestIsNeverSentAsEpochMilliseconds()
    {
        var world = new TestWorld();
        var latest = new DateTimeOffset(2026, 5, 18, 7, 16, 54, 321, TimeSpan.Zero);

        await world.Server.GetHistoryAsync("room-c", RoomKind.Channel, latest, 200);

        var sent = Assert.Single(world.HistoryRequests()).Query("latest");
        Assert.False(long.TryParse(sent, out _), $"latest was sent as a bare number: '{sent}'");
    }

    /// <summary>
    /// <c>oldest</c> is never sent by this client — range reads answer from cache
    /// (SPEC §6, §11) — so the shared formatter is where its format is pinned.
    /// </summary>
    [Fact]
    public void IsoFormatterRendersTheOneFormatOfTheWholeClient()
    {
        var value = new DateTimeOffset(2026, 8, 15, 16, 8, 12, 933, TimeSpan.Zero);

        Assert.Equal("2026-08-15T16:08:12.933Z", RocketTime.ToIso(value));
    }

    [Fact]
    public void IsoFormatterConvertsANonUtcInstantToUtc()
    {
        var value = new DateTimeOffset(2026, 8, 15, 19, 8, 12, 933, TimeSpan.FromHours(3));

        Assert.Equal("2026-08-15T16:08:12.933Z", RocketTime.ToIso(value));
    }
}

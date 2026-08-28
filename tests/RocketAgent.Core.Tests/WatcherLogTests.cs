using RocketAgent.Core.Tests.Fakes;
using RocketAgent.Watcher;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §2 — <c>logs\watcher.log</c> under the data root, every request in it, and the token in
/// none of it.
///
/// The two halves belong together on purpose. "Every request is logged" is what makes "the token
/// is not in the log" a real check: without the lines, the prohibition would pass on a logger
/// that writes nothing at all. So the log here is fed by the real
/// <see cref="RocketServerClient"/> over a fake socket, holding a real-looking token, rather
/// than by hand-written lines.
/// </summary>
public sealed class WatcherLogTests
{
    /// <summary>Small enough that a test can fill it; the shipped cap is <see cref="FileLogSink.MaxBytes"/>.</summary>
    private const int TestCap = 4 * 1024;

    /// <summary>SPEC §2: the file is <c>logs\watcher.log</c> off the data root, and nowhere else.</summary>
    [Fact]
    public void LogGoesToWatcherLogUnderTheDataRoot()
    {
        using var root = new TempDataRoot();

        using (var log = new FileLogSink(root.LogPath))
        {
            log.Write(LogLevel.Info, "GET /api/v1/rooms.get room=- status=200 records=188");
        }

        // The root stands in for %APPDATA%, so the file sits under the vendor and product
        // folders of SPEC §2 — CachePaths composes that, and the assertion must not skip it.
        Assert.True(File.Exists(CachePaths.LogFile(root.Root)));
    }

    /// <summary>
    /// Every request, with the endpoint in the line: that is what lets the request count be
    /// explained after the fact and the room everything got stuck on be found (SPEC §2).
    /// </summary>
    [Fact]
    public async Task EveryRequestReachesTheLog()
    {
        using var root = new TempDataRoot();

        await RequestThroughAsync(root, LogLevel.Trace);

        Assert.Contains(RocketEndpoints.RoomsGet, File.ReadAllText(root.LogPath), StringComparison.Ordinal);
    }

    /// <summary>
    /// And the token is in none of it, whatever the level is set to: request headers are not
    /// logged at all and the sink writes prepared strings rather than dumping the request
    /// (SPEC §2).
    /// </summary>
    [Theory]
    [InlineData(LogLevel.Trace)]
    [InlineData(LogLevel.Debug)]
    [InlineData(LogLevel.Info)]
    [InlineData(LogLevel.Warning)]
    [InlineData(LogLevel.Error)]
    public async Task TokenNeverReachesTheLog(LogLevel minimum)
    {
        using var root = new TempDataRoot();

        await RequestThroughAsync(root, minimum);

        Assert.DoesNotContain(TestWorld.Token, File.ReadAllText(root.LogPath), StringComparison.Ordinal);
    }

    /// <summary>
    /// One line per request from logon to logoff adds up, so the live file is rolled over
    /// instead of growing for months. SPEC §2 names one file and no size; the size is ours, the
    /// bound is not optional.
    /// </summary>
    [Fact]
    public void LiveLogDoesNotGrowPastItsCap()
    {
        using var root = new TempDataRoot();

        using (var log = new FileLogSink(root.LogPath, LogLevel.Info, TestCap))
        {
            Flood(log);
        }

        Assert.True(
            new FileInfo(root.LogPath).Length <= TestCap,
            $"watcher.log grew to {new FileInfo(root.LogPath).Length} bytes past a {TestCap} cap");
    }

    /// <summary>
    /// Rolled over and not truncated: the stretch that was just explaining what went wrong is
    /// the stretch a human comes looking for.
    /// </summary>
    [Fact]
    public void RolledOverLogKeepsThePreviousStretch()
    {
        using var root = new TempDataRoot();

        using (var log = new FileLogSink(root.LogPath, LogLevel.Info, TestCap))
        {
            Flood(log);
        }

        Assert.Contains(
            Directory.GetFiles(Path.GetDirectoryName(root.LogPath)!),
            file => !string.Equals(file, root.LogPath, StringComparison.Ordinal));
    }

    /// <summary>Enough request lines to pass the cap several times over.</summary>
    private static void Flood(ILogSink log)
    {
        for (var i = 0; i < 500; i++)
        {
            log.Write(LogLevel.Info, $"GET {RocketEndpoints.RoomsGet} room=room-{i} status=200 records=188");
        }
    }

    /// <summary>
    /// One real request of SPEC §5 over a fake socket, logged into the file. The client holds the
    /// token, so if a header ever reached a log line this is where it would show up.
    /// </summary>
    private static async Task RequestThroughAsync(TempDataRoot root, LogLevel minimum)
    {
        var fake = new FakeServer();
        using var http = new HttpClient(new RecordingHandler(fake.Reply)) { BaseAddress = TestWorld.BaseUrl };
        var credentials = new ServerCredentials
        {
            BaseUrl = TestWorld.BaseUrl,
            UserId = TestWorld.MyUserId,
            Token = TestWorld.Token,
        };

        using var log = new FileLogSink(root.LogPath, minimum);
        await new RocketServerClient(http, credentials, log).GetRoomsAsync(updatedSince: null);
    }
}

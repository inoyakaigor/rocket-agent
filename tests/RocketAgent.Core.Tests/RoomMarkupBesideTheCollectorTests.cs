using RocketAgent.Core.Tests.Fakes;
using RocketAgent.Watcher;

namespace RocketAgent.Core.Tests;

/// <summary>
/// docs/bugs/39 — <c>set-room</c> runs while the collector is up.
///
/// Measured 23 October: a triage session handed the user
/// <c>rocket-watcher set-room o4ZGPkhhABbBNHmQH --depth full --attention digest</c>, and the
/// command could not work twice over. The binary is not on PATH, and with the full path it was
/// refused by the lock of docs/bugs/23 — which is held by every start of this binary and was
/// decided when the only other commands were <c>install</c> and <c>uninstall</c>, run once in
/// the life of a machine. Room markup is not once: it is the whole of <c>rocket-triage</c>, and
/// the collector running is the normal state.
///
/// What the lock is for is untouched — one collector. This is not one: it writes a row and
/// exits, which is what WAL and <c>busy_timeout</c> are for (SPEC §1).
/// </summary>
public sealed class RoomMarkupBesideTheCollectorTests
{
    private const string RoomId = "69fc6a0108a540c481341f48";

    private const string RoomName = "o4ZGPkhhABbBNHmQH";

    /// <summary>
    /// The lock is held — as it is whenever the watcher is up — and the markup lands anyway.
    /// </summary>
    [Fact]
    public void MarkupAppliesWhileTheLockIsHeld()
    {
        using var root = new TempDataRoot();
        Collector(root);

        using var collector = WatcherLock.TryAcquire(root.Root);
        Assert.NotNull(collector);

        var answer = MarkUp(root, "--depth", "full", "--attention", "digest");

        Assert.Equal(0, answer.ExitCode);
        Assert.Equal("full", root.Scalar($"SELECT depth FROM rooms WHERE id = '{RoomId}'"));
        Assert.Equal("digest", root.Scalar($"SELECT attention FROM rooms WHERE id = '{RoomId}'"));
    }

    /// <summary>
    /// And it says nothing into <c>watcher.log</c>. The collector owns that file for as long as
    /// it is up, and two processes appending to it keep about half the lines between them
    /// (docs/bugs/23) — so this command reports to the human who typed it, on stderr.
    /// </summary>
    [Fact]
    public void MarkupDoesNotWriteIntoTheCollectorsLog()
    {
        using var root = new TempDataRoot();
        Collector(root);

        MarkUp(root, "--depth", "none");

        Assert.False(File.Exists(root.LogPath));
    }

    /// <summary>
    /// The cache is opened the reader's way, so this command never creates the file and never
    /// migrates it: SPEC §1 gives schema ownership to the collector alone. With no cache there
    /// the answer is the line that says to run the watcher first, not a database this command
    /// invented.
    /// </summary>
    [Fact]
    public void WithNoCacheTheAnswerSaysToRunTheWatcherFirst()
    {
        using var root = new TempDataRoot();
        Directory.CreateDirectory(CachePaths.ProductRoot(root.Root));

        var failure = Assert.Throws<CacheUnavailableException>(
            () => SqliteCache.OpenForReader(root.DatabasePath));

        Assert.Contains("run the watcher", failure.Message, StringComparison.Ordinal);
        Assert.False(root.DatabaseExists);
    }

    /// <summary>The room the live markup was wanted for, in a cache the collector made.</summary>
    private static void Collector(TempDataRoot root)
    {
        using var cache = WatcherStartup.OpenCache(root.Root);

        cache.Rooms.Save(new Room
        {
            Id = RoomId,
            Kind = RoomKind.Channel,
            Name = RoomName,
            Fname = "BF-12567_BF-11989_BF-10763_Переход на код локали",
        });
    }

    /// <summary>What the human runs: a connection of its own, opened the reader's way.</summary>
    private static WatcherCliResult MarkUp(TempDataRoot root, params string[] flags)
    {
        using var cache = SqliteCache.OpenForReader(root.DatabasePath);

        return new SetRoomCommand(cache.Rooms, new ConsoleLogSink())
            .Run([SetRoomCommand.Name, RoomName, .. flags]);
    }
}

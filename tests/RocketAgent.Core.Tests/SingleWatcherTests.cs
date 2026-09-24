using RocketAgent.Core.Tests.Fakes;
using RocketAgent.Watcher;

namespace RocketAgent.Core.Tests;

/// <summary>
/// docs/bugs/23, SPEC §1 — one watcher writes into one cache, and what keeps it that way is a
/// file held on purpose rather than the log handle that used to do it by accident.
///
/// The accident is what these guard against. A log whose share mode changes must not be able to
/// let a second collector in, so every check here is made with no log in existence at all.
/// </summary>
public sealed class SingleWatcherTests
{
    /// <summary>
    /// The second start is refused, and refused by the lock: nothing has opened
    /// <c>watcher.log</c> at this point, so the log cannot be what said no (docs/bugs/23).
    /// </summary>
    [Fact]
    public void SecondWatcherIsRefusedWithNoLogInTheWay()
    {
        using var root = new TempDataRoot();

        using var first = WatcherLock.TryAcquire(root.Root);
        using var second = WatcherLock.TryAcquire(root.Root);

        Assert.NotNull(first);
        Assert.Null(second);
        Assert.False(File.Exists(root.LogPath));
    }

    /// <summary>
    /// The lock lives in the product root beside <c>settings.ini</c> and not under
    /// <c>cache\</c>, which a human is told he may delete whenever the database goes bad
    /// (SPEC §2).
    /// </summary>
    [Fact]
    public void LockIsTheFileInTheProductRoot()
    {
        using var root = new TempDataRoot();

        using var held = WatcherLock.TryAcquire(root.Root);

        Assert.True(File.Exists(CachePaths.LockFile(root.Root)));
    }

    /// <summary>
    /// A first ever start has no folder under the data root yet, and the lock is taken before
    /// the one thing that makes the folders. So it makes its own, or the very first watcher on
    /// a machine would refuse itself (docs/bugs/23).
    /// </summary>
    [Fact]
    public void FirstEverStartTakesTheLockWithNoFolderThere()
    {
        using var root = new TempDataRoot();

        Assert.False(Directory.Exists(root.Root));

        using var held = WatcherLock.TryAcquire(root.Root);

        Assert.NotNull(held);
    }

    /// <summary>
    /// A watcher that stopped leaves the next one able to start. The lock file stays behind —
    /// it is the handle that excludes, never the file's existence — and the next start takes it
    /// again rather than finding «something is already here» and refusing forever.
    ///
    /// The other way out, a process that died without disposing anything, is the operating
    /// system's to undo and is not testable in-process: measured out of band instead, by killing
    /// a holder with <c>Stop-Process -Force</c> on Windows and <c>kill -9</c> on Linux and
    /// taking the lock straight afterwards, both times successfully (<see cref="WatcherLock"/>).
    /// </summary>
    [Fact]
    public void WatcherThatStoppedLetsTheNextOneStart()
    {
        using var root = new TempDataRoot();

        using (var first = WatcherLock.TryAcquire(root.Root))
        {
            Assert.NotNull(first);
        }

        using var second = WatcherLock.TryAcquire(root.Root);

        Assert.True(File.Exists(CachePaths.LockFile(root.Root)));
        Assert.NotNull(second);
    }
}

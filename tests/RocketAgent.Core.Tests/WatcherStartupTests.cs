using RocketAgent.Core.Tests.Fakes;
using RocketAgent.Watcher;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §1, §2 — the watcher owns the schema, so the host process is what makes the file exist.
/// The reader has its own tests for refusing a database it did not find
/// (<see cref="SchemaOwnershipTests"/>); these are about the one process allowed to create one.
/// </summary>
public sealed class WatcherStartupTests
{
    /// <summary>
    /// Nothing under the data root exists before the first start — not the folder, not the file
    /// — and the watcher is the process that makes both (SPEC §1, §2).
    /// </summary>
    [Fact]
    public void WatcherStartCreatesTheDatabaseFile()
    {
        using var root = new TempDataRoot();

        using var cache = WatcherStartup.OpenCache(root.Root);

        Assert.True(root.DatabaseExists);
    }

    /// <summary>
    /// The version the reader compares against lives in <c>PRAGMA user_version</c> and is
    /// stamped by the watcher (SPEC §1).
    /// </summary>
    [Fact]
    public void WatcherStartStampsTheSchemaVersion()
    {
        using var root = new TempDataRoot();

        using (var cache = WatcherStartup.OpenCache(root.Root))
        {
        }

        Assert.Equal(CacheSchema.Version.ToString(), root.Scalar("PRAGMA user_version"));
    }

    /// <summary>
    /// A watcher started at every logon meets an existing database far more often than a fresh
    /// one, so the second start has to be a no-op rather than a schema reapplied over live rows
    /// (SPEC §1).
    /// </summary>
    [Fact]
    public void SecondWatcherStartOverAnExistingDatabaseKeepsItsRows()
    {
        using var root = new TempDataRoot();
        using (var first = WatcherStartup.OpenCache(root.Root))
        {
            first.Rooms.Save(new Room { Id = "room-crm-frontend", Kind = RoomKind.PrivateGroup });
        }

        using (var second = WatcherStartup.OpenCache(root.Root))
        {
        }

        Assert.Equal("1", root.Scalar("SELECT COUNT(*) FROM rooms"));
    }
}

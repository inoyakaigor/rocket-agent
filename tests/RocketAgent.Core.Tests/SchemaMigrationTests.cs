using Microsoft.Data.Sqlite;
using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §1, §4 — bringing a database written by an earlier build up to the current schema.
///
/// This is the first migration the project has, and it is not optional: the live cache holds 600
/// thousand messages over 188 rooms, and the reader refuses a file whose version is not the one
/// it expects (SPEC §1). Deleting and re-downloading is not a migration strategy at that size.
///
/// What version 2 changes is the pair of moments on <c>agent_runs</c>: the column named
/// <c>started_at</c> held the queueing instant, so the database answered "the average run takes
/// 25 minutes" where the log said 15 to 28 seconds (docs/bugs/14).
/// </summary>
[Collection(SqliteTests.Name)]
public sealed class SchemaMigrationTests
{
    /// <summary>
    /// <c>agent_runs</c> exactly as version 1 declared it — one moment, called <c>started_at</c>,
    /// and an index named after it. Written out rather than referenced, because the point of the
    /// test is the shape the old build left behind, and that shape no longer exists in the code.
    /// </summary>
    private const string Version1 =
        """
        CREATE TABLE agent_runs (
          id          INTEGER PRIMARY KEY AUTOINCREMENT,
          subject_id  TEXT NOT NULL,
          category    TEXT NOT NULL,
          mode        TEXT,
          status      TEXT NOT NULL,
          report      TEXT,
          started_at  TEXT NOT NULL,
          finished_at TEXT
        );
        CREATE INDEX idx_runs_started ON agent_runs(started_at);
        INSERT INTO agent_runs (subject_id, category, mode, status, report, started_at, finished_at)
        VALUES ('msg-old', 'question', 'ask', 'waiting_user', 'отчёт', '2026-09-05T11:05:11.000Z',
                '2026-09-05T11:30:00.000Z');
        PRAGMA user_version = 1;
        """;

    /// <summary>
    /// The set of columns and not their order. <c>ALTER TABLE ADD COLUMN</c> appends, so a
    /// migrated file carries <c>started_at</c> after <c>finished_at</c> while a fresh one has it
    /// before — and rebuilding the table to align them would be real risk over 600 thousand rows
    /// for a cosmetic result. Nothing reads a run by table position: every query names its
    /// columns, and there is no <c>SELECT *</c> in the project.
    /// </summary>
    [Fact]
    public void TheWatcherRenamesTheMomentToWhatItAlwaysWas()
    {
        using var temp = Legacy();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);

        Assert.Equal(
            new[]
            {
                "category", "finished_at", "id", "mode", "queued_at", "report", "started_at",
                "status", "subject_id",
            },
            temp.Columns("agent_runs").Order(StringComparer.Ordinal));
    }

    [Fact]
    public void TheStampIsRaisedToTheCurrentVersion()
    {
        using var temp = Legacy();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);

        Assert.Equal(CacheSchema.Version.ToString(), temp.Scalar("PRAGMA user_version"));
    }

    /// <summary>
    /// The old value stays where it belongs. It was the queueing moment all along, so it moves
    /// into <c>queued_at</c> and nothing is recomputed.
    /// </summary>
    [Fact]
    public void TheOldValueBecomesTheQueueingMoment()
    {
        using var temp = Legacy();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);

        Assert.Equal(
            "2026-09-05T11:05:11.000Z",
            temp.Scalar("SELECT queued_at FROM agent_runs WHERE subject_id = 'msg-old'"));
    }

    /// <summary>
    /// And an existing row gets no <c>started_at</c> — <c>NULL</c>, not a guess. The moment was
    /// never recorded, and copying <c>queued_at</c> into it would manufacture exactly the
    /// duration this change exists to stop reporting.
    /// </summary>
    [Fact]
    public void AnExistingRowIsGivenNoStartingMoment()
    {
        using var temp = Legacy();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);

        Assert.Null(temp.Scalar("SELECT started_at FROM agent_runs WHERE subject_id = 'msg-old'"));
        Assert.Null(cache.Runs.All().Single().Duration);
    }

    /// <summary>The row itself survives whole — a migration that dropped data would be a reset.</summary>
    [Fact]
    public void TheRowSurvivesTheMigration()
    {
        using var temp = Legacy();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);

        var run = cache.Runs.All().Single();

        Assert.Equal("msg-old", run.SubjectId);
        Assert.Equal(RunStatus.WaitingUser, run.Status);
        Assert.Equal("отчёт", run.Report);
    }

    [Fact]
    public void TheIndexIsMovedToTheRenamedColumn()
    {
        using var temp = Legacy();
        using var cache = SqliteCache.CreateForWatcher(temp.DatabasePath);

        Assert.Equal(
            new[] { "idx_messages_room_ts", "idx_messages_tmid", "idx_runs_queued" },
            temp.Column(
                "SELECT name FROM sqlite_master WHERE type = 'index' "
                + "AND name LIKE 'idx_%' ORDER BY name"));
    }

    /// <summary>
    /// Starting the watcher twice over the same file is the ordinary case, and the second pass
    /// must do nothing at all: a migration that ran again would try to rename a column that is
    /// no longer there.
    /// </summary>
    [Fact]
    public void RunningTheWatcherAgainMigratesNothing()
    {
        using var temp = Legacy();

        using (SqliteCache.CreateForWatcher(temp.DatabasePath))
        {
        }

        using var second = SqliteCache.CreateForWatcher(temp.DatabasePath);

        Assert.Equal("msg-old", second.Runs.All().Single().SubjectId);
        Assert.Equal(CacheSchema.Version.ToString(), temp.Scalar("PRAGMA user_version"));
    }

    /// <summary>A file written by a version 1 build, with one run already in it.</summary>
    /// <summary>
    /// docs/bugs/33 — a file already at the current shape whose stamp says otherwise.
    ///
    /// Measured 8 October on the live cache: a build published in August, still sitting in
    /// bin\…\win-x64 and started by hand, stamped its own version 1 over the 2 a newer build had
    /// written. The schema stayed migrated and the number went back, so the next start tried to
    /// rename a column onto one that was already there and died with «duplicate column name:
    /// queued_at» before it had opened anything.
    /// </summary>
    [Fact]
    public void AFileWhoseStampWentBackwardsIsNotMigratedTwice()
    {
        using var temp = Legacy();

        using (var first = SqliteCache.CreateForWatcher(temp.DatabasePath))
        {
        }

        // What an older binary used to do on its way out.
        temp.Execute("PRAGMA user_version = 1");

        using var second = SqliteCache.CreateForWatcher(temp.DatabasePath);

        Assert.Equal(CacheSchema.Version.ToString(), temp.Scalar("PRAGMA user_version"));
    }

    /// <summary>
    /// And the stamp only ever goes forward, so the binary that caused the trouble cannot cause
    /// it again: a file written by a newer build keeps its number.
    /// </summary>
    [Fact]
    public void TheStampIsNeverLowered()
    {
        using var temp = new TempCacheFile();

        using (var created = SqliteCache.CreateForWatcher(temp.DatabasePath))
        {
        }

        temp.Execute($"PRAGMA user_version = {CacheSchema.Version + 1}");

        using var again = SqliteCache.CreateForWatcher(temp.DatabasePath);

        Assert.Equal((CacheSchema.Version + 1).ToString(), temp.Scalar("PRAGMA user_version"));
    }

    private static TempCacheFile Legacy()
    {
        var temp = new TempCacheFile();

        using var connection = new SqliteConnection(
            new SqliteConnectionStringBuilder
            {
                DataSource = temp.DatabasePath,
                Mode = SqliteOpenMode.ReadWriteCreate,
            }.ToString());

        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = Version1;
        command.ExecuteNonQuery();

        return temp;
    }
}

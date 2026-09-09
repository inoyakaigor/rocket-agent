using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §11 — <c>list_runs</c> as something a person can read.
///
/// What it printed until now was the run id, the <b>message</b> id, the category and two ISO
/// timestamps. Shown five of those, the user said the identifiers meant nothing to him, and he
/// was right: <c>Lvb2x2cCDJZWcMiT9</c> answers none of who, where or about what, while the two
/// timestamps spend half the line saying when the run was queued and when it ended.
///
/// The subject is in the cache already — the message it points at, and through it the room, the
/// author and the first line of what was written. Joining them is the whole change.
/// </summary>
public sealed class ReadableRunsTests
{
    private const string RoomId = "room-crm-frontend";

    private const string MessageId = "Lvb2x2cCDJZWcMiT9";

    [Fact]
    public void ARunNamesTheRoomTheWayTheHumanKnowsIt() =>
        Assert.Equal("CRM-Frontend", Single().Room);

    [Fact]
    public void ARunNamesWhoWrote() =>
        Assert.Equal("o.popov", Single().Author);

    /// <summary>
    /// And what it was about, in one line. The whole message would turn the table back into
    /// something nobody reads (SPEC §11).
    /// </summary>
    [Fact]
    public void ARunCarriesTheFirstLineOfTheMessage() =>
        Assert.Equal("нужен аппрув на MR", Single().Gist);

    /// <summary>
    /// A subject nobody has in the cache still lists. The run happened, and hiding it because
    /// the message it points at was never downloaded would be a run nobody can find.
    /// </summary>
    [Fact]
    public void ARunOverAnUnknownSubjectStillLists()
    {
        var world = new TestWorld();
        world.Runs.Add(Run("no-such-message"));

        var entry = world.Operations.ListRuns(null, null, null).Single();

        Assert.Equal("no-such-message", entry.Subject);
        Assert.Null(entry.Author);
    }

    /// <summary>
    /// A summary run points at a room rather than a message (SPEC §10), so it has a room and no
    /// author — and the column header must not promise one.
    /// </summary>
    [Fact]
    public void ADigestRunNamesTheRoomAndNobodyElse()
    {
        var world = Populated();
        world.Runs.Add(Run(RoomId) with { Category = "digest", Mode = "digest" });

        var entry = world.Operations.ListRuns(null, "digest", null).Single();

        Assert.Equal("CRM-Frontend", entry.Room);
        Assert.Null(entry.Author);
    }

    /// <summary>
    /// One moment and not two. <c>started_at</c> is stamped when the run is queued rather than
    /// when it starts (see docs/bugs/14), so printing both spends a column on a number that
    /// misleads; what a person wants is when it ended.
    /// </summary>
    [Fact]
    public void TheTableShowsOneMomentAndItIsTheEnding()
    {
        var text = OutputFormat.Runs([Single()], new WatcherSettings());

        Assert.Contains("2026-08-15T16:11", text, StringComparison.Ordinal);
        Assert.DoesNotContain("2026-08-15T15:00", text, StringComparison.Ordinal);
    }

    [Fact]
    public void TheTableShowsTheRoomTheAuthorAndTheGist()
    {
        var text = OutputFormat.Runs([Single()], new WatcherSettings());

        Assert.Contains("CRM-Frontend", text, StringComparison.Ordinal);
        Assert.Contains("o.popov", text, StringComparison.Ordinal);
        Assert.Contains("нужен аппрув", text, StringComparison.Ordinal);
    }

    private static RunListEntry Single() =>
        Populated().Operations.ListRuns(null, null, null).Single();

    private static TestWorld Populated()
    {
        var world = new TestWorld();
        var room = world.AddRoom(RoomId);
        world.Rooms.Save(room with { Name = "rsFvkNbHZwKALX4xK", Fname = "CRM-Frontend" });

        world.Messages.Upsert(new CachedMessage
        {
            Id = MessageId,
            RoomId = RoomId,
            Author = "o.popov",
            Ts = TestWorld.Now,
            UpdatedAt = TestWorld.Now,
            Text = "нужен аппрув на MR\nвторая строка, которой в таблице быть не должно",
            MentionsMe = MentionsMeState.Personal,
            Raw = "{}",
        });

        world.Runs.Add(Run(MessageId));
        return world;
    }

    private static AgentRun Run(string subject) => new()
    {
        Id = 0,
        SubjectId = subject,
        Category = "question",
        Mode = "ask",
        Status = RunStatus.WaitingUser,
        StartedAt = new DateTimeOffset(2026, 8, 15, 15, 0, 0, TimeSpan.Zero),
        FinishedAt = new DateTimeOffset(2026, 8, 15, 16, 11, 0, TimeSpan.Zero),
    };
}

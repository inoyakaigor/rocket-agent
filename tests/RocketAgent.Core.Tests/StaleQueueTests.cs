using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §10 — a run that stood in the queue while nobody was draining it.
///
/// Found on the live cache on 10 September: forty <c>pending</c> rows, every one of them queued
/// on 5 September inside the eight seconds from 11:05:11 to 11:05:19 — the last tick before the
/// watcher stopped. Starting it again would have carried out forty runs over five-day-old
/// «спасибо», at the measured ~$0.16 a run, about $6.40 for answers nobody was waiting for any
/// more.
///
/// So the queue gets an age of its own: a row older than <c>queue_max_age_hours</c> is closed
/// rather than carried out. Closed as <c>failed</c> and not <c>done</c> — SPEC §4 has five
/// statuses and no sixth, and <c>done</c> would claim work that never happened. The word
/// <c>outdated</c> lives in the report, which is where the forty rows were closed by hand.
/// </summary>
public sealed class StaleQueueTests
{
    private const string RoomId = "room-ft-25-crm-team";

    /// <summary>
    /// The whole point: no <c>claude -p</c> at all. Money is spent by the classifier call, so
    /// this is the assertion the $6.40 hangs on.
    /// </summary>
    [Fact]
    public async Task ARunThatStoodInTheQueueTooLongIsNotHandedToTheClassifier()
    {
        var world = Queued(TimeSpan.FromDays(5));

        await world.Agents.RunPendingAsync();

        Assert.Empty(world.Agent.Calls);
    }

    /// <summary>
    /// And it does not stay <c>pending</c> either, or the next start would present the same bill
    /// again. The reason names the moment the row entered the queue: five days between queueing
    /// and closing is the fact that explains the ending.
    /// </summary>
    [Fact]
    public async Task ItIsClosedAsFailedWithOutdatedAndTheMomentItWasQueued()
    {
        var world = Queued(TimeSpan.FromDays(5));

        await world.Agents.RunPendingAsync();

        var closed = world.Runs.All().Single();
        Assert.Equal(RunStatus.Failed, closed.Status);
        Assert.StartsWith("outdated", closed.Report!, StringComparison.Ordinal);
        Assert.Contains(
            RocketTime.ToIso(TestWorld.Now.AddDays(-5)),
            closed.Report!,
            StringComparison.Ordinal);
        Assert.NotNull(closed.FinishedAt);
    }

    /// <summary>
    /// A row queued a moment ago is the ordinary case and has to be untouched by any of this —
    /// the watcher running normally queues and drains inside the same minute.
    /// </summary>
    [Fact]
    public async Task AFreshlyQueuedRunIsStillCarriedOut()
    {
        var world = Queued(TimeSpan.FromMinutes(1));

        await world.Agents.RunPendingAsync();

        Assert.Contains(RecordingAgentRunner.Classify, world.Agent.Calls);
        Assert.Equal(RunStatus.Done, world.Runs.All().Single().Status);
    }

    /// <summary>
    /// The main way to break this: <c>retry_run</c> (SPEC §11) over a run that failed days ago.
    /// It inserts a new row with a fresh <c>started_at</c> rather than reopening the old one, so
    /// the age of the queue row and the age of the request are the same thing — a human asking
    /// today for a five-day-old message to be classified gets his run.
    /// </summary>
    [Fact]
    public async Task ARunRequeuedByRetryRunIsCarriedOut()
    {
        var world = Queued(TimeSpan.FromDays(5));
        await world.Agents.RunPendingAsync();

        var retried = world.Operations.RetryRun(world.Runs.All().Single().Id);
        await world.Agents.RunPendingAsync();

        Assert.True(retried.Queued);
        Assert.Contains(RecordingAgentRunner.Classify, world.Agent.Calls);
        Assert.Equal(RunStatus.Done, world.Runs.Find(retried.Run.Id)!.Status);
    }

    /// <summary>
    /// The border is taken once, before the drain, and not per row. The queue is carried out one
    /// run at a time and a run takes 15–28 seconds — with a hung one, up to
    /// <c>timeout_minutes</c> — so the last row of a batch can be much older by the time it is
    /// reached than the first. A border recomputed per row would let a slow drain declare its
    /// own tail outdated, which is a threshold eating the work it exists to protect.
    /// </summary>
    [Fact]
    public async Task TheBorderIsTakenBeforeTheDrainAndNotPerRun()
    {
        var world = Queued(TimeSpan.FromMinutes(1), messages: 2, hours: 1);

        // The first run holds the queue long enough to push the second row past the border.
        world.Agent.OnClassify = _ =>
        {
            world.Clock.Advance(TimeSpan.FromHours(2));
            return world.Agent.Verdict;
        };

        await world.Agents.RunPendingAsync();

        Assert.Equal(2, world.Runs.All().Count(run => run.Status == RunStatus.Done));
    }

    /// <summary>
    /// Said out loud, one line per row. A watcher that quietly threw away forty runs would look
    /// exactly like a watcher that had nothing queued, and the reason those rows piled up — it
    /// was off for five days — is the part worth knowing (SPEC §2).
    /// </summary>
    [Fact]
    public async Task TheDropIsLogged()
    {
        var world = Queued(TimeSpan.FromDays(5));

        await world.Agents.RunPendingAsync();

        Assert.Single(world.Log.Messages, line => line.Contains("outdated", StringComparison.Ordinal));
    }

    /// <summary>
    /// And no toast. SPEC §10 raises one on a failed run because a failure is something the
    /// human can act on; a five-day-old «спасибо» that was never classified is not, and forty of
    /// them at once at logon is precisely the noise §2 keeps out. The row and the log line are
    /// where this ending is read.
    /// </summary>
    [Fact]
    public async Task NoToastIsRaised()
    {
        var world = Queued(TimeSpan.FromDays(5));

        await world.Agents.RunPendingAsync();

        Assert.Empty(world.Notifications.Posted);
    }

    /// <summary>
    /// A queue filled <paramref name="ago"/> before the moment every test reads as now — by
    /// putting the clock back for the insert, exactly as the live rows were inserted while the
    /// watcher was still up.
    /// </summary>
    private static TestWorld Queued(TimeSpan ago, int messages = 1, int hours = 6)
    {
        var world = new TestWorld(new WatcherSettings { QueueMaxAgeHours = hours });
        var room = world.AddRoom(RoomId, RoomKind.PrivateGroup);

        world.Clock.UtcNow = TestWorld.Now - ago;

        for (var at = 0; at < messages; at++)
        {
            var message = new CachedMessage
            {
                Id = $"msg-{at}",
                RoomId = room.Id,
                Author = "r.tulaganov",
                Ts = world.Clock.UtcNow,
                UpdatedAt = world.Clock.UtcNow,
                Text = "спасибо большое",
                MentionsMe = MentionsMeState.Personal,
                Raw = "{}",
            };

            world.Messages.Upsert(message);
            world.Agents.Enqueue(message);
        }

        world.Clock.UtcNow = TestWorld.Now;
        return world;
    }
}

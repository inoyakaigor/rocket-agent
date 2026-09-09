using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §3, §10 — how long one agent run may take before it is given up on.
///
/// The runner has always had a timeout, hard-coded at thirty minutes: a command that never exits
/// would otherwise hold the run at <c>running</c> forever, and §10 has no status for "still
/// going since yesterday". What it did not have is a way to change it, and thirty minutes is a
/// long time for a queue that is processed one run at a time.
///
/// The number to pick could not be read off the database, which is a finding of its own:
/// <c>started_at</c> is stamped when the run is <b>queued</b>, not when it starts, so
/// <c>finished_at - started_at</c> is mostly time spent waiting. It reads as 25 minutes average
/// and 52 at worst; the log, which sees the real thing, says 15 to 28 seconds.
/// </summary>
public sealed class AgentTimeoutTests
{
    [Fact]
    public void TheDefaultIsTheThirtyMinutesThatWasHardCoded() =>
        Assert.Equal(30, new AgentSettings
        {
            Classifier = "claude -p",
            Executor = "claude -p",
            Categories = [],
        }.TimeoutMinutes);

    /// <summary>
    /// A run that overruns is a failure with a reason, not a hang: SPEC §10 wants the text of
    /// what went wrong in the row, and "the command did not finish in N minutes" is that text.
    /// </summary>
    [Fact]
    public async Task ARunThatOverrunsFailsWithTheReason()
    {
        var world = Queued(timeoutMinutes: 1);
        world.Agent.OnClassify = _ => throw new InvalidOperationException(
            "'claude -p' did not finish in 1 minutes");

        await world.Agents.RunPendingAsync();

        var run = world.Runs.All().Single();
        Assert.Equal(RunStatus.Failed, run.Status);
        Assert.Contains("did not finish", run.Report!, StringComparison.Ordinal);
    }

    /// <summary>
    /// And it raises the toast, so a run given up on is not silent. The kind is the one §2 has
    /// for a run that broke — the человек sees "Агент не справился" and can go look.
    /// </summary>
    [Fact]
    public async Task ARunThatOverrunsRaisesAToast()
    {
        var world = Queued(timeoutMinutes: 1);
        world.Agent.OnClassify = _ => throw new InvalidOperationException("did not finish");

        await world.Agents.RunPendingAsync();

        Assert.Single(world.Notifications.Posted, toast => toast.Kind == NotificationKind.AgentFailed);
    }

    /// <summary>
    /// The others still run. One command that hangs must not stop the queue behind it — that is
    /// what the user asked for when he asked for a brake, and it is the difference between a
    /// brake and a stop.
    /// </summary>
    [Fact]
    public async Task TheRunsBehindItStillGo()
    {
        var world = Queued(timeoutMinutes: 1, messages: 3);
        var seen = 0;
        world.Agent.OnClassify = _ =>
            ++seen == 1
                ? throw new InvalidOperationException("did not finish")
                : new ClassifierVerdict { Category = "notice", Reason = "ок" };

        await world.Agents.RunPendingAsync();

        Assert.Equal(3, seen);
        Assert.Single(world.Runs.All(), run => run.Status == RunStatus.Failed);
    }

    private static TestWorld Queued(int timeoutMinutes, int messages = 1)
    {
        var world = new TestWorld(agent: TestWorld.SpecAgent with { TimeoutMinutes = timeoutMinutes });
        var room = world.AddRoom("room-crm-frontend");

        for (var at = 0; at < messages; at++)
        {
            var message = new CachedMessage
            {
                Id = $"msg-{at}",
                RoomId = room.Id,
                Author = "a.petrov",
                Ts = TestWorld.Now,
                UpdatedAt = TestWorld.Now,
                Text = "нужен ответ",
                MentionsMe = MentionsMeState.Personal,
                Raw = "{}",
            };

            // Both, and in this order: the run points at a message the pipeline reads back out
            // of the cache, so a run queued over an absent message fails on the lookup instead of
            // on what the test is about.
            world.Messages.Upsert(message);
            world.Agents.Enqueue(message);
        }

        return world;
    }
}

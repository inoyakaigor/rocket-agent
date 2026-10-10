using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §9 step 7 and SPEC §10 — what gets into the classification queue and in which state.
///
/// Only <see cref="MentionsMeState.Personal"/> raises a run of its own. An announcement to the
/// whole channel counts as concerning the user, but it belongs to the room's digest run: if
/// <c>@all</c> raised an agent message by message, every announcement in every channel would
/// cost a run, which is exactly the noise the three states of the mark exist to avoid.
/// </summary>
public sealed class ClassificationQueueTests
{
    private const string ChannelId = "room-crm-frontend";
    private const string SubjectId = "msg-queued";

    [Fact]
    public async Task APersonalMessageCreatesExactlyOneRun()
    {
        var world = new TestWorld();
        var message = await QueuedAsync(world, MentionsMeState.Personal);

        world.Agents.Enqueue(message);

        Assert.Single(world.Runs.All());
    }

    [Fact]
    public async Task AMessageThatConcernsNobodyCreatesNoRun()
    {
        var world = new TestWorld();
        var message = await QueuedAsync(world, MentionsMeState.None);

        world.Agents.Enqueue(message);

        Assert.Empty(world.Runs.All());
    }

    /// <summary>
    /// SPEC §9, §10: state <c>2</c> wants a summary, and the summary is assembled with the other
    /// digests per room — never one run per announcement.
    /// </summary>
    [Fact]
    public async Task AnAnnouncementToEveryoneCreatesNoRun()
    {
        var world = new TestWorld();
        var message = await QueuedAsync(world, MentionsMeState.Everyone);

        world.Agents.Enqueue(message);

        Assert.Empty(world.Runs.All());
    }

    [Fact]
    public async Task AQueuedRunNamesTheMessageItWasRaisedOn()
    {
        var world = new TestWorld();
        var message = await QueuedAsync(world, MentionsMeState.Personal);

        var run = world.Agents.Enqueue(message);

        Assert.Equal(SubjectId, run?.SubjectId);
    }

    /// <summary>
    /// SPEC §10: the row is written when the message enters the queue, not when the classifier
    /// gets to it. That is the whole point of having two states before the work starts — after a
    /// crash it must be visible what was queued and never looked at.
    /// </summary>
    [Fact]
    public async Task AQueuedRunStartsAsPending()
    {
        var world = new TestWorld();
        var message = await QueuedAsync(world, MentionsMeState.Personal);

        var run = world.Agents.Enqueue(message);

        Assert.Equal(RunStatus.Pending, run?.Status);
    }

    /// <summary>
    /// And it turns <c>running</c> only when the classifier has actually started — read from
    /// inside the classifier call, because that is the one moment where the difference between
    /// the two states is observable.
    /// </summary>
    [Fact]
    public async Task TheRunTurnsRunningWhenTheClassifierActuallyStarts()
    {
        var world = new TestWorld();
        var message = await QueuedAsync(world, MentionsMeState.Personal);
        var queued = world.Agents.Enqueue(message)!;

        RunStatus? seen = null;
        world.Agent.OnClassify = _ =>
        {
            seen = world.Runs.Find(queued.Id)?.Status;
            return world.Agent.Verdict;
        };

        await world.Agents.RunAsync(queued);

        Assert.Equal(RunStatus.Running, seen);
    }

    /// <summary>
    /// SPEC §4: six statuses, each owed to a line of the task — no seventh.
    ///
    /// Five of them are steps the client takes by itself. <c>closed</c> is the one it never
    /// writes on its own (docs/bugs/34): it is a person saying the run needs nothing more, and
    /// without it <c>waiting_user</c> only ever grows — measured at 33 waiting, 21 of them a
    /// month old.
    /// </summary>
    [Fact]
    public void TheStatusesAreTheSixOfTheSpecAndNoMore()
    {
        Assert.Equal(
            new[]
            {
                RunStatus.Pending,
                RunStatus.Running,
                RunStatus.Done,
                RunStatus.Failed,
                RunStatus.WaitingUser,
                RunStatus.Closed,
            },
            Enum.GetValues<RunStatus>());
    }

    /// <summary>
    /// A message written the way the watcher writes it, with the mark computed by
    /// <see cref="MentionsMe"/> rather than set by hand — the queue must key off the real column.
    /// </summary>
    private static async Task<CachedMessage> QueuedAsync(TestWorld world, MentionsMeState mark)
    {
        var room = world.AddRoom(ChannelId, RoomKind.Channel);
        var mentions = mark switch
        {
            MentionsMeState.Personal => new[] { ServerJson.PersonMention(TestWorld.MyUserId) },
            MentionsMeState.Everyone => [ServerJson.EveryoneMention("all")],
            _ => [],
        };

        var message = await world.IncomingAsync(ServerJson.Message(
            SubjectId,
            ChannelId,
            TestWorld.Now.AddMinutes(-1),
            mentions: mentions));

        var row = await world.Mentions.UpsertAsync(message, room);
        Assert.Equal(mark, row.MentionsMe);
        return row;
    }
}

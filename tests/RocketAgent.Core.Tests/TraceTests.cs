using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §2 — telling apart the three streams that share one log.
///
/// §9 pulls the tick and the agent apart in time on purpose: the tick queues a run and moves on
/// so that fifteen seconds of <c>claude -p</c> cannot hold up reading the other rooms, and the
/// showing of toasts is a third task for the same reason. The log therefore interleaves three
/// independent streams, and until now nothing tied a line to the reason it happened for. That
/// question came up for real — forty-nine runs started inside one thirty-second window, and
/// sorting them out meant joining <c>agent_runs</c> against <c>messages</c> by hand.
///
/// An id per reason, inherited by everything that grows out of it. A one-off carries it once,
/// which is a field's worth of noise against being able to ask where a line came from.
/// </summary>
public sealed class TraceTests
{
    private const string RoomId = "room-crm-frontend";

    [Fact]
    public void OutsideAnyReasonALineCarriesNoTrace()
    {
        var log = new CollectingLog();

        log.Write(LogLevel.Info, "что-то одиночное");

        Assert.Equal("что-то одиночное", log.Messages.Single());
    }

    [Fact]
    public void InsideAReasonEveryLineCarriesIt()
    {
        var log = new CollectingLog();

        using (Trace.Begin("tick=7"))
        {
            log.Write(LogLevel.Info, "первая");
            log.Write(LogLevel.Info, "вторая");
        }

        Assert.All(log.Messages, line => Assert.StartsWith("tick=7 ", line, StringComparison.Ordinal));
    }

    /// <summary>And it stops at the end of the reason, or every later line would claim it.</summary>
    [Fact]
    public void AfterTheReasonEndsTheTraceIsGone()
    {
        var log = new CollectingLog();

        using (Trace.Begin("tick=7"))
        {
            log.Write(LogLevel.Info, "внутри");
        }

        log.Write(LogLevel.Info, "снаружи");

        Assert.Equal("снаружи", log.Messages.Last());
    }

    /// <summary>
    /// Every tick is its own reason, so two ticks cannot be read as one. This is the whole point
    /// for the burst that prompted it.
    /// </summary>
    [Fact]
    public async Task TwoTicksAreTwoTraces()
    {
        var world = Watching();

        await world.Watcher.RunAsync();
        await world.Watcher.RunAsync();

        Assert.Equal(2, Traces(world).Count);
    }

    /// <summary>
    /// The tick that queues a run names it, so the two traces can be joined by reading rather
    /// than by querying the database.
    /// </summary>
    [Fact]
    public async Task TheTickSaysWhichRunItQueued()
    {
        var world = Watching();
        world.Fake.Updated = ServerJson.SyncPage(updated:
        [
            ServerJson.Message(
                "msg-1",
                RoomId,
                TestWorld.Now,
                mentions: [ServerJson.PersonMention(TestWorld.MyUserId)]),
        ]);

        await world.Watcher.RunAsync();

        Assert.Single(
            world.Log.Messages,
            line => line.StartsWith("tick=", StringComparison.Ordinal)
                && line.Contains("run 1", StringComparison.Ordinal));
    }

    /// <summary>
    /// And the run's own lines carry its own id. A run outlives the tick it grew from — that is
    /// what §9 arranged — so it cannot borrow the tick's scope; it opens one of its own.
    /// </summary>
    [Fact]
    public async Task TheRunsLinesCarryTheRunsTrace()
    {
        var world = Watching();
        world.Fake.Updated = ServerJson.SyncPage(updated:
        [
            ServerJson.Message(
                "msg-1",
                RoomId,
                TestWorld.Now,
                mentions: [ServerJson.PersonMention(TestWorld.MyUserId)]),
        ]);
        world.Agent.Verdict = new ClassifierVerdict { Category = "notice", Reason = "к сведению" };

        await world.Watcher.RunAsync();
        await world.Agents.RunPendingAsync();

        Assert.Contains(world.Log.Messages, line => line.StartsWith("run=1 ", StringComparison.Ordinal));
    }

    private static TestWorld Watching()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, RoomKind.PrivateGroup);
        world.Fake.RoomsGet = ServerJson.RoomsGet(ServerJson.Room(RoomId, "p", TestWorld.Now));
        return world;
    }

    private static IReadOnlyList<string> Traces(TestWorld world) =>
        world.Log.Messages
            .Where(line => line.StartsWith("tick=", StringComparison.Ordinal))
            .Select(line => line.Split(' ')[0])
            .Distinct(StringComparer.Ordinal)
            .ToList();
}

using RocketAgent.Core.Tests.Fakes;
using RocketAgent.Reader;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §11.1 — the tools that exist only when the server was started with <c>--debug</c>.
///
/// The gate is the whole point. <c>set_room</c> decides how much history the collector
/// downloads, and §11 keeps it away from the agent for one reason: an agent reads message text
/// that other people wrote, and text is not authority. What makes the exception defensible is
/// that the switch is on the command line — the human who wrote the registration chose it, and
/// nothing the agent reads can change its own arguments. So the release surface is read-only by
/// construction and not by review.
/// </summary>
public sealed class DebugSurfaceTests
{
    private const string RoomId = "room-crm-frontend";

    /// <summary>The eight of the §11 table, and nothing beyond them, when no flag was given.</summary>
    [Fact]
    public void WithoutTheFlagTheSurfaceOffersNoWriteAtAll()
    {
        var names = Surface(new TestWorld(), debug: false).Tools.Select(tool => tool.Name).ToList();

        Assert.DoesNotContain(DebugTools.SetRoom, names);
        Assert.Contains("list_rooms", names);
    }

    [Fact]
    public void WithTheFlagSetRoomIsOffered() =>
        Assert.Contains(
            DebugTools.SetRoom,
            Surface(new TestWorld(), debug: true).Tools.Select(tool => tool.Name));

    /// <summary>
    /// Calling it without the flag is refused, not silently ignored. A tool that answered
    /// "success" and changed nothing would tell an agent the room is now being downloaded.
    /// </summary>
    [Fact]
    public async Task WithoutTheFlagCallingSetRoomIsRefused()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, depth: RoomDepth.Unset);

        var result = await Surface(world, debug: false).InvokeAsync(
            DebugTools.SetRoom,
            new Dictionary<string, string?> { ["room"] = RoomId, ["depth"] = "full" });

        Assert.True(result.IsError);
        Assert.Equal(RoomDepth.Unset, world.Rooms.Find(RoomId)!.Depth);
    }

    [Fact]
    public async Task WithTheFlagSetRoomChangesTheRoom()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, depth: RoomDepth.Unset, attention: RoomAttention.Mentions);

        var result = await Surface(world, debug: true).InvokeAsync(
            DebugTools.SetRoom,
            new Dictionary<string, string?> { ["room"] = RoomId, ["depth"] = "recent" });

        Assert.False(result.IsError);
        Assert.Equal(RoomDepth.Recent, world.Rooms.Find(RoomId)!.Depth);
    }

    /// <summary>
    /// SPEC §6: widening the border clears <c>backfill_done</c>, so the walk carries on from the
    /// same <c>synced_from</c>. Left set, the wider border would be a setting that changes
    /// nothing — and this path reaches the same rule as the watcher's own command because both
    /// call one implementation.
    /// </summary>
    [Fact]
    public async Task WideningThroughTheToolReopensTheWalk()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, depth: RoomDepth.Recent, backfillDone: true);

        await Surface(world, debug: true).InvokeAsync(
            DebugTools.SetRoom,
            new Dictionary<string, string?> { ["room"] = RoomId, ["depth"] = "full" });

        Assert.False(world.Rooms.Find(RoomId)!.BackfillDone);
    }

    /// <summary>A name nobody answers to is a refusal naming it, never a quiet no-op (SPEC §11).</summary>
    [Fact]
    public async Task AnUnknownRoomIsRefusedByName()
    {
        var result = await Surface(new TestWorld(), debug: true).InvokeAsync(
            DebugTools.SetRoom,
            new Dictionary<string, string?> { ["room"] = "no-such-room", ["depth"] = "full" });

        Assert.True(result.IsError);
        Assert.Contains("no-such-room", result.ErrorMessage!, StringComparison.Ordinal);
    }

    /// <summary>
    /// The CLI never grows these: it already has the watcher's own <c>set-room</c>, and a second
    /// spelling of one operation is two places for the rule to drift (SPEC §11).
    /// </summary>
    [Fact]
    public void TheReaderCliDoesNotGrowTheDebugTools() =>
        Assert.DoesNotContain(
            DebugTools.SetRoom,
            new CliSurface(new TestWorld().Operations, new WatcherSettings())
                .Commands.Select(command => command.Name));

    private static McpSurface Surface(TestWorld world, bool debug) =>
        new(world.Operations, world.Settings, world.Rooms, debug);
}

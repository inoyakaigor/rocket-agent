using RocketAgent.Core.Tests.Fakes;
using RocketAgent.Watcher;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §11 — <c>rocket-watcher set-room</c>, the only operation in the whole system that writes
/// anything but cache rows. It lives on the watcher and only as a CLI on purpose: an agent
/// reading untrusted text must not be able to put <c>full</c> on every chat at once and turn the
/// collector into a downloader.
///
/// The room is named the way a human names it — SPEC §4 keeps both <c>name</c> and <c>fname</c>
/// because they diverge on rename and on discussions, and <c>fname</c> is the one shown in the
/// client.
/// </summary>
public sealed class SetRoomCommandTests
{
    private const string RoomId = "room-crm-frontend";
    private const string Slug = "crm-frontend";
    private const string Display = "CRM Фронтенд";

    [Fact]
    public void SetRoomChangesTheDepthOfTheRoom()
    {
        var rooms = WithOneRoom();

        Run(rooms, [SetRoomCommand.Name, Slug, "--depth", "full"]);

        Assert.Equal(RoomDepth.Full, rooms.Get(RoomId).Depth);
    }

    /// <summary>
    /// <c>attention</c> is the second axis and independent of <c>depth</c> (SPEC §4): one call
    /// naming both has to land both.
    /// </summary>
    [Fact]
    public void SetRoomChangesTheAttentionOfTheRoom()
    {
        var rooms = WithOneRoom();

        Run(rooms, [SetRoomCommand.Name, Slug, "--depth", "none", "--attention", "ignore"]);

        Assert.Equal(RoomAttention.Ignore, rooms.Get(RoomId).Attention);
    }

    /// <summary>Success is exit code zero (SPEC §11).</summary>
    [Fact]
    public void SuccessfulSetRoomExitsWithZero()
    {
        var result = Run(WithOneRoom(), [SetRoomCommand.Name, Slug, "--depth", "recent"]);

        Assert.Equal(0, result.ExitCode);
    }

    [Fact]
    public void RoomCanBeNamedByItsSlug()
    {
        var rooms = WithOneRoom();

        Run(rooms, [SetRoomCommand.Name, Slug, "--attention", "digest"]);

        Assert.Equal(RoomAttention.Digest, rooms.Get(RoomId).Attention);
    }

    /// <summary>
    /// And by the display name, which is the only one the human has seen (SPEC §4, §12.18).
    /// </summary>
    [Fact]
    public void RoomCanBeNamedByItsDisplayName()
    {
        var rooms = WithOneRoom();

        Run(rooms, [SetRoomCommand.Name, Display, "--attention", "digest"]);

        Assert.Equal(RoomAttention.Digest, rooms.Get(RoomId).Attention);
    }

    /// <summary>
    /// SPEC §6 spells out the one asymmetry of the two borders: widening from <c>recent</c> to
    /// <c>full</c> clears <c>backfill_done</c> so the walk carries on from the same
    /// <c>synced_from</c>. Leaving the flag set would make the wider border a setting that
    /// changes nothing.
    /// </summary>
    [Fact]
    public void WideningRecentToFullClearsBackfillDone()
    {
        var rooms = WithOneRoom(depth: RoomDepth.Recent, backfillDone: true);

        Run(rooms, [SetRoomCommand.Name, Slug, "--depth", "full"]);

        Assert.False(rooms.Get(RoomId).BackfillDone);
    }

    /// <summary>
    /// A <c>depth</c> outside the four of SPEC §4 is a loud refusal. Writing it would put a
    /// value in the column that the loop then cannot read — the quiet lie SPEC §4 keeps out of
    /// the schema.
    /// </summary>
    [Fact]
    public void UnknownDepthExitsWithNonZeroCode()
    {
        var result = Run(WithOneRoom(), [SetRoomCommand.Name, Slug, "--depth", "everything"]);

        Assert.NotEqual(0, result.ExitCode);
    }

    [Fact]
    public void UnknownDepthLeavesTheRoomAsItWas()
    {
        var rooms = WithOneRoom(depth: RoomDepth.Unset);

        Run(rooms, [SetRoomCommand.Name, Slug, "--depth", "everything"]);

        Assert.Equal(RoomDepth.Unset, rooms.Get(RoomId).Depth);
    }

    /// <summary>The same for the other axis — three values and no fourth (SPEC §4).</summary>
    [Fact]
    public void UnknownAttentionExitsWithNonZeroCode()
    {
        var result = Run(WithOneRoom(), [SetRoomCommand.Name, Slug, "--attention", "loud"]);

        Assert.NotEqual(0, result.ExitCode);
    }

    [Fact]
    public void UnknownAttentionIsNamedInTheRefusal()
    {
        var result = Run(WithOneRoom(), [SetRoomCommand.Name, Slug, "--attention", "loud"]);

        Assert.Contains("loud", result.Stderr, StringComparison.Ordinal);
    }

    /// <summary>
    /// A room nobody has heard of is a refusal too: silently doing nothing would look exactly
    /// like a room that was marked up.
    /// </summary>
    [Fact]
    public void UnknownRoomExitsWithNonZeroCode()
    {
        var result = Run(WithOneRoom(), [SetRoomCommand.Name, "room-nobody-has-seen", "--depth", "full"]);

        Assert.NotEqual(0, result.ExitCode);
    }

    /// <summary>And the text of a refusal is on stderr, naming what was not found (SPEC §11).</summary>
    [Fact]
    public void UnknownRoomIsNamedInTheRefusalOnStderr()
    {
        var result = Run(WithOneRoom(), [SetRoomCommand.Name, "room-nobody-has-seen", "--depth", "full"]);

        Assert.Contains("room-nobody-has-seen", result.Stderr, StringComparison.Ordinal);
    }

    private static InMemoryRoomStore WithOneRoom(
        RoomDepth depth = RoomDepth.Unset,
        RoomAttention attention = RoomAttention.Mentions,
        bool backfillDone = false)
    {
        var rooms = new InMemoryRoomStore();
        rooms.Save(new Room
        {
            Id = RoomId,
            Kind = RoomKind.PrivateGroup,
            Name = Slug,
            Fname = Display,
            Depth = depth,
            Attention = attention,
            BackfillDone = backfillDone,
        });

        return rooms;
    }

    private static WatcherCliResult Run(IRoomStore rooms, string[] args) =>
        new SetRoomCommand(rooms, new CollectingLog()).Run(args);
}

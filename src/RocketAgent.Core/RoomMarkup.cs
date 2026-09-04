using System.Globalization;

namespace RocketAgent.Core;

/// <summary>
/// The one operation of the whole system that changes what the collector does (SPEC §4, §6, §11):
/// giving a room its <c>depth</c> and its <c>attention</c>.
///
/// In Core and not in the watcher, because two callers reach it now — the watcher's
/// <c>set-room</c> and the reader's debug tool of §11.1 — and the rules it carries are not the
/// kind that may differ between them. Which name a room answers to, what happens when two rooms
/// answer to one, and whether a widened border reopens the backwards walk: each of those is a
/// decision about the cache, and a second copy of it is a second answer waiting to disagree.
/// </summary>
public static class RoomMarkup
{
    /// <summary>
    /// Applies whichever of the two marks were asked for and returns what happened.
    ///
    /// Both marks optional and at least one required: a call that named neither would be a
    /// caller who believes he changed something (SPEC §11).
    /// </summary>
    public static RoomMarkupResult Apply(
        IRoomStore rooms,
        string wanted,
        RoomDepth? depth,
        RoomAttention? attention)
    {
        if (depth is null && attention is null)
        {
            return RoomMarkupResult.Refused($"nothing to set on '{wanted}'");
        }

        // A room nobody has heard of is a refusal: doing nothing quietly would look exactly like
        // a room that was marked up (SPEC §11).
        var found = rooms.All().Where(room => IsNamed(room, wanted)).ToList();

        if (found.Count == 0)
        {
            return RoomMarkupResult.Refused(
                $"no room named '{wanted}' — a room is known by its name or by the name shown "
                + "in the client (SPEC §4)");
        }

        if (found.Count > 1)
        {
            // Two rooms answering to one name is rare, and picking one of them would be a silent
            // guess about which chat the human meant to widen.
            return RoomMarkupResult.Refused(
                $"'{wanted}' names {found.Count.ToString(CultureInfo.InvariantCulture)} rooms — "
                + "mark them up one at a time");
        }

        var before = found[0];
        var after = before with
        {
            Depth = depth ?? before.Depth,
            Attention = attention ?? before.Attention,
        };

        // SPEC §6: the one asymmetry of the two borders. Widening clears backfill_done so the
        // walk carries on from the same synced_from — leaving the flag set would make the wider
        // border a setting that changes nothing. Narrowing deletes nothing: the border is "how
        // far to read", not retention.
        if (Widens(before.Depth, after.Depth))
        {
            after = after with { BackfillDone = false };
        }

        rooms.Save(after);

        return RoomMarkupResult.Applied(
            after,
            $"{after.Id} depth={RoomDepths.ToRaw(after.Depth)} "
            + $"attention={RoomAttentions.ToRaw(after.Attention)}");
    }

    /// <summary>
    /// SPEC §4 keeps both names because they diverge on rename and on discussions, and
    /// <c>fname</c> is the one the human has actually seen. Both, and only those two: §4 says
    /// the pair is what a room answers to.
    /// </summary>
    private static bool IsNamed(Room room, string wanted) =>
        string.Equals(room.Name, wanted, StringComparison.Ordinal)
        || string.Equals(room.Fname, wanted, StringComparison.Ordinal);

    /// <summary>
    /// Whether the new border reads further back than the old one. <c>unset</c> and <c>none</c>
    /// weigh the same: neither reads any history, so moving between them widens nothing.
    /// </summary>
    private static bool Widens(RoomDepth before, RoomDepth after) => Reach(after) > Reach(before);

    private static int Reach(RoomDepth depth) => depth switch
    {
        RoomDepth.Unset or RoomDepth.None => 0,
        RoomDepth.Recent => 1,
        RoomDepth.Full => 2,
        _ => throw new ArgumentOutOfRangeException(nameof(depth), depth, "unknown depth"),
    };
}

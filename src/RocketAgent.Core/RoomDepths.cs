namespace RocketAgent.Core;

/// <summary>
/// Maps <see cref="RoomDepth"/> onto the text <c>rooms.depth</c> stores, and back (SPEC §4).
/// The same map serves the <c>depth</c> filter of <c>list_rooms</c> and the <c>--depth</c> of
/// <c>set-room</c> (SPEC §11): the human marks a room up with one word and filters by the word
/// they read back, so the two spellings have to come from one place — a second copy is a place
/// for a fifth value to appear on one side only.
/// </summary>
public static class RoomDepths
{
    /// <summary>The four borders of SPEC §4 and no fifth, so the mapping is total and explicit.</summary>
    public static string ToRaw(RoomDepth depth) => depth switch
    {
        RoomDepth.Unset => "unset",
        RoomDepth.None => "none",
        RoomDepth.Recent => "recent",
        RoomDepth.Full => "full",
        _ => throw new ArgumentOutOfRangeException(nameof(depth), depth, "unknown depth"),
    };

    public static bool TryParse(string depth, out RoomDepth parsed)
    {
        switch (depth)
        {
            case "unset":
                parsed = RoomDepth.Unset;
                return true;
            case "none":
                parsed = RoomDepth.None;
                return true;
            case "recent":
                parsed = RoomDepth.Recent;
                return true;
            case "full":
                parsed = RoomDepth.Full;
                return true;
            default:
                parsed = default;
                return false;
        }
    }
}

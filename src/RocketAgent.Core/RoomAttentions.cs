namespace RocketAgent.Core;

/// <summary>
/// Maps <see cref="RoomAttention"/> onto the text <c>rooms.attention</c> stores, and back
/// (SPEC §4) — the companion of <see cref="RoomDepths"/> on the other axis, and one place for
/// the same reason.
/// </summary>
public static class RoomAttentions
{
    /// <summary>The three marks of SPEC §4 and no fourth, so the mapping is total and explicit.</summary>
    public static string ToRaw(RoomAttention attention) => attention switch
    {
        RoomAttention.Ignore => "ignore",
        RoomAttention.Mentions => "mentions",
        RoomAttention.Digest => "digest",
        _ => throw new ArgumentOutOfRangeException(nameof(attention), attention, "unknown attention"),
    };

    public static bool TryParse(string attention, out RoomAttention parsed)
    {
        switch (attention)
        {
            case "ignore":
                parsed = RoomAttention.Ignore;
                return true;
            case "mentions":
                parsed = RoomAttention.Mentions;
                return true;
            case "digest":
                parsed = RoomAttention.Digest;
                return true;
            default:
                parsed = default;
                return false;
        }
    }
}

namespace RocketAgent.Core;

/// <summary>
/// Maps the raw <c>t</c> of <c>rooms.get</c> onto <see cref="RoomKind"/>. An unknown value is
/// not an error: such a room is not written to <c>rooms</c> at all, only logged, because its
/// history endpoint cannot be guessed (SPEC §9).
/// </summary>
public static class RoomKinds
{
    /// <summary>The raw <c>t</c> a kind is stored under in <c>rooms.kind</c> (SPEC §4).</summary>
    public static string ToRaw(RoomKind kind) => kind switch
    {
        RoomKind.Direct => "d",
        RoomKind.Channel => "c",
        RoomKind.PrivateGroup => "p",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "no raw t for this room kind"),
    };

    public static bool TryParse(string kind, out RoomKind parsed)
    {
        switch (kind)
        {
            case "d":
                parsed = RoomKind.Direct;
                return true;
            case "c":
                parsed = RoomKind.Channel;
                return true;
            case "p":
                parsed = RoomKind.PrivateGroup;
                return true;
            default:
                parsed = default;
                return false;
        }
    }
}

namespace RocketAgent.Core;

/// <summary>
/// Finding the room a caller meant (SPEC §4): by id, or by either of the two names it answers
/// to.
///
/// One place, because every path that takes a room from a human or an agent needs the same
/// answer. An agent reads a name out of <c>list_rooms</c> and passes it back — and a read path
/// that only matched the id told it the room was unknown, which reads as "no such chat" rather
/// than "wrong identifier". That happened in the first live session.
/// </summary>
public static class RoomLookup
{
    /// <summary>
    /// The room, or <c>null</c>. Two rooms answering to one name give <c>null</c> as well:
    /// picking one would be a silent guess about which chat was meant, and the caller's refusal
    /// is the honest answer.
    /// </summary>
    public static Room? Find(IRoomStore rooms, string wanted)
    {
        // The id first and on its own: it is unique by definition, so a name that happens to
        // equal another room's id cannot shadow it.
        if (rooms.Find(wanted) is { } byId)
        {
            return byId;
        }

        var named = rooms.All()
            .Where(room =>
                string.Equals(room.Name, wanted, StringComparison.Ordinal)
                || string.Equals(room.Fname, wanted, StringComparison.Ordinal))
            .ToList();

        return named.Count == 1 ? named[0] : null;
    }
}

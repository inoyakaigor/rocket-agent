namespace RocketAgent.Core.Tests.Fakes;

/// <summary>
/// The <c>rooms</c> table without SQLite. SQLite, WAL and schema ownership are a
/// separate tranche; this tranche only needs the state behind the interface.
/// </summary>
internal sealed class InMemoryRoomStore : IRoomStore
{
    private readonly Dictionary<string, Room> _rooms = new(StringComparer.Ordinal);

    public Room? Find(string roomId) => _rooms.TryGetValue(roomId, out var room) ? room : null;

    public IReadOnlyList<Room> All() => _rooms.Values.ToList();

    /// <summary>
    /// How many times a row was written. Counted because "the names are already right" has to be
    /// distinguishable from "the names were written again with the same values" — the second
    /// rewrites the whole table once a minute and looks identical from the outside.
    /// </summary>
    public int Saves { get; private set; }

    public void Save(Room room)
    {
        Saves++;
        _rooms[room.Id] = room;
    }

    /// <summary>Reads back a row the test asserts on, failing loudly when it is missing.</summary>
    public Room Get(string roomId) =>
        Find(roomId) ?? throw new InvalidOperationException($"room '{roomId}' is not in the store");
}

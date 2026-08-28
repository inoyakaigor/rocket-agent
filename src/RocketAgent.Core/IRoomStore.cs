namespace RocketAgent.Core;

/// <summary>Access to the <c>rooms</c> table (SPEC §4).</summary>
public interface IRoomStore
{
    Room? Find(string roomId);

    IReadOnlyList<Room> All();

    /// <summary>Insert or replace the row.</summary>
    void Save(Room room);
}

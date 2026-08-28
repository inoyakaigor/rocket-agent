namespace RocketAgent.Core;

/// <summary>
/// A read named a room that is not in <c>rooms</c>. The room set is decided by
/// <c>rooms.get</c>, which the reader may not call, so it can neither create the room nor
/// initialise its watermarks — the honest answer is a refusal and never an empty result
/// (SPEC §6).
/// </summary>
public sealed class UnknownRoomException : InvalidOperationException
{
    public UnknownRoomException(string roomId)
        : base($"room '{roomId}' is unknown, the watcher has not seen it yet") => RoomId = roomId;

    public string RoomId { get; }
}

namespace RocketAgent.Core;

/// <summary>
/// What happens with new messages of a room — the axis independent of
/// <see cref="RoomDepth"/> (SPEC §4).
/// </summary>
public enum RoomAttention
{
    /// <summary>Not read at all: no requests, no cache writes — in the watcher or on the read path.</summary>
    Ignore,

    /// <summary>Tail is read; the agent only wakes on personal mentions.</summary>
    Mentions,

    /// <summary>Same as <see cref="Mentions"/> plus the periodic digest run.</summary>
    Digest,
}

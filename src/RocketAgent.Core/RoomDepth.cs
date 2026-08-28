namespace RocketAgent.Core;

/// <summary>How far back history is walked for a room (SPEC §4, §6).</summary>
public enum RoomDepth
{
    /// <summary>Not triaged yet — no backfill.</summary>
    Unset,

    /// <summary>Triaged and deliberately not backfilled.</summary>
    None,

    /// <summary>Back by <c>recent_depth</c> messages.</summary>
    Recent,

    /// <summary>Back to the start of the room's history.</summary>
    Full,
}

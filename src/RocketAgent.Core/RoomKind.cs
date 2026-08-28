namespace RocketAgent.Core;

/// <summary>
/// Room type from <c>rooms.get</c>. Only three values exist for this user (SPEC §9, §12.10);
/// anything else is not written to <c>rooms</c> at all.
/// </summary>
public enum RoomKind
{
    /// <summary><c>d</c> — direct message.</summary>
    Direct,

    /// <summary><c>c</c> — public channel.</summary>
    Channel,

    /// <summary><c>p</c> — private group.</summary>
    PrivateGroup,
}

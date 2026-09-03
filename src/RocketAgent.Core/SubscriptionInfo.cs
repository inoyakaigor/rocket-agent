namespace RocketAgent.Core;

/// <summary>
/// One element of <c>subscriptions.get</c>'s <c>update[]</c> — the only endpoint that carries
/// both names of a room (SPEC §4, §5). Measured live: for a direct message <c>rooms.get</c>
/// returns neither <c>name</c> nor <c>fname</c>, while the subscription holds
/// <c>name = i.chsherbakov</c> and <c>fname = Ivan Chsherbakov</c>.
/// </summary>
public sealed record SubscriptionInfo
{
    /// <summary><c>rid</c> — the room this subscription is to, not the subscription's own id.</summary>
    public required string RoomId { get; init; }

    /// <summary>What the room is addressed by: the channel slug, or the counterpart's login.</summary>
    public string? Name { get; init; }

    /// <summary>What the room is called: the display name, or the counterpart's human name.</summary>
    public string? Fname { get; init; }

    /// <summary>
    /// <c>_updatedAt</c> of the subscription. The next <c>updatedSince</c> is taken from the
    /// largest one seen, so a rename arrives without asking for all 195 again (SPEC §5, §9).
    /// </summary>
    public required DateTimeOffset UpdatedAt { get; init; }
}

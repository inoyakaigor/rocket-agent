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
    /// <c>t</c> — what the room is now, or <see langword="null"/> when the answer carried a
    /// letter this build does not know.
    ///
    /// Here because a room's type is not fixed for its life (docs/bugs/41): a private group can
    /// be made public, and everything the cache decides from the kind is wrong from that moment
    /// until somebody notices. Measured on the live cache — <c>P2_FT_33_…_support</c> was
    /// addressed <c>/group/</c> by the server through September and <c>/channel/</c> through
    /// October, while the row kept saying <c>p</c>.
    /// </summary>
    public RoomKind? Kind { get; init; }

    /// <summary>
    /// <c>_updatedAt</c> of the subscription. The next <c>updatedSince</c> is taken from the
    /// largest one seen, so a rename arrives without asking for all 195 again (SPEC §5, §9).
    /// </summary>
    public required DateTimeOffset UpdatedAt { get; init; }
}

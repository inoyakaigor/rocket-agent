namespace RocketAgent.Core;

/// <summary>
/// One element of <c>rooms.get</c>'s <c>update[]</c>. <see cref="Kind"/> stays a raw
/// string because an unknown <c>t</c> must be recognisable and skipped (SPEC §9).
/// </summary>
public sealed record RoomInfo
{
    public required string Id { get; init; }

    /// <summary>Raw <c>t</c> from the server: <c>c</c>, <c>p</c>, <c>d</c> — or something we do not handle.</summary>
    public required string Kind { get; init; }

    public string? Name { get; init; }

    public string? Fname { get; init; }

    /// <summary>
    /// <c>_updatedAt</c> of the room. Change detection is built on this, never on
    /// <c>lm</c> (SPEC §12.16, §12.18).
    /// </summary>
    public required DateTimeOffset UpdatedAt { get; init; }
}

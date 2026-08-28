namespace RocketAgent.Core;

/// <summary>A message as parsed out of a server response.</summary>
public sealed record ServerMessage
{
    public required string Id { get; init; }

    public required string RoomId { get; init; }

    public string? Tmid { get; init; }

    public required string Author { get; init; }

    public required DateTimeOffset Ts { get; init; }

    /// <summary><c>_updatedAt</c> — moves on edit and on other server activity (SPEC §12.5).</summary>
    public required DateTimeOffset UpdatedAt { get; init; }

    public string? Text { get; init; }

    /// <summary>The element's JSON exactly as the server sent it.</summary>
    public required string Raw { get; init; }
}

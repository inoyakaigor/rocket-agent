namespace RocketAgent.Reader;

/// <summary>
/// One tool of the MCP surface (SPEC §11). The name is the operation's name — the same one the
/// CLI command carries, because the two surfaces are one interface with two shapes.
/// </summary>
public sealed record McpToolDescriptor
{
    public required string Name { get; init; }

    /// <summary>
    /// What the operation is for. The agent picks a tool by this text alone, so an empty one
    /// turns the choice into a guess.
    /// </summary>
    public required string Description { get; init; }

    /// <summary>The argument schema. Empty only for an operation that genuinely takes none.</summary>
    public required IReadOnlyList<McpToolArgument> Arguments { get; init; }
}

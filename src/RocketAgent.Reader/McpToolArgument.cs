namespace RocketAgent.Reader;

/// <summary>
/// One argument of an MCP tool. SPEC §11 gives the two surfaces the same names and the same
/// arguments, so this is the CLI's argument spelled for a schema — with the description the
/// agent reads instead of guessing.
/// </summary>
public sealed record McpToolArgument
{
    public required string Name { get; init; }

    /// <summary>What the argument means. Never empty: an undescribed argument is a guess.</summary>
    public required string Description { get; init; }

    /// <summary>
    /// Whether the operation is callable without it. <c>get_history(room, limit, before?, …)</c>
    /// of SPEC §11 marks its optional arguments with a question mark, and this is that mark.
    /// </summary>
    public required bool Required { get; init; }
}

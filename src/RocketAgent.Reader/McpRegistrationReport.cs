namespace RocketAgent.Reader;

public sealed record McpRegistrationReport
{
    public required McpHost Host { get; init; }

    public required McpRegistrationOutcome Outcome { get; init; }

    public string Detail { get; init; } = string.Empty;
}

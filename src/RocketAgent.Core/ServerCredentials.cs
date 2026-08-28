namespace RocketAgent.Core;

/// <summary>
/// <c>[server]</c> section of <c>settings.ini</c>. The token goes into the
/// <c>X-Auth-Token</c> header of every request and into no log line, ever (SPEC §2, §5).
/// </summary>
public sealed record ServerCredentials
{
    public required Uri BaseUrl { get; init; }

    public required string UserId { get; init; }

    public required string Token { get; init; }
}

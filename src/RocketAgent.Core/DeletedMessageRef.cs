namespace RocketAgent.Core;

/// <summary>
/// One element of <c>result.deleted[]</c>. The server returns nothing but these two
/// fields, ever, in any mode (SPEC §6, §12.14).
/// </summary>
public sealed record DeletedMessageRef
{
    public required string Id { get; init; }

    public required DateTimeOffset DeletedAt { get; init; }
}

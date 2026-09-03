using RocketAgent.Core.Tests.Fakes;
using RocketAgent.Reader;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §11 — a <c>limit</c> below one is refused on both surfaces and by every operation that
/// takes one.
///
/// Zero is the dangerous value, not a negative one. An agent that asks for zero rooms gets an
/// empty table and exit 0, which reads exactly like "nothing matched your filter" — and the
/// conclusion it draws from that is about the workspace, not about its own argument. The rule
/// is the same one that makes an unparseable <c>--depth</c> a refusal rather than a dropped
/// filter: an argument that cannot express a useful request must say so.
/// </summary>
public sealed class LimitRefusalTests
{
    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    public async Task TheCliRefusesAListRoomsLimitBelowOne(string limit)
    {
        var world = Populated();

        var result = await Cli(world).RunAsync(["list_rooms", "--limit", limit]);

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("limit", result.Stderr, StringComparison.Ordinal);
        Assert.Contains(limit, result.Stderr, StringComparison.Ordinal);
        Assert.Empty(result.Stdout);
    }

    /// <summary>
    /// The read operations take the same word and it means the same thing there, so a ceiling
    /// nobody can satisfy is refused there too — otherwise the rule would hold on the one
    /// operation that happens to have been asked about.
    /// </summary>
    [Fact]
    public async Task TheCliRefusesAGetHistoryLimitBelowOne()
    {
        var world = Populated();

        var result = await Cli(world).RunAsync(["get_history", "--room", RoomId, "--limit", "0"]);

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("limit", result.Stderr, StringComparison.Ordinal);
        Assert.Empty(result.Stdout);
    }

    [Fact]
    public async Task TheMcpSurfaceRefusesAListRoomsLimitBelowOne()
    {
        var world = Populated();

        var result = await Mcp(world).InvokeAsync(
            "list_rooms",
            new Dictionary<string, string?> { ["limit"] = "0" });

        Assert.True(result.IsError);
        Assert.Contains("limit", result.ErrorMessage!, StringComparison.Ordinal);
    }

    /// <summary>
    /// One is a real request and stays one: the refusal is about zero and below, and a rule that
    /// swallowed the smallest useful answer would be worse than the hole it closes.
    /// </summary>
    [Fact]
    public async Task ALimitOfOneIsAnswered()
    {
        var world = Populated();

        var result = await Cli(world).RunAsync(["list_rooms", "--limit", "1"]);

        Assert.Equal(0, result.ExitCode);
        Assert.NotEmpty(result.Stdout);
    }

    private const string RoomId = "room-crm-frontend";

    private static TestWorld Populated()
    {
        var world = new TestWorld();
        world.AddRoom(RoomId);
        world.AddRoom("room-env-staging");
        return world;
    }

    private static CliSurface Cli(TestWorld world) => new(world.Operations, world.Settings);

    private static McpSurface Mcp(TestWorld world) => new(world.Operations, world.Settings);
}

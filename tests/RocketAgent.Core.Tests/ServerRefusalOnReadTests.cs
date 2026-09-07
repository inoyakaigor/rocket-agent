using System.Net;
using RocketAgent.Core.Tests.Fakes;
using RocketAgent.Reader;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §5, §11 — a server that refuses while a read is catching a room's tail up.
///
/// Found the hard way: the token in settings.ini had stopped working, and every read that
/// touched the server died with an unhandled RocketRequestFailed and a stack trace. On the CLI
/// that is a crash where §11 asks for a line and a code; on the MCP surface the SDK swallowed it
/// into "An error occurred invoking 'get_history'", so the agent could not learn that the
/// credentials were the problem — the one thing a human could have fixed in a minute.
///
/// Both surfaces already turn a refusal of the core into a readable one. This exception simply
/// did not descend from what they caught, and no read had ever been asked to survive it.
/// </summary>
public sealed class ServerRefusalOnReadTests
{
    private const string RoomId = "room-crm-frontend";

    [Fact]
    public async Task TheCliAnswersARefusedRequestWithALineAndACode()
    {
        var world = Refusing();

        var result = await new CliSurface(world.Operations, world.Settings)
            .RunAsync(["get_history", "--room", RoomId, "--limit", "5"]);

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("401", result.Stderr, StringComparison.Ordinal);
        Assert.Empty(result.Stdout);
    }

    /// <summary>
    /// The range read reaches the server too, since a range whose upper bound is now has to
    /// catch the tail up (SPEC §6). It must refuse the same way, or the two readings of one
    /// operation fail differently.
    /// </summary>
    [Fact]
    public async Task TheRangeReadRefusesTheSameWay()
    {
        var world = Refusing();

        var result = await new CliSurface(world.Operations, world.Settings).RunAsync(
        [
            "get_history",
            "--room", RoomId,
            "--from", "2026-08-14T00:00:00Z",
            "--to", "2026-08-15T23:59:59Z",
        ]);

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("401", result.Stderr, StringComparison.Ordinal);
    }

    /// <summary>
    /// And on the MCP surface it is a tool error carrying the status, not a generic one. The
    /// status is the whole message here: 401 tells a human to reissue a token, 429 to wait.
    /// </summary>
    [Fact]
    public async Task TheMcpSurfaceCarriesTheStatusOut()
    {
        var world = Refusing();

        var result = await new McpSurface(world.Operations, world.Settings).InvokeAsync(
            "get_history",
            new Dictionary<string, string?> { ["room"] = RoomId, ["limit"] = "5" });

        Assert.True(result.IsError);
        Assert.Contains("401", result.ErrorMessage!, StringComparison.Ordinal);
    }

    /// <summary>A room fresh enough to answer from cache is untouched by any of this (SPEC §6).</summary>
    [Fact]
    public async Task AFreshRoomStillAnswersFromCache()
    {
        var world = Refusing(stale: false);

        var result = await new CliSurface(world.Operations, world.Settings)
            .RunAsync(["get_history", "--room", RoomId, "--limit", "5"]);

        Assert.Equal(0, result.ExitCode);
    }

    private static TestWorld Refusing(bool stale = true)
    {
        var world = new TestWorld();
        world.AddRoom(RoomId, checkedAt: stale ? TestWorld.Now.AddHours(-2) : TestWorld.Now);
        world.Fake.Failure = _ => FakeReply.Error(HttpStatusCode.Unauthorized);
        return world;
    }
}

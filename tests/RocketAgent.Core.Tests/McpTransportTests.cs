using System.Text.Json;
using RocketAgent.Core.Tests.Fakes;
using RocketAgent.Reader;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §1, §11 — <c>rocket-reader mcp</c> is a real MCP server over stdio, and
/// <c>rocket-reader &lt;команда&gt;</c> is the CLI. The transport is a seam and not a second
/// surface: what the SDK server announces is <see cref="McpSurface.Tools"/> itself, because a
/// list kept twice is a list that drifts, and the half the agent sees is the wrong one.
/// </summary>
public sealed class McpTransportTests
{
    /// <summary>
    /// Exactly the tools of the surface — nothing the SDK adds of its own, and nothing of ours
    /// that never reached the client.
    /// </summary>
    [Fact]
    public void StdioServerAnnouncesExactlyTheToolsOfTheSurface()
    {
        var surface = Surface();

        Assert.Equal(
            surface.Tools.Select(tool => tool.Name).Order(StringComparer.Ordinal),
            Announced(surface).Select(tool => tool.Name).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// And under the descriptions the surface wrote: the agent picks a tool by that text, so a
    /// description invented at the transport is a second answer to "what is this for".
    /// </summary>
    [Fact]
    public void StdioServerAnnouncesTheDescriptionTheSurfaceWrote()
    {
        var surface = Surface();
        var expected = surface.Tools.Single(tool => tool.Name == "get_thread").Description;

        Assert.Equal(expected, Announced(surface).Single(tool => tool.Name == "get_thread").Description);
    }

    /// <summary>
    /// The schema keeps the required arguments of the surface: an argument the surface demands
    /// but the schema calls optional is a call the agent makes and the core refuses.
    /// </summary>
    [Fact]
    public void StdioServerSchemaMarksTheRequiredArgumentsOfTheSurface()
    {
        var schema = Announced(Surface()).Single(tool => tool.Name == "get_thread").InputSchema;

        Assert.Contains(
            "tmid",
            schema.GetProperty("required").EnumerateArray().Select(value => value.GetString()));
    }

    /// <summary>SPEC §1: the word <c>mcp</c> raises the stdio server.</summary>
    [Fact]
    public void McpWordRoutesToTheStdioServer()
    {
        Assert.Equal(ReaderRoute.Mcp, Program.Route(["mcp"]));
    }

    /// <summary>Every other first word is a CLI command — the transport must not swallow one.</summary>
    [Fact]
    public void AnyOtherFirstWordRoutesToTheCli()
    {
        Assert.Equal(ReaderRoute.Cli, Program.Route(["list_rooms"]));
    }

    /// <summary>
    /// And an empty command line goes to the CLI too, which answers it with a message and a
    /// non-zero code — a bare <c>rocket-reader</c> hanging as an MCP server on a human's console
    /// would look like a freeze.
    /// </summary>
    [Fact]
    public void NoArgumentsRouteToTheCliSoItCanExplainItself()
    {
        Assert.Equal(ReaderRoute.Cli, Program.Route([]));
    }

    /// <summary>
    /// What the SDK server would show a client, read back from the options the transport is
    /// built with — the registration itself, without a process or a pipe.
    /// </summary>
    private static IReadOnlyList<AnnouncedTool> Announced(McpSurface surface) =>
        McpStdioServer.Options(surface).ToolCollection!
            .Select(tool => JsonSerializer.SerializeToElement(tool.ProtocolTool))
            .Select(tool => new AnnouncedTool(
                tool.GetProperty("name").GetString()!,
                tool.GetProperty("description").GetString()!,
                tool.GetProperty("inputSchema")))
            .ToList();

    private sealed record AnnouncedTool(string Name, string Description, JsonElement InputSchema);

    private static McpSurface Surface()
    {
        var world = new TestWorld();

        return new McpSurface(world.Operations, world.Settings);
    }
}

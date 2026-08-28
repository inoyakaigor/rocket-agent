using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §11, «объявленное обязано работать» — the other direction of the same rule. A tool the
/// surface can serve and does not register is an operation the agent will never call: it is in
/// the §11 table, the core answers it, and the agent has no way of finding that out. Now that
/// <c>get_file</c> has a core behind it, it belongs in the list.
/// </summary>
public sealed class GetFileSurfaceTests
{
    private const string FileId = "f-7788";

    private const string FileName = "report.pdf";

    [Fact]
    public void GetFileIsRegisteredNowThatTheOperationHasACoreBehindIt()
    {
        using var world = new AttachmentWorld();

        Assert.Contains("get_file", world.Surface.Tools.Select(tool => tool.Name));
    }

    /// <summary>
    /// SPEC §11: <c>get_file(file_id)</c> takes exactly this one argument, and it is required —
    /// there is nothing to answer without it.
    /// </summary>
    [Fact]
    public void GetFileDeclaresTheFileIdItCannotWorkWithout()
    {
        using var world = new AttachmentWorld();

        var tool = Assert.Single(world.Surface.Tools, t => t.Name == "get_file");
        var argument = Assert.Single(tool.Arguments);

        Assert.Equal(("file_id", true), (argument.Name, argument.Required));
    }

    /// <summary>
    /// And the registration is honest: the tool answers as itself rather than refusing as
    /// something the surface does not know.
    /// </summary>
    [Fact]
    public async Task GetFileToolIsServedRatherThanRefusedAsUnregistered()
    {
        using var world = new AttachmentWorld();
        world.Registered(FileId, FileName);

        var result = await world.Surface.InvokeAsync("get_file", Arguments(FileId));

        Assert.DoesNotContain("not registered", result.ErrorMessage ?? string.Empty, StringComparison.Ordinal);
    }

    /// <summary>
    /// The answer carries the local path as a structure, the way this surface hands everything
    /// over (SPEC §11).
    /// </summary>
    [Fact]
    public async Task GetFileToolHandsTheLocalPathOver()
    {
        using var world = new AttachmentWorld();
        world.Registered(FileId, FileName);

        var result = await world.Surface.InvokeAsync("get_file", Arguments(FileId));

        Assert.Equal(world.PathOf(FileId, FileName), result.FilePath);
    }

    /// <summary>
    /// A refusal of the core arrives as a tool error in the words it refused with — never as an
    /// empty success, which an agent cannot tell from "the file is not there", and never as
    /// "this tool is not registered", which it cannot tell from a breakage (SPEC §11).
    /// </summary>
    [Fact]
    public async Task GetFileToolOnAnUnregisteredIdRefusesInTheWordsOfTheCore()
    {
        using var world = new AttachmentWorld();

        var result = await world.Surface.InvokeAsync("get_file", Arguments("f-nobody-registered"));

        Assert.Contains("f-nobody-registered", result.ErrorMessage ?? string.Empty, StringComparison.Ordinal);
    }

    private static Dictionary<string, string?> Arguments(string fileId) =>
        new() { ["file_id"] = fileId };
}

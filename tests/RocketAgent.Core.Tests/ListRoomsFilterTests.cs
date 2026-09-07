using RocketAgent.Core.Tests.Fakes;
using RocketAgent.Reader;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §11 — <c>list_rooms(query?, depth?, attention?, limit?)</c> narrows on the request side
/// instead of handing back everything. Measured: 195 rooms render into some 40000 characters
/// against an <c>output_max_chars</c> of 20000, so an unnarrowed list arrives cut — and the
/// three real callers («в какой комнате писал такой-то», triage over <c>depth='unset'</c>,
/// navigation by a human) each want a handful of rooms, never all of them. Every argument stays
/// optional and they narrow together, so the operation without arguments answers exactly as it
/// did before.
/// </summary>
public sealed class ListRoomsFilterTests
{
    private const string FrontendRoom = "room-crm-frontend";

    private const string StagingRoom = "room-env-staging";

    private const string PopovRoom = "room-a-popov";

    private const string ReleasesRoom = "room-releases";

    private const string AlertsRoom = "room-alerts";

    /// <summary>
    /// The slug is what an agent copies out of a link or off a previous answer, so a search that
    /// only looked at the display name would miss the very name the caller has in hand
    /// (SPEC §4, §11).
    /// </summary>
    [Fact]
    public void QueryMatchesTheSlugOfTheRoom()
    {
        var world = Workspace();

        var found = world.Operations.ListRooms(query: "env-staging");

        AssertNarrowed(world, found);
        Assert.Single(found, room => room.RoomId == StagingRoom);
    }

    /// <summary>
    /// And the display name, which is the only name the human knows (SPEC §4, §12.18): "в какой
    /// комнате писал Попов" is asked with the name off the message signature, not with the slug.
    /// </summary>
    [Fact]
    public void QueryMatchesTheDisplayNameOfTheRoom()
    {
        var world = Workspace();

        var found = world.Operations.ListRooms(query: "Андрей");

        AssertNarrowed(world, found);
        Assert.Single(found, room => room.RoomId == PopovRoom);
    }

    /// <summary>
    /// Case is not part of the question (SPEC §11). An agent types the name the way it read it
    /// in a message, and a room named in one case would then be invisible to a search in another
    /// — which reads back as "there is no such room" and stops the search there.
    /// </summary>
    [Fact]
    public void QueryIgnoresTheCaseOfTheName()
    {
        var world = Workspace();

        var found = world.Operations.ListRooms(query: "CRM-FRONTEND");

        AssertNarrowed(world, found);
        Assert.Single(found, room => room.RoomId == FrontendRoom);
    }

    /// <summary>
    /// Including Cyrillic case, which is where an ASCII-only folding quietly stops working: this
    /// workspace names its rooms in Russian, so a filter that folded only Latin letters would be
    /// a filter that never matches anything a human typed here (SPEC §4, §11).
    /// </summary>
    [Fact]
    public void QueryFoldsTheCaseOfCyrillicNames()
    {
        var world = Workspace();

        var found = world.Operations.ListRooms(query: "андрей попов");

        AssertNarrowed(world, found);
        Assert.Single(found, room => room.RoomId == PopovRoom);
    }

    /// <summary>
    /// Triage is "which rooms are still <c>unset</c>" (SPEC §11), and that list shrinks with
    /// every pass — asking for it by hand out of the whole workspace is what the argument exists
    /// to remove.
    /// </summary>
    [Fact]
    public void DepthKeepsOnlyTheRoomsCarryingThatMark()
    {
        var world = Workspace();

        var found = world.Operations.ListRooms(depth: RoomDepth.Recent);

        AssertNarrowed(world, found);
        Assert.Single(found, room => room.RoomId == PopovRoom);
    }

    /// <summary>
    /// The same for the attention mark: it is an exact match on the column and not a ranking, so
    /// <c>digest</c> means the digest rooms and nothing adjacent to them (SPEC §4, §11).
    /// </summary>
    [Fact]
    public void AttentionKeepsOnlyTheRoomsCarryingThatMark()
    {
        var world = Workspace();

        var found = world.Operations.ListRooms(attention: RoomAttention.Digest);

        AssertNarrowed(world, found);
        Assert.Equal(
            new[] { AlertsRoom, StagingRoom },
            found.Select(room => room.RoomId).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// <c>limit</c> is the caller's own ceiling, below <c>output_max_chars</c> (SPEC §11): an
    /// agent that wants to look at a few rooms should not have to pay for the rendering of all
    /// of them and then read a truncation summary.
    /// </summary>
    [Fact]
    public void LimitCapsHowManyLinesComeBack()
    {
        var world = Workspace();

        var found = world.Operations.ListRooms(limit: 2);

        AssertNarrowed(world, found);
        Assert.Equal(2, found.Count);
    }

    /// <summary>
    /// The filters combine by "and" (SPEC §11). If they combined by "or" — or if the last one
    /// given simply won — a triage query would come back with rooms it did not ask about, and
    /// the agent would mark them triaged.
    /// </summary>
    [Fact]
    public void FiltersNarrowTogetherAndNotSeparately()
    {
        var world = Workspace();

        var byDepth = world.Operations.ListRooms(depth: RoomDepth.None);
        var byAttention = world.Operations.ListRooms(attention: RoomAttention.Mentions);
        var byBoth = world.Operations.ListRooms(depth: RoomDepth.None, attention: RoomAttention.Mentions);

        // Not vacuous: either filter alone leaves two rooms, so the intersection is a fact about
        // both of them being applied and not about one of them matching nothing.
        Assert.Equal(2, byDepth.Count);
        Assert.Equal(2, byAttention.Count);
        Assert.Single(byBoth, room => room.RoomId == ReleasesRoom);
    }

    /// <summary>
    /// SPEC §11: without arguments the operation behaves as it did before the filters existed.
    /// Everything already built on <c>list_rooms</c> — the triage skill, the CLI run by hand —
    /// calls it bare, and a default that quietly narrowed would hide rooms from all of them.
    /// </summary>
    [Fact]
    public void WithoutArgumentsEveryRoomOfTheCacheIsStillReturned()
    {
        var world = Workspace();

        Assert.Equal(
            new[] { AlertsRoom, PopovRoom, FrontendRoom, StagingRoom, ReleasesRoom }.Order(StringComparer.Ordinal),
            world.Operations.ListRooms().Select(room => room.RoomId).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// SPEC §11 gives the two surfaces one set of arguments, so the four filters are declared on
    /// the tool — an argument missing here is an argument the agent will never learn exists, and
    /// it will go on pulling the whole list.
    /// </summary>
    [Fact]
    public void TheMcpToolDeclaresTheFourFiltersOfTheSpec()
    {
        var surface = Mcp(Workspace());

        Assert.Equal(
            new[] { "attention", "depth", "limit", "query" },
            Tool(surface, "list_rooms").Arguments.Select(argument => argument.Name).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// And every one of them is optional (SPEC §11): a required filter would make the bare
    /// "show me the rooms" call impossible to express at all.
    /// </summary>
    [Fact]
    public void EveryFilterOfTheMcpToolIsOptional()
    {
        var surface = Mcp(Workspace());

        Assert.DoesNotContain(Tool(surface, "list_rooms").Arguments, argument => argument.Required);
    }

    /// <summary>
    /// A declared argument that the surface drops on the floor is worse than no argument: the
    /// agent reads the full list back as "these are the rooms that matched" (SPEC §11,
    /// «объявленное обязано работать»).
    /// </summary>
    [Fact]
    public async Task TheMcpSurfacePassesTheQueryToTheCore()
    {
        var world = Workspace();
        var surface = Mcp(world);

        var all = await surface.InvokeAsync("list_rooms", NoArguments);
        var found = await surface.InvokeAsync(
            "list_rooms",
            new Dictionary<string, string?> { ["query"] = "Андрей" });

        Assert.False(found.IsError);
        Assert.True(all.RoomList!.Count > found.RoomList!.Count, "the query narrowed nothing");
        Assert.Single(found.RoomList!, room => room.RoomId == PopovRoom);
    }

    /// <summary>
    /// <c>depth</c> arrives in the spelling the schema stores and the table renders —
    /// <c>recent</c> and not <c>Recent</c> (SPEC §4), so the value an agent reads out of one
    /// answer is the value it can filter the next one by.
    /// </summary>
    [Fact]
    public async Task TheMcpSurfacePassesTheDepthToTheCore()
    {
        var world = Workspace();
        var surface = Mcp(world);

        var all = await surface.InvokeAsync("list_rooms", NoArguments);
        var found = await surface.InvokeAsync(
            "list_rooms",
            new Dictionary<string, string?> { ["depth"] = "recent" });

        Assert.False(found.IsError);
        Assert.True(all.RoomList!.Count > found.RoomList!.Count, "the depth filter narrowed nothing");
        Assert.Single(found.RoomList!, room => room.RoomId == PopovRoom);
    }

    /// <summary>Same for <c>attention</c>, and in the same spelling (SPEC §4, §11).</summary>
    [Fact]
    public async Task TheMcpSurfacePassesTheAttentionToTheCore()
    {
        var world = Workspace();
        var surface = Mcp(world);

        var all = await surface.InvokeAsync("list_rooms", NoArguments);
        var found = await surface.InvokeAsync(
            "list_rooms",
            new Dictionary<string, string?> { ["attention"] = "digest" });

        Assert.False(found.IsError);
        Assert.True(all.RoomList!.Count > found.RoomList!.Count, "the attention filter narrowed nothing");
        Assert.Equal(
            new[] { AlertsRoom, StagingRoom },
            found.RoomList!.Select(room => room.RoomId).Order(StringComparer.Ordinal));
    }

    /// <summary>And <c>limit</c>, which arrives as a number like every other count (SPEC §11).</summary>
    [Fact]
    public async Task TheMcpSurfacePassesTheLimitToTheCore()
    {
        var world = Workspace();
        var surface = Mcp(world);

        var all = await surface.InvokeAsync("list_rooms", NoArguments);
        var found = await surface.InvokeAsync(
            "list_rooms",
            new Dictionary<string, string?> { ["limit"] = "2" });

        Assert.False(found.IsError);
        Assert.True(all.RoomList!.Count > found.RoomList!.Count, "the limit narrowed nothing");
        Assert.Equal(2, found.RoomList!.Count);
    }

    /// <summary>
    /// The CLI is the shape a human and Claude Code drive (SPEC §11), and it carries the same
    /// arguments — a filter accepted by one surface and ignored by the other makes the two into
    /// two interfaces, with the agent's instructions right for only one of them.
    /// </summary>
    [Fact]
    public async Task TheCliPassesTheQueryToTheCore()
    {
        var result = await Cli(Workspace()).RunAsync(["list_rooms", "--query", "Андрей"]);

        AssertPrinted(result);
        Assert.Contains(PopovRoom, result.Stdout, StringComparison.Ordinal);
        Assert.DoesNotContain(FrontendRoom, result.Stdout, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheCliPassesTheDepthToTheCore()
    {
        var result = await Cli(Workspace()).RunAsync(["list_rooms", "--depth", "recent"]);

        AssertPrinted(result);
        Assert.Contains(PopovRoom, result.Stdout, StringComparison.Ordinal);
        Assert.DoesNotContain(FrontendRoom, result.Stdout, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheCliPassesTheAttentionToTheCore()
    {
        var result = await Cli(Workspace()).RunAsync(["list_rooms", "--attention", "digest"]);

        AssertPrinted(result);
        Assert.Contains(StagingRoom, result.Stdout, StringComparison.Ordinal);
        Assert.Contains(AlertsRoom, result.Stdout, StringComparison.Ordinal);
        Assert.DoesNotContain(FrontendRoom, result.Stdout, StringComparison.Ordinal);
    }

    /// <summary>
    /// The table always opens with its header line, so the rows under it are the rooms — and
    /// there have to be exactly as many as were asked for (SPEC §11).
    /// </summary>
    [Fact]
    public async Task TheCliPassesTheLimitToTheCore()
    {
        var result = await Cli(Workspace()).RunAsync(["list_rooms", "--limit", "2"]);

        AssertPrinted(result);
        Assert.Equal(2, result.Stdout.Split('\n').Skip(1).Count(line => !line.StartsWith('#')));
    }

    /// <summary>
    /// A value outside the four marks is a refusal naming it, never a silently dropped filter
    /// (SPEC §4, §11). Dropping it answers "которые ещё не разобраны" with the whole workspace,
    /// and the agent has no way to see that its question was not the one that got answered — the
    /// same reason an unknown <c>status</c> refuses in <c>list_runs</c>.
    /// </summary>
    [Fact]
    public async Task TheCliRefusesADepthItCannotParseAndNamesTheValue()
    {
        var result = await Cli(Workspace()).RunAsync(["list_rooms", "--depth", "deep"]);

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("deep", result.Stderr, StringComparison.Ordinal);
        Assert.Equal(string.Empty, result.Stdout.Trim());
    }

    /// <summary>And the attention mark refuses the same way, for the same reason.</summary>
    [Fact]
    public async Task TheCliRefusesAnAttentionItCannotParseAndNamesTheValue()
    {
        var result = await Cli(Workspace()).RunAsync(["list_rooms", "--attention", "urgent"]);

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("urgent", result.Stderr, StringComparison.Ordinal);
        Assert.Equal(string.Empty, result.Stdout.Trim());
    }

    private static readonly IReadOnlyDictionary<string, string?> NoArguments =
        new Dictionary<string, string?>();

    /// <summary>
    /// A filter that matched nothing at all would satisfy any assertion about what is absent
    /// from the answer, so every filter test states outright that the unfiltered call holds more.
    /// </summary>
    private static void AssertNarrowed(TestWorld world, IReadOnlyList<RoomListEntry> found) =>
        Assert.True(
            world.Operations.ListRooms().Count > found.Count,
            $"the filter left {found.Count} rooms of {world.Operations.ListRooms().Count} — it narrowed nothing");

    /// <summary>
    /// The same guard for the CLI: an empty stdout with a zero code would pass every assertion
    /// about a room that must not be in the answer.
    /// </summary>
    private static void AssertPrinted(CliResult result)
    {
        Assert.Equal(0, result.ExitCode);
        Assert.NotEmpty(result.Stdout);
    }

    private static McpToolDescriptor Tool(McpSurface surface, string name) =>
        surface.Tools.SingleOrDefault(tool => tool.Name == name)
        ?? throw new InvalidOperationException($"the surface registers no '{name}' (SPEC §11)");

    private static McpSurface Mcp(TestWorld world) => new(world.Operations, world.Settings);

    private static CliSurface Cli(TestWorld world) => new(world.Operations, world.Settings);

    /// <summary>
    /// Five rooms of one workspace, spread over the marks and named the way this workspace names
    /// them — a slug in Latin, a display name in Russian, and a direct message signed with the
    /// counterpart's login.
    /// </summary>
    private static TestWorld Workspace()
    {
        var world = new TestWorld();

        Add(world, FrontendRoom, "crm-frontend", "CRM-Фронтенд", RoomDepth.Unset, RoomAttention.Mentions);
        Add(world, StagingRoom, "env-staging", "Стенды", RoomDepth.Full, RoomAttention.Digest);
        Add(world, PopovRoom, "a.popov", "Андрей Попов", RoomDepth.Recent, RoomAttention.Ignore);
        Add(world, ReleasesRoom, "releases", "Релизы", RoomDepth.None, RoomAttention.Mentions);
        Add(world, AlertsRoom, "alerts", "Алерты", RoomDepth.None, RoomAttention.Digest);

        return world;
    }

    private static void Add(
        TestWorld world,
        string id,
        string name,
        string fname,
        RoomDepth depth,
        RoomAttention attention) =>
        world.Rooms.Save(
            CacheRows.Room(id, depth: depth, attention: attention) with { Name = name, Fname = fname });
}

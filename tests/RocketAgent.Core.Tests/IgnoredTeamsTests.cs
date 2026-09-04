using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §3, §9 — teams whose mentions do not concern the user.
///
/// He is in six teams and is genuinely needed in some of them only. A mention of a team he
/// belongs to but is never wanted in is indistinguishable, today, from one addressed to him: the
/// mark is set, a toast goes up and an agent run is queued. Measured on the live cache, twelve
/// different teams appear as the sole ground of a mention, so this is not a hypothetical.
///
/// The list is written by name because a human writes it and a name is what he knows. The
/// matching still happens on <c>_id</c> — the name is resolved through <c>teams.list</c> first,
/// which is why a name that matches nothing has to be said out loud: a renamed team would
/// otherwise turn the list off silently and the mentions would come back with no explanation.
/// </summary>
public sealed class IgnoredTeamsTests
{
    private const string RoomId = "room-crm-frontend";

    private const string MineId = "66fd290720e97bbc2a5fba39";

    private const string BackendId = "66f2c08931b9350820a71b96";

    /// <summary>Without the list, a team mention counts — the behaviour everything else rests on.</summary>
    [Fact]
    public async Task ATeamMentionCountsWhenNothingIsIgnored()
    {
        var world = World();

        Assert.Equal(MentionsMeState.Personal, await State(world, BackendId));
    }

    [Fact]
    public async Task AMentionOfAnIgnoredTeamDoesNotCount()
    {
        var world = World(ignored: ["BIS"]);

        Assert.Equal(MentionsMeState.None, await State(world, BackendId));
    }

    /// <summary>
    /// And the teams left off the list keep working. A blacklist that quietly swallowed the rest
    /// would be worse than none: the mentions that matter are the ones nobody would notice
    /// missing until something was late.
    /// </summary>
    [Fact]
    public async Task AMentionOfATeamNotOnTheListStillCounts()
    {
        var world = World(ignored: ["BIS"]);

        Assert.Equal(MentionsMeState.Personal, await State(world, MineId));
    }

    /// <summary>
    /// Being named personally in the same message wins. The list says "this team does not
    /// concern me", not "this room does not" — and §9 already weighs the personal grounds first.
    /// </summary>
    [Fact]
    public async Task BeingNamedPersonallyBeatsAnIgnoredTeam()
    {
        var world = World(ignored: ["BIS"]);
        var message = await world.IncomingAsync(ServerJson.Message(
            "msg-1",
            RoomId,
            TestWorld.Now,
            mentions:
            [
                ServerJson.TeamMention(BackendId, "BIS"),
                ServerJson.PersonMention(TestWorld.MyUserId),
            ]));

        Assert.Equal(
            MentionsMeState.Personal,
            await world.Mentions.StateAsync(message, world.Rooms.Find(RoomId)!));
    }

    /// <summary>
    /// A name on the list that no team of his answers to is said out loud, once. Silence here is
    /// the failure mode of writing the list by name at all: a rename turns the entry into a
    /// no-op, mentions return, and nothing anywhere connects the two.
    /// </summary>
    [Fact]
    public async Task ANameMatchingNoTeamIsReported()
    {
        var world = World(ignored: ["Nonexistent"]);

        await State(world, MineId);

        Assert.Contains(
            world.Log.Messages,
            line => line.Contains("Nonexistent", StringComparison.Ordinal));
    }

    /// <summary>Once, and not once per message: an hourly list would become a line a minute.</summary>
    [Fact]
    public async Task TheReportIsNotRepeatedForEveryMessage()
    {
        var world = World(ignored: ["Nonexistent"]);

        await State(world, MineId);
        await State(world, MineId);

        Assert.Single(
            world.Log.Messages,
            line => line.Contains("Nonexistent", StringComparison.Ordinal));
    }

    private static TestWorld World(IReadOnlyList<string>? ignored = null)
    {
        var world = new TestWorld(
            new WatcherSettings { IgnoredTeams = ignored ?? [] });

        world.AddRoom(RoomId);
        world.Fake.TeamsList = ServerJson.TeamsList(
            ServerJson.Team(MineId, "66fd290720e97bbc2a5fba3f", "CRM"),
            ServerJson.Team(BackendId, "66f2c08931b9350820a71b97", "BIS"));

        return world;
    }

    private static async Task<MentionsMeState> State(TestWorld world, string teamId)
    {
        var message = await world.IncomingAsync(ServerJson.Message(
            "msg-" + teamId,
            RoomId,
            TestWorld.Now,
            mentions: [ServerJson.TeamMention(teamId, "любая")]));

        return await world.Mentions.StateAsync(message, world.Rooms.Find(RoomId)!);
    }
}

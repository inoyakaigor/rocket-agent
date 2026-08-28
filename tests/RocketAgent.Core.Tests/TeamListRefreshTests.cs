using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §5, §9 — the user's own teams come from <c>teams.list</c> and are re-read once an hour,
/// so that being added to a team starts to count by itself and being removed from one stops
/// counting by itself, without a restart. The clock is injected because the alternative is a
/// test that sleeps for an hour.
/// </summary>
public sealed class TeamListRefreshTests
{
    private const string ChannelId = "room-env-staging";

    /// <summary>Measured ids of team <c>CRM</c> (SPEC §12.21).</summary>
    private const string CrmTeamId = "66fd290720e97bbc2a5fba39";

    private const string CrmTeamRoomId = "66fd290720e97bbc2a5fba3f";

    /// <summary>
    /// <c>count=0</c> hands back every team in one answer, and the endpoint is the one SPEC §5
    /// allows for this — nothing else in the allowlist knows about teams (SPEC §12.21).
    /// </summary>
    [Fact]
    public async Task TeamsAreReadFromTeamsListWithCountZero()
    {
        var world = new TestWorld();

        await world.Teams.CurrentAsync();

        Assert.Equal("0", Assert.Single(world.Handler.To(RocketEndpoints.TeamsList)).Query("count"));
    }

    /// <summary>
    /// Once an hour and no oftener (SPEC §5, §9): a list that changes a few times a year must not
    /// cost a request every tick.
    /// </summary>
    [Fact]
    public async Task TeamListIsNotReadASecondTimeInsideTheHour()
    {
        var world = new TestWorld();

        await world.Teams.CurrentAsync();
        world.Clock.Advance(MyTeams.RefreshPeriod - TimeSpan.FromMinutes(1));
        await world.Teams.CurrentAsync();

        Assert.Single(world.Handler.To(RocketEndpoints.TeamsList));
    }

    /// <summary>
    /// Being added to a team starts to count after the hourly re-read and inside the running
    /// process — the whole reason the list is re-read at all (SPEC §9). Both halves are asserted
    /// because the fact under test is the change: an implementation that answers
    /// <c>Personal</c> from the start, or never, satisfies one half each.
    /// </summary>
    [Fact]
    public async Task TeamJoinedStartsCountingAfterTheHourlyRefreshWithoutARestart()
    {
        var world = new TestWorld();
        var room = world.AddRoom(ChannelId, RoomKind.Channel);
        var message = await world.IncomingAsync(ServerJson.Message(
            "msg-team-mention",
            ChannelId,
            TestWorld.Now.AddMinutes(-1),
            mentions: [ServerJson.TeamMention(CrmTeamId, "CRM")]));

        Assert.Equal(MentionsMeState.None, await world.Mentions.StateAsync(message, room));

        world.Fake.TeamsList = ServerJson.TeamsList(ServerJson.Team(CrmTeamId, CrmTeamRoomId, "CRM"));
        world.Clock.Advance(MyTeams.RefreshPeriod);

        Assert.Equal(MentionsMeState.Personal, await world.Mentions.StateAsync(message, room));
    }

    /// <summary>
    /// And being removed from a team stops counting the same way (SPEC §9) — otherwise a team the
    /// user left would keep waking him up until the next restart.
    /// </summary>
    [Fact]
    public async Task TeamLeftStopsCountingAfterTheHourlyRefreshWithoutARestart()
    {
        var world = new TestWorld();
        var room = world.AddRoom(ChannelId, RoomKind.Channel);
        world.Fake.TeamsList = ServerJson.TeamsList(ServerJson.Team(CrmTeamId, CrmTeamRoomId, "CRM"));
        var message = await world.IncomingAsync(ServerJson.Message(
            "msg-team-mention",
            ChannelId,
            TestWorld.Now.AddMinutes(-1),
            mentions: [ServerJson.TeamMention(CrmTeamId, "CRM")]));

        Assert.Equal(MentionsMeState.Personal, await world.Mentions.StateAsync(message, room));

        world.Fake.TeamsList = ServerJson.TeamsList();
        world.Clock.Advance(MyTeams.RefreshPeriod);

        Assert.Equal(MentionsMeState.None, await world.Mentions.StateAsync(message, room));
    }
}

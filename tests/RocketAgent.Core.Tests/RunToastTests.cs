using RocketAgent.Core.Tests.Fakes;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §10 — which finished run raises a toast. The table of §10 answers it mode by mode:
/// <c>execute</c>, <c>ask</c> and <c>notify</c> raise one, <c>digest</c> does not, and neither
/// does the summary run itself. An unrecognised category waits for the human, so it raises one
/// too.
///
/// The line the summary does not cross is the point of the whole marking: a digest is read when
/// the human comes to read it (<c>list_runs</c>, §11), and a toast per summary would put the
/// noise back that the second axis of §4 exists to keep out.
/// </summary>
public sealed class RunToastTests
{
    private const string ChannelId = "room-crm-frontend";

    private const string Display = "CRM Фронтенд";

    private const string SubjectId = "msg-queued";

    /// <summary>SPEC §10: <c>execute</c> works on its own and says so when it is done.</summary>
    [Fact]
    public async Task FinishedExecuteRunRaisesAToast()
    {
        var world = await RunWithCategoryAsync("action");

        Assert.Single(world.Notifications.Posted);
    }

    /// <summary>
    /// SPEC §10: <c>ask</c> ends <c>waiting_user</c>, and a run waiting for a human that never
    /// told him is a run that waits forever.
    /// </summary>
    [Fact]
    public async Task RunWaitingForTheUserRaisesAToast()
    {
        var world = await RunWithCategoryAsync("question");

        Assert.Single(world.Notifications.Posted);
    }

    /// <summary>SPEC §10: <c>notify</c> starts no executor and exists for the toast alone.</summary>
    [Fact]
    public async Task NotifyRunRaisesAToast()
    {
        var world = await RunWithCategoryAsync("notice");

        Assert.Single(world.Notifications.Posted);
    }

    /// <summary>
    /// SPEC §10: a category outside <c>settings.ini</c> ends <c>waiting_user</c> with the
    /// classifier's explanation — the human has to decide, so the human has to be told.
    /// </summary>
    [Fact]
    public async Task UnrecognisedCategoryRaisesAToast()
    {
        var world = await RunWithCategoryAsync("нечто-новое");

        Assert.Single(world.Notifications.Posted);
    }

    /// <summary>SPEC §10: the one mode of the four with no toast.</summary>
    [Fact]
    public async Task RunOfADigestCategoryRaisesNoToast()
    {
        var world = await RunWithCategoryAsync("digest");

        Assert.Empty(world.Notifications.Posted);
    }

    /// <summary>
    /// And the summary run itself raises none either, whatever category comes back: it is a
    /// report of what happened, read through <c>list_runs(category='digest')</c> when the human
    /// comes for it (SPEC §10, §11).
    /// </summary>
    [Fact]
    public async Task SummaryRunRaisesNoToast()
    {
        var world = new TestWorld();
        world.AddRoom(ChannelId, RoomKind.Channel, attention: RoomAttention.Digest);
        world.Messages.Upsert(
            CacheRows.Message("msg-1", roomId: ChannelId, ts: TestWorld.Now.AddMinutes(-10)));

        await world.Agents.RunDigestsAsync();

        Assert.Empty(world.Notifications.Posted);
    }

    /// <summary>
    /// One personal run carried through both steps of SPEC §10, with the classifier naming the
    /// given category.
    /// </summary>
    private static async Task<TestWorld> RunWithCategoryAsync(string category)
    {
        var world = new TestWorld();
        var room = world.AddRoom(ChannelId, RoomKind.Channel);
        world.Rooms.Save(room with { Fname = Display });

        var message = await world.IncomingAsync(ServerJson.Message(
            SubjectId,
            ChannelId,
            TestWorld.Now.AddMinutes(-1),
            mentions: [ServerJson.PersonMention(TestWorld.MyUserId)]));

        var row = await world.Mentions.UpsertAsync(message, world.Rooms.Get(ChannelId));
        world.Agent.Verdict = new ClassifierVerdict { Category = category, Reason = "потому что" };

        await world.Agents.RunAsync(world.Agents.Enqueue(row)!);
        return world;
    }
}

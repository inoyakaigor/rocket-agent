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

    /// <summary>
    /// SPEC §2: the three endings of a run are three different titles. Urgency is the one thing
    /// the reader takes off a toast before he has read a word of the report, and the title is
    /// the only line that carries it.
    /// </summary>
    [Fact]
    public async Task ToastOfAFinishedExecuteRunSaysTheAgentDidTheWork()
    {
        var world = await RunWithCategoryAsync("action");

        Assert.Equal(NotificationKind.AgentDone, world.Notifications.Posted.Single().Kind);
        Assert.Equal("Агент выполнил", world.Notifications.Posted.Single().Title);
    }

    /// <summary>
    /// SPEC §10: <c>notify</c> runs no executor at all, so its toast says so and does not borrow
    /// the title of the run that did the work (docs/bugs/30).
    ///
    /// This test used to assert the opposite, on the argument that the difference is one the
    /// reader cannot act on. Measured and wrong: four toasts in one day said «Агент выполнил»
    /// over four <c>notice/notify</c> runs where nothing was carried out — and since
    /// docs/bugs/22 left <c>execute</c> out of the default, every one of them is this case.
    /// </summary>
    [Fact]
    public async Task ToastOfANotifyRunDoesNotClaimWorkThatWasNotDone()
    {
        var world = await RunWithCategoryAsync("notice");

        Assert.Equal(NotificationKind.AgentNoticed, world.Notifications.Posted.Single().Kind);
        Assert.Equal("К сведению", world.Notifications.Posted.Single().Title);
    }

    /// <summary>
    /// And the two are told apart by the mode and not by the status: both end <c>done</c>, which
    /// is exactly why the status alone was not enough to pick a title.
    /// </summary>
    [Fact]
    public async Task TheTwoFinishedKindsAreTheTwoModesAndNotTwoStatuses()
    {
        var executed = await RunWithCategoryAsync("action");
        var noticed = await RunWithCategoryAsync("notice");

        Assert.Equal(RunStatus.Done, executed.Runs.All().Single().Status);
        Assert.Equal(RunStatus.Done, noticed.Runs.All().Single().Status);
        Assert.NotEqual(
            executed.Notifications.Posted.Single().Kind,
            noticed.Notifications.Posted.Single().Kind);
    }

    /// <inheritdoc cref="ToastOfAFinishedExecuteRunSaysTheAgentDidTheWork"/>
    [Fact]
    public async Task ToastOfARunWaitingForTheUserAsksForHisDecision()
    {
        var world = await RunWithCategoryAsync("question");

        Assert.Equal(NotificationKind.AgentWaitingUser, world.Notifications.Posted.Single().Kind);
        Assert.Equal("Нужно ваше решение", world.Notifications.Posted.Single().Title);
    }

    /// <summary>
    /// An unrecognised category ends <c>waiting_user</c> (SPEC §10) and is titled by that ending
    /// and not by its cause: what the human has to do about it is the same, and the reason is in
    /// the report under the title.
    /// </summary>
    [Fact]
    public async Task ToastOfAnUnrecognisedCategoryAlsoAsksForADecision()
    {
        var world = await RunWithCategoryAsync("нечто-новое");

        Assert.Equal("Нужно ваше решение", world.Notifications.Posted.Single().Title);
    }

    /// <summary>
    /// SPEC §10: a step that threw is <c>failed</c>, and the toast has to say so. A failure
    /// wearing the title of a finished run is the one mistake here that costs something — the
    /// human reads "Агент выполнил" and stops looking.
    /// </summary>
    [Fact]
    public async Task ToastOfAFailedRunSaysTheAgentCouldNotDoIt()
    {
        var world = await RunWithCategoryAsync(
            "action",
            new InvalidOperationException("claude: command not found"));

        Assert.Equal(NotificationKind.AgentFailed, world.Notifications.Posted.Single().Kind);
        Assert.Equal("Агент не справился", world.Notifications.Posted.Single().Title);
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
    /// <param name="executorFailure">
    /// What step 2 throws, for the run that has to end <c>failed</c>. Thrown by the executor and
    /// not by the classifier so that the run reaches its ending the long way, through a category
    /// that does start one.
    /// </param>
    private static async Task<TestWorld> RunWithCategoryAsync(string category, Exception? executorFailure = null)
    {
        var world = new TestWorld();
        world.Agent.ExecutorFailure = executorFailure;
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

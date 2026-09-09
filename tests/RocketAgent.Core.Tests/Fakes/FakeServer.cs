namespace RocketAgent.Core.Tests.Fakes;

/// <summary>Routes a recorded request to a canned response body.</summary>
internal sealed class FakeServer
{
    private readonly Dictionary<string, int> _historyCalls = new(StringComparer.Ordinal);

    /// <summary>Body for <c>rooms.get</c>. Empty update list by default.</summary>
    public string RoomsGet { get; set; } = ServerJson.RoomsGet();

    /// <summary>
    /// Body for <c>subscriptions.get</c>. No subscriptions by default, so a room keeps whatever
    /// name <c>rooms.get</c> gave it until a test says otherwise (SPEC §4).
    /// </summary>
    public string Subscriptions { get; set; } = ServerJson.Subscriptions();

    /// <summary>
    /// Body for <c>teams.list</c>. No teams by default, so a team mention counts for nothing
    /// until a test says otherwise. Settable rather than fixed: being added to a team and being
    /// removed from one both have to show up between two hourly reads (SPEC §9).
    /// </summary>
    public string TeamsList { get; set; } = ServerJson.TeamsList();

    /// <summary>Body for the <c>type=UPDATED</c> chain. Exhausted by default.</summary>
    public string Updated { get; set; } = ServerJson.SyncPage();

    /// <summary>Body for the <c>type=DELETED</c> chain. Exhausted by default.</summary>
    public string Deleted { get; set; } = ServerJson.SyncPage();

    /// <summary>
    /// Body for <c>*.history</c>, given the room and how many pages that room has already
    /// been served in this test (0 for the first). Empty page by default.
    /// </summary>
    public Func<string, int, string> History { get; set; } = (_, _) => ServerJson.HistoryPage();

    /// <summary>
    /// Body for <c>chat.getMessage</c>, given the requested <c>msgId</c>. Throws by default: a
    /// test that has not said what this endpoint answers must not silently get an empty message
    /// (SPEC §7).
    /// </summary>
    public Func<string, string> GetMessage { get; set; } =
        msgId => throw new InvalidOperationException($"no chat.getMessage body for '{msgId}'");

    /// <summary>
    /// Body of <c>/file-upload/&lt;fileId&gt;/&lt;name&gt;</c>, given the file id (SPEC §8, §12.6).
    /// Text rather than bytes: what a test checks is which file landed where, and a readable
    /// body naming its own id is the cheapest way to tell two of them apart.
    /// </summary>
    public Func<string, string> FileContent { get; set; } = fileId => $"содержимое {fileId}";

    /// <summary>
    /// What <c>/avatar/…</c> answers with. Measured live: the same workspace serves png for one
    /// person and jpeg for another, so the type is settable and the extension on disk follows it.
    /// </summary>
    public string AvatarContentType { get; set; } = "image/png";

    /// <summary>
    /// Unsuccessful answers and transport failures, consulted before the canned bodies above.
    /// Returning <c>null</c> means "this request goes through as usual".
    /// </summary>
    public Func<RecordedRequest, FakeReply?> Failure { get; set; } = _ => null;

    /// <summary>The single entry point the handler uses: a failure if one matches, else the body.</summary>
    public FakeReply Reply(RecordedRequest request) =>
        Failure(request)
        ?? (request.Path.StartsWith(RocketEndpoints.AvatarPrefix, StringComparison.Ordinal)
            ? FakeReply.Ok(Respond(request)) with { ContentType = AvatarContentType }
            : FakeReply.Ok(Respond(request)));

    /// <summary>Fails every request that names this room, and leaves the other rooms alone.</summary>
    public void FailRoom(string roomId, FakeReply reply) =>
        Failure = request => request.Query("roomId") == roomId ? reply : null;

    public string Respond(RecordedRequest request)
    {
        if (request.Path == RocketEndpoints.RoomsGet)
        {
            return RoomsGet;
        }

        if (request.Path == RocketEndpoints.TeamsList)
        {
            return TeamsList;
        }

        if (request.Path == RocketEndpoints.SubscriptionsGet)
        {
            return Subscriptions;
        }

        if (request.Path == RocketEndpoints.GetMessage)
        {
            return GetMessage(request.Query("msgId") ?? string.Empty);
        }

        if (request.Path == RocketEndpoints.SyncMessages)
        {
            return request.Query("type") == "DELETED" ? Deleted : Updated;
        }

        if (request.Path.StartsWith(RocketEndpoints.AvatarPrefix, StringComparison.Ordinal))
        {
            return "картинка " + request.Path;
        }

        if (request.Path.StartsWith(RocketEndpoints.FileUploadPrefix, StringComparison.Ordinal))
        {
            // SPEC §8, §12.6: the attachment path is the one request that leaves /api/v1, and the
            // id is its first segment.
            return FileContent(request.Path[RocketEndpoints.FileUploadPrefix.Length..].Split('/')[0]);
        }

        if (request.Path is RocketEndpoints.ChannelsHistory
            or RocketEndpoints.GroupsHistory
            or RocketEndpoints.ImHistory)
        {
            var roomId = request.Query("roomId") ?? string.Empty;
            var served = _historyCalls.TryGetValue(roomId, out var n) ? n : 0;
            _historyCalls[roomId] = served + 1;
            return History(roomId, served);
        }

        throw new InvalidOperationException($"fake server has no route for {request}");
    }
}

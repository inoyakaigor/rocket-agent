namespace RocketAgent.Core;

/// <summary>
/// Everything the client is allowed to ask the server for (SPEC §5). Only GET,
/// only allowlisted endpoints.
/// </summary>
public interface IRocketServer
{
    /// <summary>
    /// The account whose token goes out on every request — the <c>user_id</c> SPEC §5 names as
    /// the reason <c>/me</c> is in the allowlist at all, and the value the <c>mentions_me</c>
    /// mark is decided against (SPEC §9). It sits here because the mark is computed by the
    /// upsert (SPEC §6), and the writers of the cache hold the client and not the credentials.
    /// </summary>
    string UserId { get; }

    /// <summary>
    /// Where that account lives — the <c>[server] url</c> of SPEC §3, and the only thing needed
    /// to turn a cached message into an address a person can open (docs/bugs/35).
    ///
    /// It sits here for the reason <see cref="UserId"/> does: the readers and writers of the
    /// cache hold the client and not the credentials, and a link composed anywhere else would be
    /// composed twice, once per surface of SPEC §11.
    /// </summary>
    Uri BaseUrl { get; }

    /// <summary>
    /// <c>GET /api/v1/rooms.get?updatedSince=</c> — watcher only (SPEC §5, §9). Both arrays of
    /// the answer are returned: what changed and what is gone, because the second one is the
    /// only signal that a room disappeared (SPEC §4). Elements with an unknown <c>t</c> come
    /// back as-is; skipping them is the caller's job.
    /// </summary>
    Task<RoomsDelta> GetRoomsAsync(
        DateTimeOffset? updatedSince,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// <c>GET /api/v1/teams.list?count=0</c> — the user's own teams, needed for mentions of the
    /// <c>@CRM</c> kind (SPEC §5). <c>count=0</c> hands back every team in one answer and the
    /// endpoint asks for no rights beyond the token (SPEC §12.21). Read once an hour, see
    /// <see cref="MyTeams"/>.
    /// </summary>
    Task<IReadOnlyList<TeamRef>> GetTeamsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// <c>GET /api/v1/subscriptions.get?updatedSince=</c> — the two names of every room
    /// (SPEC §5). A delta of the same shape as <c>rooms.get</c>; only <c>update[]</c> is read,
    /// because a room that is gone is already told to us by <c>rooms.get</c>'s <c>remove[]</c>
    /// and a second source for that fact could only disagree with the first.
    /// </summary>
    Task<IReadOnlyList<SubscriptionInfo>> GetSubscriptionsAsync(
        DateTimeOffset? updatedSince,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// One page of the backwards walk (SPEC §6). Sends
    /// <c>latest</c> (omitted when <paramref name="latest"/> is <c>null</c>), <c>count</c>
    /// and <c>showThreadMessages=true</c> against the history endpoint of the room kind.
    /// </summary>
    Task<HistoryPage> GetHistoryAsync(
        string roomId,
        RoomKind kind,
        DateTimeOffset? latest,
        int count,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// <c>GET /api/v1/chat.getMessage?msgId=</c> — the last step of resolving a link (SPEC §7).
    /// It does not walk around access: a room we are not in and a made-up id both answer 400,
    /// which arrives as <see cref="RocketRequestFailed"/> and separates neither case.
    /// </summary>
    Task<ServerMessage> GetMessageAsync(
        string messageId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// One page of a delta chain: <c>GET /api/v1/chat.syncMessages?roomId=&amp;next=&amp;type=&amp;count=</c>.
    /// Cursor mode only — <c>lastUpdate</c> is never used (SPEC §5, §6).
    /// </summary>
    Task<SyncPage> SyncMessagesAsync(
        string roomId,
        SyncChain chain,
        long nextMs,
        int count,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The bytes of one attachment: <c>GET /file-upload/&lt;fileId&gt;/&lt;name&gt;</c> from the root of
    /// the server, the name URL-encoded (SPEC §8, §12.6). The one request of the client that
    /// leaves <c>/api/v1</c>, and it goes out with the same authorisation as everything else —
    /// <c>X-Auth-Token</c> + <c>X-User-Id</c>, no cookie and no session of its own.
    ///
    /// A stream rather than an array, because the caller writes it to disk and SPEC §8 lets it
    /// claim the file only once that write has finished: a failure part-way through must be able
    /// to leave neither half a file on disk nor a <c>local_path</c> in the database.
    /// </summary>
    Task<Stream> DownloadFileAsync(
        string fileId,
        string fileName,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// <c>GET /avatar/&lt;key&gt;</c> — the picture of a person (<c>&lt;username&gt;</c>) or of a
    /// room (<c>room/&lt;rid&gt;</c>), with the content type the server chose (SPEC §2, §5).
    /// Bytes and not a stream: an avatar is tens of kilobytes and is written in one go, unlike an
    /// attachment of unknown size.
    /// </summary>
    Task<(byte[] Bytes, string? ContentType)> DownloadAvatarAsync(
        string key,
        CancellationToken cancellationToken = default);
}

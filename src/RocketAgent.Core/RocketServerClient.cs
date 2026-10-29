using System.Globalization;
using System.Net.Http;
using System.Text.Json;

namespace RocketAgent.Core;

/// <summary>
/// The one place that builds outgoing requests. Sets <c>X-Auth-Token</c> +
/// <c>X-User-Id</c> and the browser <c>User-Agent</c> on every request, sends no cookies
/// and never logs a header (SPEC §2, §5). The user agent is deliberately a Chrome string,
/// identical on both binaries; it buys no anonymity, since the auth headers identify the
/// account on every call.
/// </summary>
public sealed class RocketServerClient : IRocketServer
{
    /// <summary>SPEC §5: the browser string, the same one on both binaries.</summary>
    public const string UserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) " +
        "Chrome/151.0.0.0 Safari/537.36";

    private readonly HttpClient _http;
    private readonly ServerCredentials _credentials;
    private readonly ILogSink _log;

    public RocketServerClient(HttpClient http, ServerCredentials credentials, ILogSink log)
    {
        _http = http;
        _credentials = credentials;
        _log = log;
    }

    public async Task<RoomsDelta> GetRoomsAsync(
        DateTimeOffset? updatedSince,
        CancellationToken cancellationToken = default)
    {
        var query = BuildQuery(("updatedSince", updatedSince is null ? null : RocketTime.ToIso(updatedSince.Value)));

        var (body, status) = await SendAsync(RocketEndpoints.RoomsGet, query, roomId: null, cancellationToken);
        using (body)
        {
            var update = body.RootElement.GetProperty("update")
                .EnumerateArray()
                .Select(ReadRoomInfo)
                .ToList();

            // SPEC §4: the answer is read whole. remove[] is where "the room disappeared" comes
            // from, and that is the one fact that lets accessible go back to one.
            var removed = ReadRemovedIds(body.RootElement);

            LogRequest(RocketEndpoints.RoomsGet, roomId: null, status, update.Count + removed.Count);
            return new RoomsDelta { Update = update, Removed = removed };
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<SubscriptionInfo>> GetSubscriptionsAsync(
        DateTimeOffset? updatedSince,
        CancellationToken cancellationToken = default)
    {
        var query = BuildQuery(("updatedSince", updatedSince is null ? null : RocketTime.ToIso(updatedSince.Value)));

        var (body, status) = await SendAsync(
            RocketEndpoints.SubscriptionsGet, query, roomId: null, cancellationToken);

        using (body)
        {
            var update = body.RootElement.GetProperty("update")
                .EnumerateArray()
                .Select(ReadSubscription)
                .ToList();

            LogRequest(RocketEndpoints.SubscriptionsGet, roomId: null, status, update.Count);
            return update;
        }
    }

    /// <inheritdoc />
    public string UserId => _credentials.UserId;

    /// <inheritdoc />
    public Uri BaseUrl => _credentials.BaseUrl;

    /// <inheritdoc />
    public async Task<IReadOnlyList<TeamRef>> GetTeamsAsync(CancellationToken cancellationToken = default)
    {
        // SPEC §5, §12.21: count=0 means "every team in one answer". The endpoint needs no
        // rights beyond the token.
        var query = BuildQuery(("count", RocketLimits.TeamsListCount.ToString(CultureInfo.InvariantCulture)));

        var (body, status) = await SendAsync(RocketEndpoints.TeamsList, query, roomId: null, cancellationToken);
        using (body)
        {
            var teams = body.RootElement.GetProperty("teams")
                .EnumerateArray()
                .Select(ReadTeam)
                .ToList();

            LogRequest(RocketEndpoints.TeamsList, roomId: null, status, teams.Count);
            return teams;
        }
    }

    public async Task<HistoryPage> GetHistoryAsync(
        string roomId,
        RoomKind kind,
        DateTimeOffset? latest,
        int count,
        CancellationToken cancellationToken = default)
    {
        var path = RocketEndpoints.HistoryFor(kind);
        var query = BuildQuery(
            ("roomId", roomId),

            // SPEC §6: a room whose synced_from is still empty simply does not send the
            // parameter — the server then hands back the newest messages.
            // SPEC §5, §12.1: an ISO-8601 string, never epoch milliseconds, which the server
            // would accept with 200 and silently ignore.
            ("latest", latest is null ? null : RocketTime.ToIso(latest.Value)),
            ("count", count.ToString(CultureInfo.InvariantCulture)),

            // SPEC §5, §12.4: without it thread replies fall out of history, and requests
            // live in threads — 55% of a live working group's messages.
            ("showThreadMessages", "true"));

        var (body, status) = await SendAsync(path, query, roomId, cancellationToken);
        using (body)
        {
            var messages = body.RootElement.GetProperty("messages")
                .EnumerateArray()
                .Select(ReadMessage)
                .ToList();

            LogRequest(path, roomId, status, messages.Count);
            return new HistoryPage { Messages = messages };
        }
    }

    /// <inheritdoc />
    public async Task<ServerMessage> GetMessageAsync(
        string messageId,
        CancellationToken cancellationToken = default)
    {
        var query = BuildQuery(("msgId", messageId));

        // The room is unknown until the answer arrives, so the request line carries none: this
        // endpoint is asked precisely about a message whose room we may not be in (SPEC §7).
        var (body, status) = await SendAsync(RocketEndpoints.GetMessage, query, roomId: null, cancellationToken);
        using (body)
        {
            var message = ReadMessage(body.RootElement.GetProperty("message"));

            LogRequest(RocketEndpoints.GetMessage, message.RoomId, status, records: 1);
            return message;
        }
    }

    public async Task<SyncPage> SyncMessagesAsync(
        string roomId,
        SyncChain chain,
        long nextMs,
        int count,
        CancellationToken cancellationToken = default)
    {
        var query = BuildQuery(
            ("roomId", roomId),
            ("type", chain == SyncChain.Updated ? "UPDATED" : "DELETED"),

            // SPEC §5, §6: cursor mode only. lastUpdate is never sent — there the server drops
            // count and answers with the whole room (§12.12).
            ("next", nextMs.ToString(CultureInfo.InvariantCulture)),
            ("count", count.ToString(CultureInfo.InvariantCulture)));

        var (body, status) = await SendAsync(RocketEndpoints.SyncMessages, query, roomId, cancellationToken);
        using (body)
        {
            var result = body.RootElement.GetProperty("result");
            var updated = result.GetProperty("updated").EnumerateArray().Select(ReadMessage).ToList();
            var deleted = result.GetProperty("deleted").EnumerateArray().Select(ReadDeleted).ToList();
            var cursor = result.GetProperty("cursor");

            LogRequest(RocketEndpoints.SyncMessages, roomId, status, updated.Count + deleted.Count);

            return new SyncPage
            {
                Updated = updated,
                Deleted = deleted,
                NextMs = ReadCursorMs(cursor, "next"),
                PreviousMs = ReadCursorMs(cursor, "previous"),
            };
        }
    }

    /// <inheritdoc />
    /// <inheritdoc />
    public async Task<(byte[] Bytes, string? ContentType)> DownloadAvatarAsync(
        string key,
        CancellationToken cancellationToken = default)
    {
        // Each segment escaped as data, so the slash of a room key adds a segment on purpose and
        // a username can never add one by accident.
        var path = RocketEndpoints.AvatarPrefix
            + string.Join("/", key.Split('/').Select(Uri.EscapeDataString));

        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(_credentials.BaseUrl, path));
        request.Headers.Add("X-Auth-Token", _credentials.Token);
        request.Headers.Add("X-User-Id", _credentials.UserId);
        request.Headers.Add("User-Agent", UserAgent);

        using var response = await _http.SendAsync(request, cancellationToken);
        LogRequest(path, roomId: null, (int)response.StatusCode, records: 1);

        if (!response.IsSuccessStatusCode)
        {
            // Measured: an unknown username answers 500, not 404 — so this is the ordinary path
            // for a deleted account and not an exceptional one (SPEC §5).
            throw new RocketRequestFailed((int)response.StatusCode);
        }

        return (
            await response.Content.ReadAsByteArrayAsync(cancellationToken),
            response.Content.Headers.ContentType?.MediaType);
    }

    public async Task<Stream> DownloadFileAsync(
        string fileId,
        string fileName,
        CancellationToken cancellationToken = default)
    {
        // SPEC §8, §12.6: the path is off the root of the server and not under /api/v1 — the one
        // request of the client that leaves the API prefix. Both segments are escaped as data, so
        // a slash inside a file name cannot add a segment of its own to the path.
        var path = RocketEndpoints.FileUploadPrefix
            + Uri.EscapeDataString(fileId)
            + "/"
            + Uri.EscapeDataString(fileName);

        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(_credentials.BaseUrl, path));
        request.Headers.Add("X-Auth-Token", _credentials.Token);
        request.Headers.Add("X-User-Id", _credentials.UserId);
        request.Headers.Add("User-Agent", UserAgent);

        // SPEC §8: headers first, so a refusal is met before a single byte of a body we are not
        // going to keep is pulled down.
        var response = await _http.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);

        var status = (int)response.StatusCode;

        // SPEC §2: a failed request is still a request, so it still gets its line.
        LogRequest(path, roomId: null, status, records: response.IsSuccessStatusCode ? 1 : 0);

        if (!response.IsSuccessStatusCode)
        {
            using (response)
            {
                var body = await response.Content.ReadAsStringAsync(cancellationToken);

                throw new RocketRequestFailed(
                    status,
                    ReadErrorType(body),
                    ReadRetryAfter(response),
                    ReadRateLimitReset(response));
            }
        }

        // The response is deliberately not disposed on the way out: disposing it disposes the
        // very content stream handed back here, and SPEC §8 has the caller write those bytes to
        // disk itself. Closing the returned stream closes the content with it.
        return await response.Content.ReadAsStreamAsync(cancellationToken);
    }

    private static string BuildQuery(params (string Name, string? Value)[] parameters)
    {
        var pairs = parameters
            .Where(p => p.Value is not null)
            .Select(p => $"{p.Name}={Uri.EscapeDataString(p.Value!)}")
            .ToList();

        return pairs.Count == 0 ? string.Empty : "?" + string.Join("&", pairs);
    }

    /// <summary>
    /// SPEC §4: <c>rid</c> and not <c>_id</c> — the subscription has an id of its own, and the
    /// room it points at is the only thing we want out of it.
    /// </summary>
    private static SubscriptionInfo ReadSubscription(JsonElement element) => new()
    {
        RoomId = element.GetProperty("rid").GetString()!,
        Name = ReadString(element, "name"),
        Fname = ReadString(element, "fname"),

        // docs/bugs/41: the type travels in the same answer as the names, and it changes for
        // the same reason they do — somebody edited the room. A letter this build does not know
        // is null and leaves the stored kind alone, the way an absent name does.
        Kind = ReadString(element, "t") is { } raw && RoomKinds.TryParse(raw, out var kind)
            ? kind
            : null,
        UpdatedAt = RocketTime.ParseIso(element.GetProperty("_updatedAt").GetString()!),
    };

    private static RoomInfo ReadRoomInfo(JsonElement element) => new()
    {
        Id = element.GetProperty("_id").GetString()!,
        Kind = element.GetProperty("t").GetString()!,
        Name = ReadString(element, "name"),
        Fname = ReadString(element, "fname"),
        UpdatedAt = RocketTime.ParseIso(element.GetProperty("_updatedAt").GetString()!),
    };

    /// <summary>
    /// Ids out of <c>remove[]</c>. Only <c>_id</c> is read, because the published schema types
    /// these elements as a bare object and it is a hint rather than a source of truth (SPEC §5);
    /// an element without one is skipped. A body without the array at all means nothing
    /// disappeared — an unrecognised shape must not cost the room its access (SPEC §5).
    /// </summary>
    private static IReadOnlyList<string> ReadRemovedIds(JsonElement root) =>
        root.TryGetProperty("remove", out var removed) && removed.ValueKind == JsonValueKind.Array
            ? removed.EnumerateArray().Select(element => ReadString(element, "_id")).OfType<string>().ToList()
            : [];

    /// <summary>
    /// One element of <c>teams[]</c>. Both identifiers are read, because they are different
    /// values and only <c>_id</c> is ever compared against a mention (SPEC §12.21).
    /// </summary>
    private static TeamRef ReadTeam(JsonElement element) => new()
    {
        Id = element.GetProperty("_id").GetString()!,
        RoomId = element.GetProperty("roomId").GetString()!,
        Name = ReadString(element, "name"),
    };

    private static ServerMessage ReadMessage(JsonElement element) => new()
    {
        Id = element.GetProperty("_id").GetString()!,
        RoomId = element.GetProperty("rid").GetString()!,
        Tmid = ReadString(element, "tmid"),
        Author = element.GetProperty("u").GetProperty("username").GetString()!,
        Ts = RocketTime.ParseIso(element.GetProperty("ts").GetString()!),
        UpdatedAt = RocketTime.ParseIso(element.GetProperty("_updatedAt").GetString()!),
        Text = ReadString(element, "msg"),

        // SPEC §4: the element is kept verbatim, so quotes, mentions and attachments stay
        // readable without a table per entity.
        Raw = element.GetRawText(),
    };

    private static DeletedMessageRef ReadDeleted(JsonElement element) => new()
    {
        Id = element.GetProperty("_id").GetString()!,
        DeletedAt = RocketTime.ParseIso(element.GetProperty("_deletedAt").GetString()!),
    };

    /// <summary>
    /// <c>cursor.next</c>/<c>cursor.previous</c> arrive as millisecond strings and are
    /// <c>null</c> once the chain is exhausted (SPEC §12.15).
    /// </summary>
    private static long? ReadCursorMs(JsonElement cursor, string name) =>
        cursor.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? long.Parse(value.GetString()!, CultureInfo.InvariantCulture)
            : null;

    private static string? ReadString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private async Task<(JsonDocument Body, int Status)> SendAsync(
        string path,
        string query,
        string? roomId,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(_credentials.BaseUrl, path + query));
        request.Headers.Add("X-Auth-Token", _credentials.Token);
        request.Headers.Add("X-User-Id", _credentials.UserId);
        request.Headers.Add("User-Agent", UserAgent);

        using var response = await _http.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        var status = (int)response.StatusCode;

        if (!response.IsSuccessStatusCode)
        {
            // SPEC §2: a failed request is still a request, so it still gets its line — that is
            // what makes the "no token in the log" ban checkable instead of vacuous.
            LogRequest(path, roomId, status, records: 0);

            // SPEC §5, §12.11: the reaction depends on the status, on the errorType that tells a
            // refusal of access from a plain bad request, and on the two rate-limit headers.
            throw new RocketRequestFailed(
                status,
                ReadErrorType(body),
                ReadRetryAfter(response),
                ReadRateLimitReset(response));
        }

        return (JsonDocument.Parse(body), status);
    }

    /// <summary>
    /// <c>errorType</c> out of an unsuccessful body. A response that is not JSON at all simply
    /// has none, which lands it in the "anything else" row of the SPEC §5 table.
    /// </summary>
    private static string? ReadErrorType(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.ValueKind == JsonValueKind.Object
                ? ReadString(document.RootElement, "errorType")
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary><c>Retry-After</c> in seconds, when the server sent it (SPEC §5).</summary>
    private static TimeSpan? ReadRetryAfter(HttpResponseMessage response) =>
        int.TryParse(RawHeader(response, "Retry-After"), CultureInfo.InvariantCulture, out var seconds)
            ? TimeSpan.FromSeconds(seconds)
            : null;

    /// <summary><c>X-Ratelimit-Reset</c> — an instant in milliseconds (SPEC §5, §12.17).</summary>
    private static DateTimeOffset? ReadRateLimitReset(HttpResponseMessage response) =>
        long.TryParse(RawHeader(response, "X-Ratelimit-Reset"), CultureInfo.InvariantCulture, out var ms)
            ? RocketTime.FromUnixMs(ms)
            : null;

    /// <summary>
    /// The header as the server wrote it. <c>NonValidated</c> rather than the typed accessors:
    /// those reshape values, and these two are read back exactly as they arrived.
    /// </summary>
    private static string? RawHeader(HttpResponseMessage response, string name) =>
        response.Headers.NonValidated.TryGetValues(name, out var values) ? values.ToString() : null;

    /// <summary>
    /// SPEC §2: every request gets a line — method, endpoint, room, status, number of records.
    /// Headers are not part of it at any level, which is what makes the token ban checkable.
    /// </summary>
    private void LogRequest(string path, string? roomId, int status, int records) =>
        _log.Write(LogLevel.Info, $"GET {path} room={roomId ?? "-"} status={status} records={records}");
}

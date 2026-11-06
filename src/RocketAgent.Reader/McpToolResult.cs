using RocketAgent.Core;

namespace RocketAgent.Reader;

/// <summary>
/// The answer of one MCP tool call. SPEC §11: the MCP surface hands the same data over as
/// structures, skipping the serialisation into text, and carries the same truncation marks.
/// A refused operation comes back as a tool error and never as an empty success — an agent
/// cannot tell "nobody wrote there" from "we were not allowed to look" otherwise.
///
/// Every field an operation does not answer with is <c>null</c> and is left out of the JSON
/// (<see cref="McpJson"/>): nine of them rode on every answer, of which one or two are ever
/// relevant, and on a <c>get_file</c> answer they were more of it than the path. A field the
/// operation <b>does</b> answer with is set even when it holds nothing, and the difference
/// carries meaning — an absent <c>RunList</c> says "this operation does not answer with runs",
/// an empty one says "the watcher did nothing", and the two must not read the same.
/// </summary>
public sealed record McpToolResult
{
    public required bool IsError { get; init; }

    /// <summary>The refusal, in the words the core refused with. <c>null</c> on success.</summary>
    public string? ErrorMessage { get; init; }

    /// <summary>
    /// The lines of <c>list_rooms</c> (SPEC §11), handed over as structures like everything else
    /// on this surface. Empty when nothing matched the filters, absent for every other operation.
    /// </summary>
    public IReadOnlyList<RoomListEntry>? RoomList { get; init; }

    /// <summary>
    /// The lines of <c>list_runs</c>, and the single run of <c>get_run</c> (SPEC §11) — again as
    /// structures, because rendering a list into a table is the CLI's half of §11.
    /// </summary>
    public IReadOnlyList<RunListEntry>? RunList { get; init; }

    /// <summary>
    /// The records of an operation that answers with messages, already cut to the ceilings of
    /// §11 — never the whole of what the core found, when that did not fit.
    /// </summary>
    public IReadOnlyList<CachedMessage>? Messages { get; init; }

    /// <summary>
    /// Freshness one entry per room the answer touched (SPEC §11) — one for a single-room
    /// operation, one per room for <c>search_messages</c>.
    /// </summary>
    public IReadOnlyList<RoomFreshness>? Rooms { get; init; }

    /// <summary>How many records <see cref="Messages"/> holds — the half of §11's "shown out of".</summary>
    public int? ShownMessages { get; init; }

    /// <summary>How many messages the answer would have held without the ceiling.</summary>
    public int? TotalMessages { get; init; }

    /// <summary>
    /// The local path <c>get_file</c> answers with (SPEC §8, §11). <c>null</c> for every
    /// operation that answers with messages — and never an empty string on this one, which an
    /// agent could not tell from "the file is not there".
    /// </summary>
    public string? FilePath { get; init; }

    /// <summary>
    /// The one line an operation that changed something answers with (SPEC §11.1) — today only
    /// the gated <c>set_room</c>. Its own field and not <see cref="FilePath"/>: a path on disk
    /// and a report of a change are different facts, and a caller that had to guess which one it
    /// got would guess wrong on the day the other arrives.
    /// </summary>
    public string? Line { get; init; }

    /// <summary>
    /// The report of the one run <c>get_run</c> was asked for (SPEC §4, §10; docs/bugs/27) —
    /// what the classifier or the executor left behind, and for a failed run the error text that
    /// is the whole point of asking.
    ///
    /// Its own field and not a column of <see cref="RunList"/>: a report is multi-line and
    /// unbounded, so carrying it on the list entry would put it in every line of
    /// <c>list_runs</c> — an unbounded text times the number of runs, which is the answer
    /// docs/bugs/10 exists to prevent. The CLI half of SPEC §11 draws the same line, printing
    /// the table and then the report beneath it.
    /// </summary>
    public string? Report { get; init; }

    /// <summary>
    /// Which of the three steps of SPEC §7 answered <c>resolve_message</c>, and absent on every
    /// other operation (docs/bugs/43).
    ///
    /// Without it an answer taken out of a quote is indistinguishable from a hit in the cache —
    /// and the two say different things about <see cref="Messages"/>'s <c>RoomId</c>: on a quote
    /// it is the room where the quote was published and deliberately not the room the link
    /// points at. The live session read that as "the message is in SportStreamFront", called
    /// <c>get_thread</c> on it, was told the root is not in the cache, and concluded that the
    /// room the link points at could not be read at all — while <c>get_history</c> would have
    /// opened it from the server.
    /// </summary>
    public ResolvedFrom? From { get; init; }

    /// <summary>
    /// Ids of the messages whose body was cut by <c>message_max_chars</c>, so each can be asked
    /// for separately and in full (SPEC §11). Only the records the answer holds: one dropped
    /// whole was not cut, it is simply absent.
    /// </summary>
    public IReadOnlyList<string>? TruncatedMessageIds { get; init; }
}

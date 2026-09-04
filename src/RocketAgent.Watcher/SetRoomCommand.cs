using System.Globalization;

namespace RocketAgent.Watcher;

using RocketAgent.Core;

/// <summary>
/// <c>rocket-watcher set-room &lt;room&gt; [--depth unset|none|recent|full]
/// [--attention ignore|mentions|digest]</c> — the one operation in the whole system that changes
/// what the collector does, and the reason it lives here and only as a CLI (SPEC §11): an agent
/// reading untrusted text must not be able to widen the download.
///
/// The room is named the way a human names it — by <c>name</c> or by <c>fname</c>, because those
/// two diverge on rename and on discussions, and <c>fname</c> is the only one shown in the
/// client (SPEC §4).
/// </summary>
public sealed class SetRoomCommand
{
    public const string Name = "set-room";

    private const string DepthFlag = "--depth";

    private const string AttentionFlag = "--attention";

    private readonly IRoomStore _rooms;
    private readonly ILogSink _log;

    public SetRoomCommand(IRoomStore rooms, ILogSink log)
    {
        _rooms = rooms;
        _log = log;
    }

    private static string Usage =>
        $"usage: rocket-watcher {Name} <room> [{DepthFlag} unset|none|recent|full] "
        + $"[{AttentionFlag} ignore|mentions|digest]";

    /// <summary>
    /// Applies the arguments to one room. An unknown room, an unknown <c>depth</c> and an
    /// unknown <c>attention</c> are all refusals with a non-zero code and a line naming what was
    /// not understood: writing a value the loop then cannot read would be the quiet lie SPEC §4
    /// keeps out of the schema.
    ///
    /// Moving <c>recent</c> to <c>full</c> clears <c>backfill_done</c> so the walk carries on
    /// from the same <c>synced_from</c> (SPEC §6).
    /// </summary>
    public WatcherCliResult Run(IReadOnlyList<string> args)
    {
        // The command name is part of the line the human typed, so it is accepted here rather
        // than required to have been stripped by whoever routed to this command.
        var rest = args.Count > 0 && string.Equals(args[0], Name, StringComparison.Ordinal)
            ? args.Skip(1).ToList()
            : args.ToList();

        if (rest.Count == 0)
        {
            return Refusal(Usage);
        }

        var wanted = rest[0];
        RoomDepth? depth = null;
        RoomAttention? attention = null;

        for (var at = 1; at < rest.Count; at += 2)
        {
            var flag = rest[at];

            if (at + 1 >= rest.Count)
            {
                return Refusal($"'{flag}' was given without a value. {Usage}");
            }

            var value = rest[at + 1];

            switch (flag)
            {
                case DepthFlag:
                    // SPEC §4: four values and no fifth. A value outside them is refused rather
                    // than written — the loop reading the column back could not make sense of
                    // it, and would fail somewhere far away from the line that caused it.
                    if (!RoomDepths.TryParse(value, out var parsedDepth))
                    {
                        return Refusal(
                            $"unknown depth '{value}' — one of unset, none, recent, full (SPEC §4)");
                    }

                    depth = parsedDepth;
                    break;

                case AttentionFlag:
                    if (!RoomAttentions.TryParse(value, out var parsedAttention))
                    {
                        return Refusal(
                            $"unknown attention '{value}' — one of ignore, mentions, digest (SPEC §4)");
                    }

                    attention = parsedAttention;
                    break;

                default:
                    return Refusal($"unknown argument '{flag}'. {Usage}");
            }
        }

        // SPEC §4, §6, §11: the rules of the markup itself live in Core, because the reader's
        // debug tool of §11.1 reaches the same operation. What stays here is the command line
        // and the words a human reads.
        var applied = RoomMarkup.Apply(_rooms, wanted, depth, attention);

        if (applied.Refusal is { } refusal)
        {
            return Refusal(depth is null && attention is null ? $"{refusal}. {Usage}" : refusal);
        }

        var line = $"{Name} {applied.Line}";
        _log.Write(LogLevel.Info, line);

        return new WatcherCliResult { ExitCode = 0, Stdout = line };
    }

    private static int Reach(RoomDepth depth) => depth switch
    {
        RoomDepth.Unset or RoomDepth.None => 0,
        RoomDepth.Recent => 1,
        RoomDepth.Full => 2,
        _ => throw new ArgumentOutOfRangeException(nameof(depth), depth, "unknown depth"),
    };

    /// <summary>A refusal: non-zero code and the reason on stderr (SPEC §11).</summary>
    private static WatcherCliResult Refusal(string reason) =>
        new() { ExitCode = 1, Stderr = reason };
}

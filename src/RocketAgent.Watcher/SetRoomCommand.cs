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
                    if (!TryDepth(value, out var parsedDepth))
                    {
                        return Refusal(
                            $"unknown depth '{value}' — one of unset, none, recent, full (SPEC §4)");
                    }

                    depth = parsedDepth;
                    break;

                case AttentionFlag:
                    if (!TryAttention(value, out var parsedAttention))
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

        if (depth is null && attention is null)
        {
            return Refusal($"nothing to set on '{wanted}'. {Usage}");
        }

        // A room nobody has heard of is a refusal: doing nothing quietly would look exactly like
        // a room that was marked up (SPEC §11).
        var found = _rooms.All().Where(room => IsNamed(room, wanted)).ToList();

        if (found.Count == 0)
        {
            return Refusal(
                $"no room named '{wanted}' — the watcher knows a room by its name or by the "
                + "name shown in the client (SPEC §4)");
        }

        if (found.Count > 1)
        {
            // Two rooms answering to one name is rare, and picking one of them would be a silent
            // guess about which chat the human meant to widen.
            return Refusal(
                $"'{wanted}' names {found.Count.ToString(CultureInfo.InvariantCulture)} rooms — "
                + "mark them up one at a time");
        }

        var before = found[0];
        var after = before with
        {
            Depth = depth ?? before.Depth,
            Attention = attention ?? before.Attention,
        };

        // SPEC §6: the one asymmetry of the two borders. Widening clears backfill_done so the
        // walk carries on from the same synced_from — leaving the flag set would make the wider
        // border a setting that changes nothing. Narrowing deletes nothing: the border is "how
        // far to read", not retention.
        if (Widens(before.Depth, after.Depth))
        {
            after = after with { BackfillDone = false };
        }

        _rooms.Save(after);

        var line = $"{Name} {after.Id} depth={Raw(after.Depth)} attention={Raw(after.Attention)}";
        _log.Write(LogLevel.Info, line);

        return new WatcherCliResult { ExitCode = 0, Stdout = line };
    }

    /// <summary>
    /// SPEC §4 keeps both names because they diverge on rename and on discussions, and
    /// <c>fname</c> is the one the human has actually seen.
    /// </summary>
    private static bool IsNamed(Room room, string wanted) =>
        string.Equals(room.Name, wanted, StringComparison.Ordinal)
        || string.Equals(room.Fname, wanted, StringComparison.Ordinal);

    /// <summary>
    /// How far back a border reaches. SPEC §4 says <c>unset</c> and <c>none</c> behave alike —
    /// neither walks history — so they share a step, and only a move to a border that reaches
    /// further counts as widening (SPEC §6).
    /// </summary>
    private static bool Widens(RoomDepth from, RoomDepth to) => Reach(to) > Reach(from);

    private static int Reach(RoomDepth depth) => depth switch
    {
        RoomDepth.Unset or RoomDepth.None => 0,
        RoomDepth.Recent => 1,
        RoomDepth.Full => 2,
        _ => throw new ArgumentOutOfRangeException(nameof(depth), depth, "unknown depth"),
    };

    private static bool TryDepth(string value, out RoomDepth depth)
    {
        switch (value)
        {
            case "unset":
                depth = RoomDepth.Unset;
                return true;
            case "none":
                depth = RoomDepth.None;
                return true;
            case "recent":
                depth = RoomDepth.Recent;
                return true;
            case "full":
                depth = RoomDepth.Full;
                return true;
            default:
                depth = default;
                return false;
        }
    }

    private static bool TryAttention(string value, out RoomAttention attention)
    {
        switch (value)
        {
            case "ignore":
                attention = RoomAttention.Ignore;
                return true;
            case "mentions":
                attention = RoomAttention.Mentions;
                return true;
            case "digest":
                attention = RoomAttention.Digest;
                return true;
            default:
                attention = default;
                return false;
        }
    }

    private static string Raw(RoomDepth depth) => depth switch
    {
        RoomDepth.Unset => "unset",
        RoomDepth.None => "none",
        RoomDepth.Recent => "recent",
        RoomDepth.Full => "full",
        _ => throw new ArgumentOutOfRangeException(nameof(depth), depth, "unknown depth"),
    };

    private static string Raw(RoomAttention attention) => attention switch
    {
        RoomAttention.Ignore => "ignore",
        RoomAttention.Mentions => "mentions",
        RoomAttention.Digest => "digest",
        _ => throw new ArgumentOutOfRangeException(nameof(attention), attention, "unknown attention"),
    };

    /// <summary>A refusal: non-zero code and the reason on stderr (SPEC §11).</summary>
    private static WatcherCliResult Refusal(string reason) =>
        new() { ExitCode = 1, Stderr = reason };
}

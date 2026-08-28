namespace RocketAgent.Core;

/// <summary>
/// Maps the raw <c>mode</c> of a <c>[category.*]</c> section onto <see cref="CategoryMode"/>,
/// and back onto the text stored in <c>agent_runs.mode</c> (SPEC §3, §4).
///
/// Unlike <see cref="RoomKinds"/>, an unknown value here is not something to skip over: a room
/// with an unknown <c>t</c> can simply not be read, while a category with an unknown mode would
/// have to be given some behaviour, and every choice of default is wrong — <c>notify</c> leaves
/// a category that silently does nothing, <c>execute</c> lets an unreviewed word in a config
/// file start the one step that acts outward. So the caller refuses instead (SPEC §3, §10).
/// </summary>
public static class CategoryModes
{
    /// <summary>The text a mode is written as in the ini and in <c>agent_runs.mode</c>.</summary>
    public static string ToRaw(CategoryMode mode) => mode switch
    {
        CategoryMode.Execute => "execute",
        CategoryMode.Ask => "ask",
        CategoryMode.Notify => "notify",
        CategoryMode.Digest => "digest",
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "no raw text for this mode"),
    };

    public static bool TryParse(string mode, out CategoryMode parsed)
    {
        switch (mode)
        {
            case "execute":
                parsed = CategoryMode.Execute;
                return true;
            case "ask":
                parsed = CategoryMode.Ask;
                return true;
            case "notify":
                parsed = CategoryMode.Notify;
                return true;
            case "digest":
                parsed = CategoryMode.Digest;
                return true;
            default:
                parsed = default;
                return false;
        }
    }
}

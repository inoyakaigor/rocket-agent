namespace RocketAgent.Core;

/// <summary>
/// Maps <see cref="MentionsMeState"/> onto the word the answer shows and the filter takes back
/// (SPEC §4, §11) — the same rule as <see cref="RoomDepths"/>, and for the same reason: the
/// agent reads a value in one answer and passes it to the next call, so both spellings have to
/// come from one place.
/// </summary>
public static class MentionsMeStates
{
    /// <summary>The three states of SPEC §9 and no fourth, so the mapping is total and explicit.</summary>
    public static string ToRaw(MentionsMeState state) => state switch
    {
        MentionsMeState.None => "none",
        MentionsMeState.Personal => "personal",
        MentionsMeState.Everyone => "everyone",
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, "unknown mentions_me state"),
    };

    /// <summary>
    /// The word a filter takes, as the set of states it stands for (SPEC §11). Three of them are
    /// a single state and read back exactly as the answer spelled them; <c>any</c> is the fourth
    /// and is <b>not</b> a value of the column — it is «помечено хоть как-нибудь», the question
    /// «что тут меня вообще касалось», which otherwise costs two calls and an answer the caller
    /// has to merge by hand.
    ///
    /// A set rather than a fourth enum member, because the column has three values and a fourth
    /// one in <see cref="MentionsMeState"/> could be written into a row.
    /// </summary>
    public static bool TryParseFilter(string filter, out IReadOnlyList<MentionsMeState> parsed)
    {
        if (filter == "any")
        {
            parsed = [MentionsMeState.Personal, MentionsMeState.Everyone];
            return true;
        }

        var known = TryParse(filter, out var state);
        parsed = known ? [state] : [];
        return known;
    }

    public static bool TryParse(string state, out MentionsMeState parsed)
    {
        switch (state)
        {
            case "none":
                parsed = MentionsMeState.None;
                return true;
            case "personal":
                parsed = MentionsMeState.Personal;
                return true;
            case "everyone":
                parsed = MentionsMeState.Everyone;
                return true;
            default:
                parsed = default;
                return false;
        }
    }
}

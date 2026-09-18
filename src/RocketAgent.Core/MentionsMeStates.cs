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

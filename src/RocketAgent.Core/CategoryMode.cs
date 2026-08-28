namespace RocketAgent.Core;

/// <summary>
/// The <c>mode</c> of a <c>[category.*]</c> section — one of four and never a fifth (SPEC §3).
/// Categories may well grow in number; the modes may not, because a new category reuses an
/// existing mode. A fifth mode would be a separate decision and not an edit of the ini, which is
/// why an unknown value in the file is a refusal rather than a quiet default (SPEC §3, §10).
/// </summary>
public enum CategoryMode
{
    /// <summary>The executor works on its own; <c>done</c> with a report (SPEC §10).</summary>
    Execute,

    /// <summary>
    /// The executor gathers context and spells out what is wanted from the human;
    /// <c>waiting_user</c> (SPEC §10).
    /// </summary>
    Ask,

    /// <summary>No executor at all: <c>done</c> plus a toast (SPEC §10).</summary>
    Notify,

    /// <summary>No executor and no toast either: <c>done</c> (SPEC §10).</summary>
    Digest,
}

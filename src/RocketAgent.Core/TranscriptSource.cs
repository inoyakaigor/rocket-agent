namespace RocketAgent.Core;

/// <summary>Where the answer came from — reported on every read (SPEC §6, §11).</summary>
public enum TranscriptSource
{
    Cache,
    Server,
}

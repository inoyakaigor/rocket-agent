namespace RocketAgent.Core;

/// <summary>
/// Injectable clock. Watermark initialisation (SPEC §6), the <c>freshness_seconds</c>
/// window (§6) and the <c>deletes_minutes</c> period (§6) all hang on "now", so it may
/// never be read straight from <see cref="DateTime.UtcNow"/>.
/// </summary>
public interface IClock
{
    DateTimeOffset UtcNow { get; }
}

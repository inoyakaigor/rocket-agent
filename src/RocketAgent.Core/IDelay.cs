namespace RocketAgent.Core;

/// <summary>
/// Injectable pause. The <c>429</c> reaction of SPEC §5 is "wait until <c>Retry-After</c>",
/// which a test has to be able to observe without actually sleeping.
/// </summary>
public interface IDelay
{
    Task DelayAsync(TimeSpan duration, CancellationToken cancellationToken = default);
}

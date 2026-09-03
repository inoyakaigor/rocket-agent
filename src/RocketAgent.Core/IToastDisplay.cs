namespace RocketAgent.Core;

/// <summary>
/// The one platform branch of SPEC §2, item 2 — the system tool that actually puts a toast on
/// the screen. Three implementations and no fourth: the native API on Windows, <c>osascript</c>
/// on macOS, <c>notify-send</c> on Linux.
///
/// Behind an interface so that everything above it — the queue, the tick, the loop — is the same
/// code on all three systems, and so a test can check what would have been shown without a
/// screen and without a process.
/// </summary>
public interface IToastDisplay
{
    /// <summary>
    /// Shows one toast. Failures are thrown rather than swallowed: what to do about a
    /// notification tool that is not there is one decision and it belongs in one place
    /// (<see cref="INotifier.DrainAsync"/>), not in each of the three implementations.
    /// </summary>
    Task ShowAsync(Notification notification, CancellationToken cancellationToken = default);
}

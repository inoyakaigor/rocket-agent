using System.Collections.Concurrent;

namespace RocketAgent.Core;

/// <summary>
/// The toast queue of SPEC §2 — «тост отправляется вне такта».
///
/// <see cref="Post"/> costs nothing and returns at once, so step 5 of SPEC §9 cannot push the
/// next <c>rooms.get</c> out however slow the system tool turns out to be. The showing happens
/// in <see cref="DrainAsync"/>, which the host runs beside the loop.
///
/// This is also the one place that answers "the notification tool is not there": SPEC §2 makes
/// its absence a line in the log and never a stop, and one place deciding that keeps the three
/// displays free of the rule.
/// </summary>
public sealed class NotificationQueue : INotifier
{
    private readonly ConcurrentQueue<Notification> _waiting = new();
    private readonly IToastDisplay _display;
    private readonly ILogSink _log;

    public NotificationQueue(IToastDisplay display, ILogSink log)
    {
        _display = display;
        _log = log;
    }

    /// <summary>
    /// Takes the toast and returns. A concurrent queue rather than a lock because the tick
    /// posts while the host is still draining what the tick before it posted — the two halves
    /// of SPEC §2 run beside each other on purpose.
    /// </summary>
    public void Post(Notification notification) => _waiting.Enqueue(notification);

    /// <summary>
    /// Shows what was posted since the last drain, one toast at a time, and never throws.
    ///
    /// SPEC §2: «отсутствие средства уведомлений — не отказ». A <c>notify-send</c> that is not
    /// installed throws when it is started; the reason goes to the log and the next toast is
    /// still shown — a skipped toast is an inconvenience, a stopped collector is lost messages.
    /// </summary>
    public async Task DrainAsync(CancellationToken cancellationToken = default)
    {
        while (!cancellationToken.IsCancellationRequested && _waiting.TryDequeue(out var notification))
        {
            try
            {
                await _display.ShowAsync(notification, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // Shutting the watcher down while a toast is on screen is the ordinary way out.
                break;
            }
            catch (Exception failure)
            {
                // The reason and not just the fact: a toast that is simply missing with no
                // explanation looks exactly like a message that never arrived (SPEC §2).
                _log.Write(
                    LogLevel.Warning,
                    $"toast about '{notification.Room}' could not be shown: {failure.Message}");
            }
        }
    }
}

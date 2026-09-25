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

    /// <summary>
    /// Fetching the face is a request, and requests do not belong in the tick (SPEC §9). It
    /// happens here, in the drain, for the same reason showing does.
    /// </summary>
    private readonly AvatarSync _avatars;

    /// <summary>
    /// The kinds the file allows (docs/bugs/26). Held here and not at the two producers: a rule
    /// each of them applies for itself is a rule the third one will not, and what a toast is
    /// about is knowable from the toast.
    /// </summary>
    private readonly IReadOnlyList<NotificationKind> _kinds;

    public NotificationQueue(
        IToastDisplay display,
        ILogSink log,
        AvatarSync avatars,
        IReadOnlyList<NotificationKind>? kinds = null)
    {
        _display = display;
        _log = log;
        _avatars = avatars;
        _kinds = kinds ?? NotificationKinds.All;
    }

    /// <summary>
    /// Takes the toast and returns. A concurrent queue rather than a lock because the tick
    /// posts while the host is still draining what the tick before it posted — the two halves
    /// of SPEC §2 run beside each other on purpose.
    ///
    /// A kind the file does not allow is dropped right here, before the queue: a toast that was
    /// queued and then not shown would still be one the drain has to reason about, and the
    /// avatar of a toast nobody asked for would still be fetched (docs/bugs/26).
    /// </summary>
    public void Post(Notification notification)
    {
        if (!_kinds.Contains(notification.Kind))
        {
            return;
        }

        _waiting.Enqueue(notification);
    }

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
                await _display.ShowAsync(await WithPicture(notification, cancellationToken), cancellationToken);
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

    /// <summary>
    /// The same toast with the face of whoever it is about, when there is one to be had. A
    /// refused avatar comes back null and the display falls back to the product icon: SPEC §2
    /// makes a missing toast the thing to avoid, and a picture is decoration.
    /// </summary>
    private async Task<Notification> WithPicture(
        Notification notification,
        CancellationToken cancellationToken) =>
        notification.Avatar is { } key
            ? notification with { Picture = await _avatars.PathAsync(key, cancellationToken) }
            : notification;
}

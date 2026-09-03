#if WINDOWS
using CommunityToolkit.WinUI.Notifications;
#endif

namespace RocketAgent.Watcher;

using RocketAgent.Core;

/// <summary>
/// The Windows branch of SPEC §2 — the native toast API, shown under the registered AUMID
/// (<see cref="ToastIdentity.Aumid"/>), whose Start-Menu shortcut <c>install</c> creates.
///
/// This is the only file in the solution with conditional compilation, and the second target
/// framework of this project exists for it alone. The price is named in SPEC §2 and taken
/// knowingly: PowerShell would have given the same toast a second later, without a package and
/// without a second TFM. Nothing above this file knows any of that — the loop, the queue and the
/// tick see <see cref="IToastDisplay"/>, and which implementation they get is decided once, at
/// the composition root (<see cref="WatcherPlatform"/>).
///
/// On the framework without the Windows API the type still exists — the composition root is the
/// same code on all three systems — and refuses loudly. Quietly doing nothing here would be a
/// watcher that looks installed and never says a word.
/// </summary>
public sealed class WindowsToastDisplay : IToastDisplay
{
    /// <summary>The AUMID this display signs its toasts with (SPEC §2).</summary>
    public const string Aumid = ToastIdentity.Aumid;

    /// <param name="pictures">
    /// The pictures extracted out of the binary at startup (<see cref="IconAsset"/>) — the same
    /// files the Linux branch hands to <c>notify-send -i</c>. Which one a toast gets is
    /// <see cref="ToastPictures.For"/>, so this branch cannot answer "is this the agent writing"
    /// differently from the other two.
    /// </param>
    public WindowsToastDisplay(ToastPictures pictures) => Pictures = pictures;

    /// <inheritdoc cref="WindowsToastDisplay(ToastPictures)"/>
    public ToastPictures Pictures { get; }

    public Task ShowAsync(Notification notification, CancellationToken cancellationToken = default)
    {
#if WINDOWS
        // Three lines of text: the kind, then the room, then the gist. The first AddText is the
        // toast's title — the line Windows fills with the name of the executable when nothing
        // else claims it — and the room stands above the gist because where it happened is what
        // a reader takes off a toast that is on screen for five seconds.
        //
        // The picture is one of the two extracted files Linux points notify-send at, given as a
        // file URI because that is what the toast XML takes — appLogoOverride is the one slot in
        // the native toast for an image of the sender's own.
        //
        // Which AUMID the toast goes out under is not stated here: the toolkit reads it off the
        // Start-Menu shortcut that `install` stamped (SPEC §2, ScheduledTaskAutostart), which is
        // exactly why the shortcut is not decoration.
        new ToastContentBuilder()
            .AddAppLogoOverride(new Uri(Pictures.For(notification.Kind)))
            .AddText(notification.Title)
            .AddText(notification.Room)
            .AddText(notification.Text)
            .Show();

        // Showing is synchronous — the API hands the toast to the platform and returns — so
        // there is nothing to await. The interface is asynchronous for the two systems where a
        // toast is a process.
        return Task.CompletedTask;
#else
        // SPEC §2: loud and not silent. A watcher assembled from the framework-neutral build
        // and then asked for a Windows toast is a composition mistake, and a no-op here would
        // look exactly like a machine nobody is writing to.
        throw new PlatformNotSupportedException(
            "the Windows toast of SPEC §2 needs the windows target framework of this project; "
            + "this build has none of the notification API in it");
#endif
    }
}

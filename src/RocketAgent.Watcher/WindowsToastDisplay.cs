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

    /// <param name="iconPath">
    /// The icon extracted out of the binary at startup (<see cref="IconAsset"/>) — the same file
    /// the Linux branch hands to <c>notify-send -i</c>.
    /// </param>
    public WindowsToastDisplay(string iconPath) => IconPath = iconPath;

    /// <inheritdoc cref="WindowsToastDisplay(string)"/>
    public string IconPath { get; }

    public Task ShowAsync(Notification notification, CancellationToken cancellationToken = default)
    {
#if WINDOWS
        // Two lines of text, the room first: the toast carries the room and the gist wherever it
        // is shown (SPEC §2), and the native API is the one of the three that can lay them out
        // as a title and a body rather than as one string.
        //
        // The picture is the same extracted icon.png Linux points notify-send at, given as a
        // file URI because that is what the toast XML takes — appLogoOverride is the one slot in
        // the native toast for an image of the sender's own.
        //
        // Which AUMID the toast goes out under is not stated here: the toolkit reads it off the
        // Start-Menu shortcut that `install` stamped (SPEC §2, ScheduledTaskAutostart), which is
        // exactly why the shortcut is not decoration.
        new ToastContentBuilder()
            .AddAppLogoOverride(new Uri(IconPath))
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

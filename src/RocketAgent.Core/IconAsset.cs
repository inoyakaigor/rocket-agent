using System.Globalization;
using System.Reflection;

namespace RocketAgent.Core;

/// <summary>
/// The toast pictures on their way out of the binary (SPEC §2) — the product icon and the
/// mascot the agent's own toasts are shown under.
///
/// Each travels as an embedded resource and is written once, to
/// <see cref="CachePaths.IconFile"/> and <see cref="CachePaths.MascotFile"/>. The reason is the
/// shipped build and not convenience: a single-file publish has no <c>assets/</c> folder beside
/// the executable, so a picture read from next to the exe would be present in every development
/// run and missing in exactly the build a human installs.
///
/// One extraction and one path apiece also keep this off the closed list of three platform
/// branches (SPEC §2): Windows and Linux both point their notification tool at the same files,
/// so no fourth branch is opened for it. Which of the two a given toast gets is not decided here
/// — that is <see cref="ToastPictures.For"/>, one place for all three systems.
/// </summary>
public static class IconAsset
{
    /// <summary>
    /// The resource as <c>RocketAgent.Core.csproj</c> names it. Spelled out there as a
    /// <c>LogicalName</c> rather than left to the SDK, because the default is derived from the
    /// folder the file happens to sit in — a moved <c>assets\</c> would rename the resource and
    /// break the extraction at run time, where nothing checks it.
    /// </summary>
    public const string IconResourceName = "RocketAgent.Core.assets.icon-256.png";

    /// <summary>
    /// The mascot of SPEC §2, at the same size as the icon and named the same way — what a
    /// toast raised by the agent is shown under, so that it does not look like a message from a
    /// person.
    /// </summary>
    public const string MascotResourceName = "RocketAgent.Core.assets.mascot-256.png";

    /// <summary>
    /// The product icon on disk, extracted if it is not there yet. Asked for on the way to every
    /// toast (SPEC §9), so the case that costs nothing is the common one.
    /// </summary>
    public static Task<string> EnsureIconAsync(string appDataRoot, CancellationToken cancellationToken = default) =>
        EnsureAsync(IconResourceName, CachePaths.IconFile(appDataRoot), cancellationToken);

    /// <inheritdoc cref="EnsureIconAsync"/>
    public static Task<string> EnsureMascotAsync(string appDataRoot, CancellationToken cancellationToken = default) =>
        EnsureAsync(MascotResourceName, CachePaths.MascotFile(appDataRoot), cancellationToken);

    /// <summary>
    /// One embedded picture at one path. The path is an argument rather than derived from the
    /// resource name: the two pictures differ in nothing but those two strings, and a second
    /// copy of the write-and-move below would be a second place for a half-written file to
    /// become possible.
    /// </summary>
    /// <exception cref="CacheUnavailableException">
    /// The named resource is not in this build — a mistake in the project file, and one that has
    /// to read as one.
    /// </exception>
    public static async Task<string> EnsureAsync(
        string resourceName,
        string path,
        CancellationToken cancellationToken = default)
    {
        // The resource is opened before anything is created, so a missing one cannot leave a
        // zero-byte picture behind. That file would be worse than no file: the next call would
        // find the right name, skip the extraction for good, and both notification tools answer
        // a picture they cannot decode by showing the toast without it and saying nothing.
        await using var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName)
            ?? throw new CacheUnavailableException(
                $"the toast picture '{resourceName}' is not embedded in this build of "
                + $"{typeof(IconAsset).Assembly.GetName().Name}, so there is nothing to extract");

        // Length rather than contents: the file is written by this method alone and there is no
        // second version of it to be out of date with, so reading the whole picture back on
        // every toast to compare it with itself would be work with no question behind it. A
        // truncated write is what length does catch, and it is the only way this file goes
        // wrong.
        if (File.Exists(path) && new FileInfo(path).Length == resource.Length)
        {
            return path;
        }

        // SPEC §2: the root is composed at startup and nothing under it exists until something
        // makes it. The first toast of a fresh install can be the first writer here.
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        // Written beside the target and moved into place, so a write that dies halfway — a full
        // disk, a killed process — leaves the temporary file and not a half-written picture
        // that the length check above would then have to be trusted to notice.
        var staging = path + ".new-" + Environment.ProcessId.ToString(CultureInfo.InvariantCulture);

        try
        {
            await using (var file = new FileStream(staging, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                await resource.CopyToAsync(file, cancellationToken);
            }

            File.Move(staging, path, overwrite: true);
        }
        catch
        {
            SafeDelete(staging);
            throw;
        }

        return path;
    }

    /// <summary>
    /// The staging file on the way out. A temporary file that could not be removed is litter,
    /// not a reason to replace the failure that is on its way up with a second one.
    /// </summary>
    private static void SafeDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

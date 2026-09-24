namespace RocketAgent.Core;

/// <summary>
/// The file layout of SPEC §2 as pure string composition. The root is always passed in, so
/// nothing here reads an environment variable and nothing touches the real
/// <c>%APPDATA%</c> by accident.
/// </summary>
public static class CachePaths
{
    /// <summary>SPEC §2: <c>%APPDATA%\Igor Zviagintsev\Rocket Agent\</c>.</summary>
    public const string VendorFolder = "Igor Zviagintsev";

    /// <inheritdoc cref="VendorFolder"/>
    public const string ProductFolder = "Rocket Agent";

    public const string CacheFolder = "cache";

    public const string FilesFolder = "files";

    public const string AvatarsFolder = "avatars";

    public const string LogsFolder = "logs";

    public const string DatabaseFileName = "rocket.db";

    public const string LogFileName = "watcher.log";

    public const string SettingsFileName = "settings.ini";

    /// <inheritdoc cref="LockFile"/>
    public const string LockFileName = "watcher.lock";

    /// <inheritdoc cref="IconFile"/>
    public const string IconFileName = "icon.png";

    /// <inheritdoc cref="MascotFile"/>
    public const string MascotFileName = "mascot.png";

    /// <summary><c>&lt;appDataRoot&gt;\Igor Zviagintsev\Rocket Agent</c>.</summary>
    public static string ProductRoot(string appDataRoot) =>
        Path.Combine(appDataRoot, VendorFolder, ProductFolder);

    public static string SettingsFile(string appDataRoot) =>
        Path.Combine(ProductRoot(appDataRoot), SettingsFileName);

    /// <summary>
    /// <c>…\watcher.lock</c> — the file an open handle on which <em>is</em> the running watcher
    /// (docs/bugs/23). In the product root rather than under <c>cache\</c> for the same reason
    /// the pictures are: deleting <c>cache\</c> is the supported way out of a corrupt database,
    /// and it is done while a watcher may well be running. Whatever holds "only one copy" has no
    /// business being inside the folder a human is told he may remove at any moment.
    /// </summary>
    public static string LockFile(string appDataRoot) =>
        Path.Combine(ProductRoot(appDataRoot), LockFileName);

    /// <summary>
    /// <c>…\icon.png</c> — the toast icon, beside <c>settings.ini</c> in the product root and
    /// deliberately not under <c>cache\</c> (SPEC §2).
    ///
    /// Everything under <c>cache\</c> can be asked for again: delete that folder and the next
    /// tick re-fetches the rows and the files. The icon has no server behind it — it is
    /// extracted out of the binary once (<see cref="IconAsset"/>) — so a cache wipe, which is a
    /// supported way out of a corrupt database, would take it and nothing would ever bring it
    /// back. Every toast afterwards would silently lose its picture.
    /// </summary>
    public static string IconFile(string appDataRoot) =>
        Path.Combine(ProductRoot(appDataRoot), IconFileName);

    /// <summary>
    /// <c>…\mascot.png</c> — the picture on a toast the agent raised (SPEC §2), beside the
    /// product icon and out of <c>cache\</c> for the same reason: no server has it, so a cache
    /// wipe must not be able to take it away for good.
    /// </summary>
    public static string MascotFile(string appDataRoot) =>
        Path.Combine(ProductRoot(appDataRoot), MascotFileName);

    /// <summary><c>…\cache\rocket.db</c> — the one file both binaries share (SPEC §1, §2).</summary>
    public static string DatabaseFile(string appDataRoot) =>
        Path.Combine(ProductRoot(appDataRoot), CacheFolder, DatabaseFileName);

    /// <summary><c>…\logs\watcher.log</c> (SPEC §2).</summary>
    public static string LogFile(string appDataRoot) =>
        Path.Combine(ProductRoot(appDataRoot), LogsFolder, LogFileName);

    /// <summary>The pictures of SPEC §2, beside the attachments and under the same cache root.</summary>
    public static string AvatarFolder(string appDataRoot) =>
        Path.Combine(ProductRoot(appDataRoot), CacheFolder, AvatarsFolder);

    /// <summary>
    /// One picture. Flat, unlike an attachment: the key is already unique per person and per
    /// room, and the extension follows the content type the server sent rather than a guess.
    /// </summary>
    public static string AvatarFile(string appDataRoot, string stem, string extension) =>
        Path.Combine(AvatarFolder(appDataRoot), stem + extension);

    /// <summary>
    /// <c>…\cache\files\&lt;file_id&gt;\&lt;original name&gt;</c>. The id is a subfolder so two
    /// attachments with the same name cannot overwrite each other and the original name stays
    /// readable (SPEC §2, §8).
    /// </summary>
    public static string AttachmentFile(string appDataRoot, string fileId, string fileName) =>
        Path.Combine(ProductRoot(appDataRoot), CacheFolder, FilesFolder, fileId, fileName);
}

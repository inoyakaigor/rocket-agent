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

    public const string LogsFolder = "logs";

    public const string DatabaseFileName = "rocket.db";

    public const string LogFileName = "watcher.log";

    public const string SettingsFileName = "settings.ini";

    /// <summary><c>&lt;appDataRoot&gt;\Igor Zviagintsev\Rocket Agent</c>.</summary>
    public static string ProductRoot(string appDataRoot) =>
        Path.Combine(appDataRoot, VendorFolder, ProductFolder);

    public static string SettingsFile(string appDataRoot) =>
        Path.Combine(ProductRoot(appDataRoot), SettingsFileName);

    /// <summary><c>…\cache\rocket.db</c> — the one file both binaries share (SPEC §1, §2).</summary>
    public static string DatabaseFile(string appDataRoot) =>
        Path.Combine(ProductRoot(appDataRoot), CacheFolder, DatabaseFileName);

    /// <summary><c>…\logs\watcher.log</c> (SPEC §2).</summary>
    public static string LogFile(string appDataRoot) =>
        Path.Combine(ProductRoot(appDataRoot), LogsFolder, LogFileName);

    /// <summary>
    /// <c>…\cache\files\&lt;file_id&gt;\&lt;original name&gt;</c>. The id is a subfolder so two
    /// attachments with the same name cannot overwrite each other and the original name stays
    /// readable (SPEC §2, §8).
    /// </summary>
    public static string AttachmentFile(string appDataRoot, string fileId, string fileName) =>
        Path.Combine(ProductRoot(appDataRoot), CacheFolder, FilesFolder, fileId, fileName);
}

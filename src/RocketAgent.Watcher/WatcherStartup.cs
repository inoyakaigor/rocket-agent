namespace RocketAgent.Watcher;

using RocketAgent.Core;

/// <summary>
/// What the watcher does before it ticks for the first time: the folder layout of SPEC §2 and
/// the database of SPEC §1. The watcher owns the schema — it creates the file and stamps the
/// version, and it is the only process that ever does (SPEC §1).
/// </summary>
public static class WatcherStartup
{
    /// <summary>
    /// Creates <c>cache\</c> and <c>logs\</c> under the data root if they are not there, then
    /// opens the cache through <see cref="SqliteCache.CreateForWatcher"/>. Idempotent: a second
    /// start over an existing database applies nothing and leaves the stamped version alone.
    /// </summary>
    public static SqliteCache OpenCache(string dataRoot)
    {
        var product = CachePaths.ProductRoot(dataRoot);

        // SPEC §2: the whole layout is the watcher's to make. logs\ is created here and not by
        // the first log line, because a watcher that refused to start would otherwise have
        // nowhere to say so.
        Directory.CreateDirectory(Path.Combine(product, CachePaths.CacheFolder));
        Directory.CreateDirectory(Path.Combine(product, CachePaths.LogsFolder));

        // SPEC §1: CreateForWatcher applies the schema with IF NOT EXISTS and re-stamps the same
        // version, so meeting an existing database — the normal case at every logon — changes
        // nothing in it.
        return SqliteCache.CreateForWatcher(CachePaths.DatabaseFile(dataRoot));
    }
}

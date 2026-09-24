namespace RocketAgent.Watcher;

using RocketAgent.Core;

/// <summary>
/// The one running copy of the watcher, held on purpose (docs/bugs/23).
///
/// Until this existed the only thing keeping two watchers apart was the handle
/// <see cref="FileLogSink"/> holds on <c>watcher.log</c>, which is opened
/// <c>FileShare.Read</c> and therefore refuses a second writer — measured: a second open of
/// that same mode over the same path throws <see cref="IOException"/>. That was never the
/// point of the log handle, and it showed: the refusal arrived as an unhandled exception with
/// a stack trace naming <c>watcher.log</c>, and it would disappear the day the log's share
/// mode changed, leaving two collectors ticking into one database against SPEC §1.
///
/// A file whose only job is to be held says what it means, and it is one code path on all
/// three systems — a named mutex would be a fourth platform branch, and SPEC §2 keeps that
/// list closed at three.
///
/// <para><b>Release is the operating system's, not ours.</b> The handle goes when the process
/// does, however it goes. Measured on both systems that could be measured here, by starting a
/// holder process, killing it uncooperatively and taking the lock straight after:</para>
/// <list type="bullet">
/// <item>Windows 11 26200, <c>Stop-Process -Force</c> (TerminateProcess): reacquired.</item>
/// <item>Linux 5.15 (WSL2, Ubuntu 24.04), <c>kill -9</c> (SIGKILL): reacquired. .NET maps
/// <c>FileShare.None</c> to an exclusive <c>flock</c> there, and the same
/// <see cref="IOException"/> with the same wording comes back on the second open.</item>
/// <item>macOS: not measured — no machine here. It runs the same Unix path as Linux.</item>
/// </list>
/// <para>So there is nothing to clean up after a crash, and deliberately no attempt to: code
/// that decides a lock file is "stale" is code that lets a second watcher in whenever it
/// guesses wrong.</para>
/// </summary>
public sealed class WatcherLock : IDisposable
{
    /// <summary>
    /// What a human sees instead of the stack trace. No pid in it, and that is a measurement
    /// rather than a shortcut: the exclusion is the open handle, so <c>FileShare.None</c> also
    /// refuses the loser a read of the file — measured on Windows and Linux both, the read open
    /// comes back with the same <see cref="IOException"/>. A pid written into the lock file
    /// would only ever be readable once nobody was holding it, which is exactly when it is
    /// worthless. Anything else — a second file, a query to the process list — is a mechanism
    /// invented for a number, and the number is not worth it: there is one watcher to look for.
    /// </summary>
    public const string AlreadyRunning =
        "a watcher is already running — stop it before starting another one";

    private readonly FileStream _held;

    private WatcherLock(FileStream held) => _held = held;

    /// <summary>
    /// Takes the lock, or answers <see langword="null"/> when another process has it.
    ///
    /// Called before <see cref="FileLogSink"/> opens the log, which is the whole point: taken
    /// afterwards, the second watcher would still die on the log first and the readable refusal
    /// would never be reached. It is why this creates the product root itself instead of
    /// leaving it to <see cref="WatcherStartup.OpenCache"/> — on a first ever start there is no
    /// folder yet, and the lock has to come before the folder maker too.
    /// </summary>
    public static WatcherLock? TryAcquire(string dataRoot)
    {
        Directory.CreateDirectory(CachePaths.ProductRoot(dataRoot));

        try
        {
            // FileShare.None and not FileShare.Read: Read would let the loser read a pid out of
            // the file, but on Unix .NET only asks for an exclusive flock when the share mode is
            // None — anything else is a shared lock, and two watchers would both get one. A
            // share mode that excludes on Windows and waves everybody through on Linux is worse
            // than no lock at all, because it looks tested.
            return new WatcherLock(
                new FileStream(
                    CachePaths.LockFile(dataRoot), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None));
        }
        catch (IOException)
        {
            // A sharing violation arrives as IOException and nothing narrower is available
            // portably — the win32 code behind it is not the same number on the other two
            // systems. Permission trouble is a different type (UnauthorizedAccessException) and
            // still travels as itself, so the one case that would genuinely mislead — "you may
            // not have this file" reported as "a watcher is already running" — is not caught
            // here.
            return null;
        }
    }

    public void Dispose() => _held.Dispose();
}

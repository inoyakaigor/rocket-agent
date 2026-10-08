namespace RocketAgent.Core;

/// <summary>
/// The name of a program as a person types it in a terminal, turned into the file
/// <see cref="System.Diagnostics.Process"/> can actually start (SPEC §3).
///
/// Without this, a command that works in the shell fails in the client. Measured: <c>cline</c>
/// is installed by npm as three files — <c>cline</c>, <c>cline.cmd</c> and <c>cline.ps1</c> — and
/// only one of them is executable. <c>CreateProcess</c>, which is what
/// <c>UseShellExecute = false</c> ends at, appends no extension of its own: it found the
/// extensionless shell script and answered «не удается найти указанный файл». The shell finds
/// <c>cline.cmd</c> because it walks <c>PATHEXT</c>, so <c>classifier = cline --json</c> has to
/// be written <c>cline.cmd --json</c> — a rule nobody can guess and nothing tells him.
///
/// There is no platform branch here, and that is on purpose (SPEC §2 keeps the list of three
/// closed): <c>PATHEXT</c> is absent outside Windows, the list of extensions is then empty, and
/// what is left is the bare name on <c>PATH</c> — which is exactly what an exec does there.
/// </summary>
public static class ExecutablePath
{
    /// <summary>
    /// The resolved path, or the name unchanged when nothing on <c>PATH</c> matches. Unchanged
    /// rather than a refusal: the caller is about to start it, and the failure that follows says
    /// which program is missing better than a guess made here.
    /// </summary>
    public static string Resolve(string file) =>
        Resolve(
            file,
            Environment.GetEnvironmentVariable("PATH"),
            Environment.GetEnvironmentVariable("PATHEXT"));

    /// <summary>
    /// The same thing given the two variables outright — the seam a test uses, because the
    /// environment is process-wide and the suite runs in parallel.
    /// </summary>
    /// <summary>
    /// The same search, with the answer to «а она вообще есть» (docs/bugs/32). <c>false</c> means
    /// nothing on <c>PATH</c> matched, and <paramref name="resolved"/> is then the name as it was
    /// written — so a caller that only wants to start it can still do so, and one that wants to
    /// say what is missing has something to name.
    ///
    /// Asked immediately before the start and never cached: a program installed a minute ago has
    /// to work on the next run without restarting the watcher, which is exactly what the person
    /// expects after reinstalling the thing the previous run complained about.
    /// </summary>
    public static bool TryResolve(string file, out string resolved)
    {
        resolved = Resolve(file);

        // A path was already an answer and Resolve handed it straight back; whether that file is
        // there is a question for the start itself, whose refusal names the path.
        if (!ReferenceEquals(resolved, null) && !string.Equals(resolved, file, StringComparison.Ordinal))
        {
            return true;
        }

        return Path.IsPathRooted(file)
            || file.Contains(Path.DirectorySeparatorChar)
            || file.Contains(Path.AltDirectorySeparatorChar);
    }

    public static string Resolve(string file, string? path, string? pathExtensions)
    {
        // A path is already an answer, and looking for it on PATH would be looking for the wrong
        // thing: a relative path is relative to the working directory (SPEC §3), not to PATH.
        if (file.Length == 0
            || Path.IsPathRooted(file)
            || file.Contains(Path.DirectorySeparatorChar)
            || file.Contains(Path.AltDirectorySeparatorChar))
        {
            return file;
        }

        var extensions = Split(pathExtensions, ';');

        foreach (var directory in Split(path, Path.PathSeparator))
        {
            foreach (var candidate in Candidates(file, extensions))
            {
                var full = Path.Combine(directory, candidate);

                if (File.Exists(full))
                {
                    return full;
                }
            }
        }

        return file;
    }

    /// <summary>
    /// The names to look for, in the order the shell would. Extension first when the name has
    /// one — <c>cline.cmd</c> is a whole answer, and <c>cline.cmd.exe</c> is a file nobody has.
    /// The bare name comes last, so an extensionless shell script on <c>PATH</c> cannot shadow
    /// the <c>.cmd</c> beside it; outside Windows it is the only candidate there is.
    /// </summary>
    private static IEnumerable<string> Candidates(string file, IReadOnlyList<string> extensions)
    {
        var named = Path.HasExtension(file);

        if (named)
        {
            yield return file;
        }

        foreach (var extension in extensions)
        {
            yield return file + extension;
        }

        if (!named)
        {
            yield return file;
        }
    }

    private static IReadOnlyList<string> Split(string? value, char separator) =>
        (value ?? string.Empty).Split(
            separator,
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

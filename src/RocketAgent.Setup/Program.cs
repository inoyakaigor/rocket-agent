using System.Text;

namespace RocketAgent.Setup;

using RocketAgent.Core;

/// <summary>
/// The installer of docs/bugs/15 — its own program, so that a real installer can later be a thin
/// wrapper over it rather than a second implementation of the same steps.
///
/// What it does not do is register the MCP server. That write goes into a configuration file a
/// running Claude Desktop owns and rewrites from memory — measured: an install that reported
/// success was undone forty-one seconds later — so the last step is printed as an instruction
/// for the person to run when the client is closed.
/// </summary>
public static class Program
{
    /// <summary>SPEC §11: zero on success, non-zero on a refusal.</summary>
    private const int Success = 0;

    private const int Refused = 1;

    private static readonly Encoding OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    public static int Main(string[] args)
    {
        Console.OutputEncoding = OutputEncoding;

        try
        {
            return Run(args);
        }
        catch (InvalidOperationException refusal)
        {
            // Every refusal below is a sentence a person can act on. A stack trace here would be
            // the installer telling somebody to read our source.
            Console.Error.WriteLine(refusal.Message);
            return Refused;
        }
    }

    private static int Run(IReadOnlyList<string> args)
    {
        if (args.Count > 0 && string.Equals(args[0], "uninstall", StringComparison.Ordinal))
        {
            return Remove(args);
        }

        var platform = HostSystem.Current;
        var root = Argument(args, "--to") ?? InstallPaths.Root(platform);

        // Its own folder by default: the thing being installed is the build this program was
        // shipped beside, and asking a person to name it again is asking them to get it wrong.
        var from = Argument(args, "--from") ?? Folder();

        if (string.Equals(
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(from)),
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)),
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"'{from}' is already the installation folder — there is nothing to copy");
        }

        if (!InstallPaths.Writable(root))
        {
            throw new InvalidOperationException(
                $"'{root}' cannot be written by this process — run this from an elevated prompt "
                + "(Windows: «Запуск от имени администратора»; macOS and Linux: sudo)");
        }

        var written = ProductCopy.Copy(from, root);

        // The settings live with the data and not with the programs (SPEC §2): an update
        // replaces the folder the binaries are in, and the file holding the token must not be in
        // the way of that.
        var settings = CachePaths.SettingsFile(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));

        var fresh = SettingsTemplate.WriteIfAbsent(settings);

        Console.WriteLine($"установлено в {root}: файлов {written.Count}");
        Console.WriteLine(fresh
            ? $"настройки написаны: {settings}"
            : $"настройки уже есть, не тронуты: {settings}");

        if (fresh)
        {
            Console.WriteLine();
            Console.WriteLine("впишите в них token — без него клиент не стартует;");
            Console.WriteLine("My Account -> Personal Access Tokens в Rocket.Chat.");
        }

        // docs/bugs/19: a skill that lives in the project folder does not exist for the session
        // that needs it, and the sessions that need these are opened somewhere else entirely.
        var skills = SkillLayout.Install(Home());

        Console.WriteLine(skills.Count > 0
            ? $"скиллы разложены в {SkillLayout.FolderUnder(Home())}: {skills.Count} из {SkillLayout.Names.Count}"
            : $"скиллы уже на месте, не тронуты: {SkillLayout.FolderUnder(Home())}");

        // The autostart is registered by the watcher itself, started from where it now lives:
        // the command writes the path of the process that runs it (SPEC §2), so asking the
        // installed binary is the only way to register the installed binary. It also keeps this
        // program from referencing the watcher, whose Windows build would not fit here.
        if (Flag(args, "--no-autostart"))
        {
            Console.WriteLine("автозапуск не трогали — попросили не трогать");
        }
        else
        {
            var watcher = ProductCopy.Find(root, "rocket-watcher")!;
            var autostart = Started(watcher, "install");

            Console.WriteLine(autostart == 0
                ? "автозапуск при логине зарегистрирован"
                : $"автозапуск зарегистрировать не вышло (код {autostart}) — «{watcher}» install скажет почему");
        }

        Console.WriteLine();
        Console.WriteLine("дальше — регистрация MCP-сервера, и её делает человек:");
        Console.WriteLine("  1. закрыть Claude Desktop и консольные сессии Claude Code");
        Console.WriteLine($"  2. \"{Path.Combine(root, "rocket-reader")}\" install");
        Console.WriteLine("  3. запустить Claude Desktop");
        Console.WriteLine();
        Console.WriteLine("клиент держит свой конфиг в памяти и переписывает его при выходе,");
        Console.WriteLine("поэтому запись на работающем клиенте пропадает — это замерено.");

        return Success;
    }

    /// <summary>
    /// <c>rocket-setup uninstall</c> — the skills taken back, the autostart unregistered and the
    /// data removed.
    ///
    /// The data goes by default, and that is the user's decision, stated plainly: software that
    /// leaves its things behind after being told to go is the habit this product will not have.
    /// What it leaves is what it did not write — a skill somebody edited, and the install folder
    /// itself, which cannot be deleted by a program running out of it.
    ///
    /// <c>--keep-data</c> keeps the cache, the log and <c>settings.ini</c>. Worth having because
    /// the token lives there and a person reinstalling tomorrow would rather not reissue it —
    /// but it is the exception you ask for, not the default you get.
    /// </summary>
    private static int Remove(IReadOnlyList<string> args)
    {
        var (removed, kept) = SkillLayout.Uninstall(Home());

        Console.WriteLine($"скиллы сняты: {removed.Count} из {SkillLayout.Names.Count}");

        foreach (var mine in kept)
        {
            Console.WriteLine($"  оставлен, потому что изменён вами: {mine}");
        }

        var root = InstallPaths.Root(HostSystem.Current);

        if (ProductCopy.Find(root, "rocket-watcher") is { } watcher)
        {
            var code = Started(watcher, "uninstall");
            Console.WriteLine(code == 0 ? "автозапуск снят" : $"автозапуск снять не вышло (код {code})");
        }

        var data = CachePaths.ProductRoot(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));

        if (Flag(args, "--keep-data"))
        {
            Console.WriteLine($"данные оставлены, как просили: {data}");
        }
        else if (Directory.Exists(data))
        {
            var files = Directory.GetFiles(data, "*", SearchOption.AllDirectories);
            var bytes = files.Sum(file => new FileInfo(file).Length);

            try
            {
                Directory.Delete(data, recursive: true);
            }
            catch (IOException held)
            {
                // Something is still running out of that folder — the database is the usual one.
                // Said as a refusal rather than swallowed: a half-removed data root is worse
                // than one that is plainly still there.
                throw new InvalidOperationException(
                    $"не вышло убрать {data}: {held.Message.TrimEnd('.')}. "
                    + "Закройте вотчер и клиент и повторите; --keep-data оставит данные на месте");
            }

            Console.WriteLine(
                $"данные убраны: {data} — файлов {files.Length}, "
                + $"{(bytes / 1024d / 1024d).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)} МБ");
        }

        Console.WriteLine();
        Console.WriteLine("остальное — руками, и намеренно:");
        Console.WriteLine("  - регистрацию MCP снимает «rocket-reader uninstall» при закрытом клиенте");
        Console.WriteLine($"  - папку {root} можно удалить, когда ничего из неё не запущено:");
        Console.WriteLine("    программа, лежащая в ней, не может стереть саму себя");

        return Success;
    }

    /// <summary>
    /// One of the installed programs, run to completion, with its exit code. Its output goes
    /// straight to ours: the thing it has to say is said better by it than retold by us.
    /// </summary>
    private static int Started(string program, string verb)
    {
        using var process = System.Diagnostics.Process.Start(
            new System.Diagnostics.ProcessStartInfo(program, verb) { UseShellExecute = false })
            ?? throw new InvalidOperationException($"'{program}' could not be started");

        process.WaitForExit();

        return process.ExitCode;
    }

    /// <summary>
    /// The person's home folder, where their own skills live. Taken from the environment and not
    /// from a setting: this is the one place a client looks, on all three systems.
    /// </summary>
    private static string Home() =>
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>The folder this program is running from — where its own build was shipped.</summary>
    private static string Folder() =>
        Path.GetDirectoryName(Environment.ProcessPath)
        ?? throw new InvalidOperationException(
            "the path of the running installer is not known, so there is nothing to copy from");

    /// <summary>
    /// <c>--name value</c>, the same shape the other two binaries take (SPEC §11). An unknown
    /// word is refused rather than ignored: an installer that silently installed somewhere else
    /// than asked is the worst kind of quiet.
    /// </summary>
    private static string? Argument(IReadOnlyList<string> args, string name)
    {
        for (var at = 0; at < args.Count; at++)
        {
            if (!args[at].StartsWith("--", StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"unexpected word '{args[at]}': arguments are given as --name value");
            }

            if (Flags.Contains(args[at], StringComparer.Ordinal))
            {
                continue;
            }

            if (at + 1 == args.Count)
            {
                throw new InvalidOperationException($"argument '{args[at]}' was given without a value");
            }

            if (string.Equals(args[at], name, StringComparison.Ordinal))
            {
                return args[at + 1];
            }

            at++;
        }

        return null;
    }

    /// <summary>The switches that take no value, so the parse above knows not to eat the next word.</summary>
    private static IReadOnlyList<string> Flags { get; } = ["--no-autostart", "--keep-data"];

    private static bool Flag(IReadOnlyList<string> args, string name) =>
        args.Contains(name, StringComparer.Ordinal);
}

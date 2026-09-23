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

        Console.WriteLine();
        Console.WriteLine("дальше — регистрация MCP-сервера, и её делает человек:");
        Console.WriteLine("  1. закрыть Claude Desktop полностью");
        Console.WriteLine($"  2. \"{Path.Combine(root, "rocket-reader")}\" install");
        Console.WriteLine("  3. запустить Claude Desktop");
        Console.WriteLine();
        Console.WriteLine("клиент держит свой конфиг в памяти и переписывает его при выходе,");
        Console.WriteLine("поэтому запись на работающем клиенте пропадает — это замерено.");

        return Success;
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
}

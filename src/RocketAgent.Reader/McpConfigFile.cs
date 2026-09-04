using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RocketAgent.Reader;

/// <summary>
/// One entry added to, or taken out of, another application's configuration file (SPEC §11.1).
///
/// Everything here is about not damaging that file. It is not ours: other MCP servers live in
/// it, Claude Desktop keeps its own settings beside them in the same object, and a user who
/// loses either to this command will never run it again. So the rules are merge and never
/// replace; round-trip the tree instead of rebuilding it from what we think is in there; write
/// through a staging file, because a half-written config stops <b>every</b> server in it and not
/// only ours; and refuse, naming the file, rather than repair a shape we do not recognise.
/// </summary>
public static class McpConfigFile
{
    /// <summary>
    /// UTF-8 with no byte order mark. Both applications write their file that way, and a mark
    /// introduced by us would be a change to the first line of a file we came to add one key to.
    /// </summary>
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>
    /// Adds the entry, keeping everything else exactly as it was. Idempotent (SPEC §11.1): a
    /// second run finds the entry it would write already there and does not touch the file at
    /// all, so registering twice cannot duplicate anything or move a byte.
    /// </summary>
    public static McpRegistrationReport Install(
        McpHost host,
        string serverName,
        string executablePath,
        bool debug = false)
    {
        var folder = Path.GetDirectoryName(host.ConfigPath)!;

        // The application's own folder is how we know it is installed. We make the config file,
        // never the folder: creating %APPDATA%\Claude for an application nobody has would be
        // litter that reads as a broken install.
        if (!Directory.Exists(folder))
        {
            return Report(
                host,
                McpRegistrationOutcome.Absent,
                $"'{folder}' is not there, so {host.Name} is not installed for this user");
        }

        if (!TryLoad(host, out var root, out var layout, out var refusal))
        {
            return Report(host, McpRegistrationOutcome.Refused, refusal);
        }

        if (!TryServers(host, root, out var servers, out refusal))
        {
            return Report(host, McpRegistrationOutcome.Refused, refusal);
        }

        var wanted = Entry(host, executablePath, debug);

        // Nothing to do is nothing written. The alternative — rewriting an identical tree — would
        // reformat the file on every run of a command whose whole promise is that it changes one
        // key.
        if (JsonNode.DeepEquals(servers[serverName], wanted))
        {
            return Report(host, McpRegistrationOutcome.Unchanged, host.ConfigPath);
        }

        servers[serverName] = wanted;

        return TryWrite(host, layout.Render(root), out refusal)
            ? Report(host, McpRegistrationOutcome.Registered, host.ConfigPath)
            : Report(host, McpRegistrationOutcome.Refused, refusal);
    }

    /// <summary>
    /// Takes out exactly the entry <see cref="Install"/> put in, and leaves the file otherwise
    /// byte-comparable. Nothing of ours in there is the state the caller asked for and not an
    /// error — the same idempotence the watcher's <c>uninstall</c> has (SPEC §11).
    ///
    /// The map of servers stays behind even when it empties: that key is the application's, and
    /// <c>uninstall</c> removes what <c>install</c> added.
    /// </summary>
    public static McpRegistrationReport Remove(McpHost host, string serverName)
    {
        if (!File.Exists(host.ConfigPath))
        {
            return Report(
                host,
                McpRegistrationOutcome.NothingToRemove,
                $"there is no '{host.ConfigPath}'");
        }

        if (!TryLoad(host, out var root, out var layout, out var refusal))
        {
            return Report(host, McpRegistrationOutcome.Refused, refusal);
        }

        // A file that holds no map at all holds no entry of ours, and adding one on the way out
        // would be this command leaving more behind than it found.
        if (!root.ContainsKey(host.ServersKey))
        {
            return Report(host, McpRegistrationOutcome.NothingToRemove, host.ConfigPath);
        }

        if (!TryServers(host, root, out var servers, out refusal))
        {
            // Not "nothing to remove": we cannot read the map, so we cannot say our entry is not
            // in it, and answering zero would be a promise we did not check (SPEC §11.1).
            return Report(host, McpRegistrationOutcome.Refused, refusal);
        }

        if (!servers.Remove(serverName))
        {
            return Report(host, McpRegistrationOutcome.NothingToRemove, host.ConfigPath);
        }

        return TryWrite(host, layout.Render(root), out refusal)
            ? Report(host, McpRegistrationOutcome.Removed, host.ConfigPath)
            : Report(host, McpRegistrationOutcome.Refused, refusal);
    }

    /// <summary>
    /// The registration as text, for a human to paste when we decline to touch his file. It is
    /// built from the same <see cref="Entry"/> the write uses: a snippet assembled separately
    /// would be advice to install something other than what the command installs.
    /// </summary>
    public static string Snippet(
        McpHost host,
        string serverName,
        string executablePath,
        bool debug = false) =>
        JsonLayout.Default.Render(
            new JsonObject
            {
                [host.ServersKey] = new JsonObject { [serverName] = Entry(host, executablePath, debug) },
            });

    /// <summary>
    /// The one shape of the registration (SPEC §11.1): the absolute path of the running
    /// executable and the word that raises its MCP transport. Not a guessed path and not a
    /// launcher — the client starts this binary directly.
    /// </summary>
    private static JsonObject Entry(McpHost host, string executablePath, bool debug)
    {
        var entry = new JsonObject();

        // First, where it is written at all: VS Code puts `type` before `command` in everything
        // it writes itself, and matching that keeps our entry from looking pasted in.
        if (host.TransportType is { } transport)
        {
            entry["type"] = transport;
        }

        entry["command"] = executablePath;
        // SPEC §11.1: the debug registration asks the server it starts for the diagnostic
        // tools. The flag lives here and not in a setting, because it is the registration that
        // decides which of the two servers this entry is.
        entry["args"] = debug
            ? new JsonArray(McpStdioServer.Verb, McpStdioServer.DebugFlag)
            : new JsonArray(McpStdioServer.Verb);

        return entry;
    }

    /// <summary>
    /// The file as a tree, plus the layout to write it back in. A file that is not there yet is
    /// an empty object in the default layout — the ordinary first install, and the only case
    /// where we invent formatting rather than keep it.
    /// </summary>
    private static bool TryLoad(
        McpHost host,
        out JsonObject root,
        out JsonLayout layout,
        out string refusal)
    {
        root = new JsonObject();
        layout = JsonLayout.Default;
        refusal = string.Empty;

        if (!File.Exists(host.ConfigPath))
        {
            return true;
        }

        string text;

        try
        {
            text = File.ReadAllText(host.ConfigPath, Utf8);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            refusal = $"'{host.ConfigPath}' could not be read: {failure.Message}";
            return false;
        }

        layout = JsonLayout.Detect(text);

        JsonNode? parsed;

        try
        {
            // Strict on purpose. Comments and trailing commas are legal in VS Code's mcp.json and
            // survive a lenient parse — but they do not survive being written back out, and
            // deleting the notes a human left in his own config is not something a command that
            // adds one key gets to do.
            parsed = JsonNode.Parse(text);
        }
        catch (JsonException failure)
        {
            refusal = Lenient(text)
                ? $"'{host.ConfigPath}' is JSON with comments or trailing commas in it, and "
                    + "rewriting it would drop them — add the entry by hand:"
                : $"'{host.ConfigPath}' is not valid JSON ({failure.Message}) — it was left alone";
            return false;
        }

        if (parsed is not JsonObject document)
        {
            refusal = $"'{host.ConfigPath}' does not hold a JSON object at the top level, "
                + "which is not a shape this command knows how to add to";
            return false;
        }

        root = document;
        return true;
    }

    /// <summary>
    /// Whether the text is JSON once comments and trailing commas are allowed — which is how a
    /// file we merely cannot round-trip is told apart from a file that is broken. The two get
    /// different sentences because they need different things done to them.
    /// </summary>
    private static bool Lenient(string text)
    {
        try
        {
            using var document = JsonDocument.Parse(
                text,
                new JsonDocumentOptions
                {
                    CommentHandling = JsonCommentHandling.Skip,
                    AllowTrailingCommas = true,
                });

            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// The map of servers, created on the spot when the key is absent. A key that is there but
    /// holds something other than an object is a refusal: replacing it would throw away whatever
    /// the user or the application meant by it (SPEC §11.1).
    /// </summary>
    private static bool TryServers(
        McpHost host,
        JsonObject root,
        out JsonObject servers,
        out string refusal)
    {
        refusal = string.Empty;

        if (!root.TryGetPropertyValue(host.ServersKey, out var existing))
        {
            servers = new JsonObject();
            root[host.ServersKey] = servers;
            return true;
        }

        if (existing is not JsonObject map)
        {
            servers = new JsonObject();
            refusal = $"'{host.ServersKey}' in '{host.ConfigPath}' is not a JSON object, "
                + "so this command cannot tell what is registered there";
            return false;
        }

        servers = map;
        return true;
    }

    /// <summary>
    /// The write of SPEC §11.1: a staging file beside the target, then a move into place. A
    /// process killed halfway leaves the temporary file and not a truncated config — and a
    /// truncated config is worse than none at all, because the client then fails to start every
    /// server listed in it.
    /// </summary>
    private static bool TryWrite(McpHost host, string text, out string refusal)
    {
        refusal = string.Empty;

        var staging = host.ConfigPath
            + ".new-"
            + Environment.ProcessId.ToString(CultureInfo.InvariantCulture);

        try
        {
            File.WriteAllText(staging, text, Utf8);
            File.Move(staging, host.ConfigPath, overwrite: true);
            return true;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            SafeDelete(staging);
            refusal = $"'{host.ConfigPath}' could not be written: {failure.Message}";
            return false;
        }
    }

    /// <summary>
    /// The staging file on the way out. A temporary file that could not be removed is litter,
    /// not a reason to replace the refusal already on its way up with a second one.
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

    private static McpRegistrationReport Report(
        McpHost host,
        McpRegistrationOutcome outcome,
        string detail) =>
        new() { Host = host, Outcome = outcome, Detail = detail };
}

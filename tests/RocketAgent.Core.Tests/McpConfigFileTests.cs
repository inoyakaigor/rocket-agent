using System.Text.Json;
using System.Text.Json.Nodes;
using RocketAgent.Core.Tests.Fakes;
using RocketAgent.Reader;

namespace RocketAgent.Core.Tests;

/// <summary>
/// SPEC §11.1 — the part of <c>rocket-reader install</c> that writes into somebody else's
/// configuration file. Everything asserted here is about not damaging that file: other servers
/// survive, keys we do not understand survive, a file we cannot round-trip is refused rather
/// than repaired, and a file we did not change keeps its bytes.
///
/// The folder is a throwaway one (<see cref="TempDataRoot"/>): no test reads or writes the real
/// <c>%APPDATA%\Claude</c>.
/// </summary>
public sealed class McpConfigFileTests
{
    private const string Executable = "/opt/rocket/rocket-reader";

    /// <summary>What Claude Desktop's own file looks like: our map beside keys that are not ours.</summary>
    private static readonly string Existing = string.Join(
        '\n',
        "{",
        "  \"mcpServers\": {",
        "    \"chrome-devtools\": {",
        "      \"command\": \"cmd\"",
        "    }",
        "  },",
        "  \"coworkUserFilesPath\": \"C:/somewhere\",",
        "  \"preferences\": {",
        "    \"launchPreviewStorage\": \"shared\"",
        "  }",
        "}",
        string.Empty);

    /// <summary>
    /// The application is there, its config is not yet — the ordinary first install. The file is
    /// ours to create; the application's own folder is not (see
    /// <see cref="AnApplicationThatIsNotInstalledIsLeftAlone"/>).
    /// </summary>
    [Fact]
    public void InstallWritesTheEntryWhenTheFileIsNotThereYet()
    {
        using var root = new TempDataRoot();
        var host = Fresh(root);

        var report = McpConfigFile.Install(host, McpRegistrationCommand.ServerName, Executable);

        Assert.Equal(McpRegistrationOutcome.Registered, report.Outcome);
        Assert.NotNull(Entry(host));
    }

    /// <summary>
    /// SPEC §11.1: the absolute path of the running executable plus <c>mcp</c>. A guessed path,
    /// or the transport argument left off, gives the client a server that never starts.
    /// </summary>
    [Fact]
    public void RegistrationPointsAtThisExecutableWithTheMcpArgument()
    {
        using var root = new TempDataRoot();
        var host = Fresh(root);

        McpConfigFile.Install(host, McpRegistrationCommand.ServerName, Executable);
        var entry = Entry(host)!;

        Assert.Equal(Executable, (string?)entry["command"]);
        Assert.Equal(["mcp"], entry["args"]!.AsArray().Select(argument => (string?)argument));
    }

    /// <summary>
    /// VS Code names the transport in the entry and Claude Desktop does not (SPEC §11.1) — the
    /// difference is in the host, so it has to survive the write.
    /// </summary>
    [Fact]
    public void VsCodeEntryCarriesTheTransportAndClaudeDesktopDoesNot()
    {
        using var root = new TempDataRoot();
        var code = Fresh(root, McpHosts.VsCodeName);
        var desktop = Fresh(root);

        McpConfigFile.Install(code, McpRegistrationCommand.ServerName, Executable);
        McpConfigFile.Install(desktop, McpRegistrationCommand.ServerName, Executable);

        Assert.Equal("stdio", (string?)Entry(code)!["type"]);
        Assert.Null(Entry(desktop)!["type"]);
    }

    /// <summary>
    /// The rule the whole command stands on (SPEC §11.1): other MCP servers live in that file,
    /// and a user who loses them will never run this command again.
    /// </summary>
    [Fact]
    public void InstallKeepsTheOtherServersThatWereAlreadyThere()
    {
        using var root = new TempDataRoot();
        var host = Written(root, Existing);

        McpConfigFile.Install(host, McpRegistrationCommand.ServerName, Executable);

        Assert.NotNull(Servers(host)["chrome-devtools"]);
    }

    /// <summary>
    /// And the keys that are none of our business survive too. Claude Desktop keeps its own
    /// settings beside <c>mcpServers</c> in that same file (SPEC §11.1), so a rewrite built out
    /// of what we think the file contains would take them with it.
    /// </summary>
    [Fact]
    public void InstallKeepsTopLevelKeysItDoesNotUnderstand()
    {
        using var root = new TempDataRoot();
        var host = Written(root, Existing);

        McpConfigFile.Install(host, McpRegistrationCommand.ServerName, Executable);
        var config = Read(host);

        Assert.Equal("C:/somewhere", (string?)config["coworkUserFilesPath"]);
        Assert.NotNull(config["preferences"]);
    }

    /// <summary>Ordering is formatting too: the file comes back in the order it was read.</summary>
    [Fact]
    public void InstallKeepsThePropertyOrderOfTheFile()
    {
        using var root = new TempDataRoot();
        var host = Written(root, Existing);

        McpConfigFile.Install(host, McpRegistrationCommand.ServerName, Executable);

        Assert.Equal(
            ["mcpServers", "coworkUserFilesPath", "preferences"],
            Read(host).Select(pair => pair.Key));
    }

    /// <summary>
    /// Registering twice must be safe and must not duplicate anything (SPEC §11.1). The second
    /// run does not even write: the file it would produce is the file that is already there.
    /// </summary>
    [Fact]
    public void SecondInstallLeavesTheFileByteForByte()
    {
        using var root = new TempDataRoot();
        var host = Written(root, Existing);

        McpConfigFile.Install(host, McpRegistrationCommand.ServerName, Executable);
        var after = File.ReadAllBytes(host.ConfigPath);
        var report = McpConfigFile.Install(host, McpRegistrationCommand.ServerName, Executable);

        Assert.Equal(McpRegistrationOutcome.Unchanged, report.Outcome);
        Assert.Equal(after, File.ReadAllBytes(host.ConfigPath));
    }

    /// <summary>
    /// SPEC §11.1: <c>uninstall</c> removes exactly what <c>install</c> added and leaves the file
    /// otherwise byte-comparable. The file used here is written with four-space indentation and
    /// CRLF — the way VS Code writes one — so the assertion covers the layout as well as the tree.
    /// </summary>
    [Fact]
    public void InstallFollowedByUninstallLeavesTheFileAsItWas()
    {
        using var root = new TempDataRoot();
        var text = string.Join(
            "\r\n",
            "{",
            "    \"servers\": {",
            "        \"codebase-memory-mcp\": {",
            "            \"type\": \"stdio\",",
            "            \"command\": \"C:/Program Files/codebase-memory-mcp.exe\"",
            "        }",
            "    }",
            "}",
            string.Empty);
        var host = Written(root, text, McpHosts.VsCodeName);

        McpConfigFile.Install(host, McpRegistrationCommand.ServerName, Executable);
        McpConfigFile.Remove(host, McpRegistrationCommand.ServerName);

        Assert.Equal(text, File.ReadAllText(host.ConfigPath));
    }

    /// <summary>SPEC §11.1: only our entry goes, and the others stay.</summary>
    [Fact]
    public void UninstallRemovesOnlyOurEntry()
    {
        using var root = new TempDataRoot();
        var host = Written(root, Existing);

        McpConfigFile.Install(host, McpRegistrationCommand.ServerName, Executable);
        var report = McpConfigFile.Remove(host, McpRegistrationCommand.ServerName);

        Assert.Equal(McpRegistrationOutcome.Removed, report.Outcome);
        Assert.Null(Servers(host)[McpRegistrationCommand.ServerName]);
        Assert.NotNull(Servers(host)["chrome-devtools"]);
    }

    /// <summary>
    /// An entry that is not there is the state the caller asked for and not an error — the same
    /// idempotence the watcher's <c>uninstall</c> has (SPEC §11) — and the file is not touched.
    /// </summary>
    [Fact]
    public void UninstallOfSomethingNeverRegisteredLeavesTheFileByteForByte()
    {
        using var root = new TempDataRoot();
        var host = Written(root, Existing);

        var report = McpConfigFile.Remove(host, McpRegistrationCommand.ServerName);

        Assert.Equal(McpRegistrationOutcome.NothingToRemove, report.Outcome);
        Assert.Equal(Existing, File.ReadAllText(host.ConfigPath));
    }

    /// <summary>
    /// The map itself stays behind even when it empties out: <c>uninstall</c> removes what
    /// <c>install</c> added, and the key that holds the servers is the application's, not ours.
    /// </summary>
    [Fact]
    public void UninstallLeavesTheServersMapBehindWhenItEmpties()
    {
        using var root = new TempDataRoot();
        var host = Fresh(root);

        McpConfigFile.Install(host, McpRegistrationCommand.ServerName, Executable);
        McpConfigFile.Remove(host, McpRegistrationCommand.ServerName);

        Assert.Empty(Servers(host));
    }

    /// <summary>
    /// A file with comments in it is a file we cannot round-trip: the tree survives a parse that
    /// skips them, the comments do not. SPEC §11.1 would rather hand the human the snippet than
    /// silently delete the notes he wrote in his own config.
    /// </summary>
    [Fact]
    public void AFileWithCommentsIsRefusedRatherThanRewritten()
    {
        using var root = new TempDataRoot();
        var text = string.Join(
            '\n',
            "{",
            "  // the memory server, added by hand",
            "  \"servers\": {}",
            "}",
            string.Empty);
        var host = Written(root, text, McpHosts.VsCodeName);

        var report = McpConfigFile.Install(host, McpRegistrationCommand.ServerName, Executable);

        Assert.Equal(McpRegistrationOutcome.Refused, report.Outcome);
        Assert.Equal(text, File.ReadAllText(host.ConfigPath));
    }

    /// <summary>
    /// SPEC §11.1: a refusal names the file and what was wrong with it. "It did not work" is not
    /// something a human can act on.
    /// </summary>
    [Fact]
    public void ARefusalNamesTheFile()
    {
        using var root = new TempDataRoot();
        var host = Written(root, "{ this is not json");

        var report = McpConfigFile.Install(host, McpRegistrationCommand.ServerName, Executable);

        Assert.Equal(McpRegistrationOutcome.Refused, report.Outcome);
        Assert.Contains(host.ConfigPath, report.Detail, StringComparison.Ordinal);
    }

    /// <summary>Broken JSON is refused, never repaired (SPEC §11.1).</summary>
    [Fact]
    public void InvalidJsonIsRefusedAndLeftAlone()
    {
        using var root = new TempDataRoot();
        const string text = "{ this is not json";
        var host = Written(root, text);

        McpConfigFile.Install(host, McpRegistrationCommand.ServerName, Executable);

        Assert.Equal(text, File.ReadAllText(host.ConfigPath));
    }

    /// <summary>
    /// A root that is not an object, or a servers key that is not one, is a file shaped in a way
    /// we do not understand — and the answer is to stop, not to overwrite it (SPEC §11.1).
    /// </summary>
    [Theory]
    [InlineData("[1, 2, 3]")]
    [InlineData("\"just a string\"")]
    [InlineData("{ \"mcpServers\": 5 }")]
    [InlineData("{ \"mcpServers\": [] }")]
    public void AFileShapedUnexpectedlyIsRefused(string text)
    {
        using var root = new TempDataRoot();
        var host = Written(root, text);

        var report = McpConfigFile.Install(host, McpRegistrationCommand.ServerName, Executable);

        Assert.Equal(McpRegistrationOutcome.Refused, report.Outcome);
        Assert.Equal(text, File.ReadAllText(host.ConfigPath));
    }

    /// <summary>
    /// An empty file is what a half-finished edit leaves behind, and it parses as nothing at all.
    /// It is refused like any other shape we do not recognise rather than quietly replaced.
    /// </summary>
    [Fact]
    public void AnEmptyFileIsRefused()
    {
        using var root = new TempDataRoot();
        var host = Written(root, string.Empty);

        Assert.Equal(
            McpRegistrationOutcome.Refused,
            McpConfigFile.Install(host, McpRegistrationCommand.ServerName, Executable).Outcome);
    }

    /// <summary>
    /// The application's own folder is the sign that it is installed. We make the config file,
    /// never the folder: creating <c>%APPDATA%\Claude</c> for an application nobody has would be
    /// litter that looks like a broken install (SPEC §11.1).
    /// </summary>
    [Fact]
    public void AnApplicationThatIsNotInstalledIsLeftAlone()
    {
        using var root = new TempDataRoot();
        var host = McpHosts.For(HostPlatform.Windows, root.Root, root.Root).Single(each => each.Name == McpHosts.ClaudeDesktopName);

        var report = McpConfigFile.Install(host, McpRegistrationCommand.ServerName, Executable);

        Assert.Equal(McpRegistrationOutcome.Absent, report.Outcome);
        Assert.False(Directory.Exists(Path.GetDirectoryName(host.ConfigPath)!));
    }

    /// <summary>
    /// The write goes through a staging file and a move (SPEC §11.1): a half-written config is
    /// worse than none, because the client then fails to start every server in it and not only
    /// ours. What is observable afterwards is that nothing was left beside the config.
    /// </summary>
    [Fact]
    public void NothingIsLeftBesideTheConfigAfterAWrite()
    {
        using var root = new TempDataRoot();
        var host = Written(root, Existing);

        McpConfigFile.Install(host, McpRegistrationCommand.ServerName, Executable);

        Assert.Equal(
            [Path.GetFileName(host.ConfigPath)],
            Directory.EnumerateFiles(Path.GetDirectoryName(host.ConfigPath)!).Select(Path.GetFileName));
    }

    /// <summary>
    /// The snippet a human is handed when his file cannot be rewritten has to be the very entry
    /// the command would have written, or it is advice to install something else.
    /// </summary>
    [Fact]
    public void TheSnippetHoldsTheSameEntryTheWriteWouldHave()
    {
        using var root = new TempDataRoot();
        var host = Fresh(root);

        McpConfigFile.Install(host, McpRegistrationCommand.ServerName, Executable);
        var snippet = McpConfigFile.Snippet(host, McpRegistrationCommand.ServerName, Executable);
        var parsed = JsonNode.Parse(snippet)!.AsObject();

        Assert.Equal(
            Entry(host)!.ToJsonString(),
            parsed[host.ServersKey]![McpRegistrationCommand.ServerName]!.ToJsonString());
    }

    /// <summary>
    /// docs/bugs/25 — the console client's config is a file in the home folder, and the home
    /// folder is always there. Without a marker of its own, an install would write
    /// <c>~/.claude.json</c> on a machine where the client was never installed: a config file for
    /// nobody, in the one folder a person is sure to look at.
    /// </summary>
    [Fact]
    public void AConsoleClientThatIsNotInstalledGetsNoConfigWritten()
    {
        using var root = new TempDataRoot();
        var host = ConsoleClient(root);
        Directory.CreateDirectory(root.Root);

        var report = McpConfigFile.Install(host, McpRegistrationCommand.ServerName, Executable);

        Assert.Equal(McpRegistrationOutcome.Absent, report.Outcome);
        Assert.False(File.Exists(host.ConfigPath));
    }

    /// <summary>
    /// And with the client's own folder there, the entry lands in the top-level map while every
    /// other key of that file is left exactly as it was. The real file is 76 KB of the client's
    /// own state — sessions, projects, counters — and it is the same round-trip merge that keeps
    /// it, so this test stands in for all of it with the two keys that matter.
    /// </summary>
    [Fact]
    public void AnInstalledConsoleClientKeepsEverythingElseInItsFile()
    {
        using var root = new TempDataRoot();
        var host = ConsoleClient(root);
        Directory.CreateDirectory(host.InstalledMarker);
        File.WriteAllText(
            host.ConfigPath,
            """{"numStartups": 50, "projects": {"/work": {"mcpServers": {}}}}""");

        var report = McpConfigFile.Install(host, McpRegistrationCommand.ServerName, Executable);
        var written = Read(host);

        Assert.Equal(McpRegistrationOutcome.Registered, report.Outcome);
        Assert.NotNull(Entry(host));
        Assert.Equal(50, (int)written["numStartups"]!);

        // The per-folder map is untouched: a registration written there would exist for one
        // checkout and vanish the moment the person opened a session anywhere else.
        Assert.Empty(written["projects"]!["/work"]!["mcpServers"]!.AsObject());
    }

    /// <summary>The console host, with nothing on disk yet — not even the home folder.</summary>
    private static McpHost ConsoleClient(TempDataRoot root) =>
        McpHosts.For(HostPlatform.Windows, Path.Combine(root.Root, "appdata"), root.Root)
            .Single(each => each.Name == McpHosts.ClaudeCodeName);

    /// <summary>A host whose folder exists, with no config file in it yet.</summary>
    private static McpHost Fresh(TempDataRoot root, string name = McpHosts.ClaudeDesktopName)
    {
        var host = McpHosts.For(HostPlatform.Windows, root.Root, root.Root).Single(each => each.Name == name);
        Directory.CreateDirectory(Path.GetDirectoryName(host.ConfigPath)!);
        return host;
    }

    /// <summary>A host whose config file is already there, holding the given text.</summary>
    private static McpHost Written(TempDataRoot root, string text, string name = McpHosts.ClaudeDesktopName)
    {
        var host = Fresh(root, name);
        File.WriteAllText(host.ConfigPath, text);
        return host;
    }

    private static JsonObject Read(McpHost host) =>
        JsonNode.Parse(File.ReadAllText(host.ConfigPath), documentOptions: new JsonDocumentOptions())!.AsObject();

    private static JsonObject Servers(McpHost host) => Read(host)[host.ServersKey]!.AsObject();

    private static JsonObject? Entry(McpHost host) =>
        Servers(host)[McpRegistrationCommand.ServerName]?.AsObject();
}

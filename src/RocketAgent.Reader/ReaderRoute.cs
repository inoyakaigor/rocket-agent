namespace RocketAgent.Reader;

/// <summary>
/// Which of the two surfaces of SPEC §1 the command line asks for. The word <c>mcp</c> is the
/// transport and not an operation, so it is not one of the commands: everything else is a CLI
/// command, including nothing at all, which the CLI answers by explaining itself.
/// </summary>
public enum ReaderRoute
{
    /// <summary><c>rocket-reader &lt;команда&gt;</c> — the operations as a CLI.</summary>
    Cli,

    /// <summary><c>rocket-reader mcp</c> — an MCP server over stdio.</summary>
    Mcp,
}

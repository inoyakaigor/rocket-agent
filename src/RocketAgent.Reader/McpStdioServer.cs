using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace RocketAgent.Reader;

/// <summary>
/// The transport of <c>rocket-reader mcp</c> (SPEC §1): a real MCP server over stdio, raised by
/// Claude Desktop or VS Code and killed by them at close, so no extra long-lived process
/// appears. It is a seam and not a second surface — everything it announces comes from
/// <see cref="McpSurface.Tools"/>, because a list the SDK holds separately would drift from the
/// one the core can serve.
/// </summary>
public static class McpStdioServer
{
    /// <summary>
    /// The word that raises this transport. Named here, beside the transport itself, because
    /// <c>rocket-reader install</c> writes it into somebody else's configuration file as the
    /// argument the client will start us with (SPEC §11.1) — a registration spelled from a
    /// second copy of the word would be a server that comes up as a CLI run and answers nothing.
    /// </summary>
    public const string Verb = "mcp";

    /// <summary>
    /// The switch that opens the diagnostic tools (SPEC §11.1). Given on the command line and
    /// never as a tool call: an agent reads message text other people wrote, and it cannot
    /// rewrite its own arguments — so which tools exist is decided by the human who wrote the
    /// registration, and the read-only promise of §11 holds by construction rather than by
    /// review. A tool that turned the others on would make that promise a matter of attention.
    /// </summary>
    public const string DebugFlag = "--debug";

    /// <summary>
    /// What the SDK server announces to the client, built out of <see cref="McpSurface.Tools"/>
    /// and out of nothing else.
    /// </summary>
    public static McpServerOptions Options(McpSurface surface)
    {
        var tools = new McpServerPrimitiveCollection<McpServerTool>(StringComparer.Ordinal);

        foreach (var descriptor in surface.Tools)
        {
            tools.Add(new SurfaceTool(surface, descriptor));
        }

        return new McpServerOptions
        {
            ServerInfo = new Implementation { Name = "rocket-reader", Version = "1.0.0" },
            ToolCollection = tools,
        };
    }

    /// <summary>
    /// Serves the surface over stdin/stdout until the client goes away.
    /// </summary>
    public static async Task RunAsync(
        McpSurface surface,
        CancellationToken cancellationToken = default)
    {
        var options = Options(surface);
        await using var transport = new StdioServerTransport(options);
        await using var server = McpServer.Create(transport, options);

        await server.RunAsync(cancellationToken);
    }

    /// <summary>
    /// One announced tool. It holds no name, description or schema of its own: all three are
    /// read off the <see cref="McpToolDescriptor"/> the surface wrote, and the call is handed
    /// straight back to <see cref="McpSurface.InvokeAsync"/>.
    /// </summary>
    private sealed class SurfaceTool : McpServerTool
    {
        private readonly McpSurface _surface;
        private readonly McpToolDescriptor _descriptor;

        public SurfaceTool(McpSurface surface, McpToolDescriptor descriptor)
        {
            _surface = surface;
            _descriptor = descriptor;

            ProtocolTool = new Tool
            {
                Name = descriptor.Name,
                Description = descriptor.Description,
                InputSchema = Schema(descriptor),
            };
        }

        public override Tool ProtocolTool { get; }

        /// <summary>
        /// Nothing. The SDK fills this from the attributes of a method it reflected over, and
        /// this tool is not a method — everything it announces comes off the surface above.
        /// </summary>
        public override IReadOnlyList<object> Metadata => [];

        public override async ValueTask<CallToolResult> InvokeAsync(
            RequestContext<CallToolRequestParams> request,
            CancellationToken cancellationToken = default)
        {
            var result = await _surface.InvokeAsync(
                _descriptor.Name,
                Arguments(request.Params?.Arguments),
                cancellationToken);

            // SPEC §11: a refusal of the core reaches the agent as a tool error and never as an
            // empty success, and the data goes out as structures rather than as rendered text.
            return result.IsError
                ? new CallToolResult
                {
                    IsError = true,
                    Content = [new TextContentBlock { Text = result.ErrorMessage ?? string.Empty }],
                }
                : new CallToolResult { StructuredContent = JsonSerializer.SerializeToElement(result) };
        }

        /// <summary>
        /// The JSON Schema of the tool, spelled out of the surface's own argument list — the
        /// required ones land in <c>required</c>, because an argument the surface demands and
        /// the schema calls optional is a call the agent makes and the core refuses.
        /// </summary>
        private static JsonElement Schema(McpToolDescriptor descriptor)
        {
            var properties = new JsonObject();
            var required = new JsonArray();

            foreach (var argument in descriptor.Arguments)
            {
                properties[argument.Name] = new JsonObject
                {
                    ["type"] = "string",
                    ["description"] = argument.Description,
                };

                if (argument.Required)
                {
                    required.Add(argument.Name);
                }
            }

            var schema = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = properties,
                ["required"] = required,
            };

            return JsonSerializer.SerializeToElement(schema);
        }

        /// <summary>
        /// The call arguments as the surface takes them. Everything is declared as a string in
        /// the schema above, so a client that sends a number anyway is read by its text.
        /// </summary>
        private static IReadOnlyDictionary<string, string?> Arguments(
            IDictionary<string, JsonElement>? arguments)
        {
            var values = new Dictionary<string, string?>(StringComparer.Ordinal);

            foreach (var (name, value) in arguments ?? new Dictionary<string, JsonElement>())
            {
                values[name] = value.ValueKind == JsonValueKind.String
                    ? value.GetString()
                    : value.ToString();
            }

            return values;
        }
    }
}

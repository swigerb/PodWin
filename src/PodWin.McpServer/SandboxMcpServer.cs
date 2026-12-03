using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using SdkMcpServer = ModelContextProtocol.Server.McpServer;

namespace PodWin.McpServer;

public static class SandboxMcpServer
{
    public static async Task RunAsync(Stream input, Stream output,
        Func<string, JsonElement, CancellationToken, Task<CallToolResult>> call, CancellationToken token)
    {
        var budget = new McpFrameBudget();
        await using var boundedInput = new BoundedMcpStream(input, BoundedMcpStream.RequestLimit, true)
        {
            FrameObserver = budget.Admit
        };
        await using var boundedOutput = new BoundedMcpStream(output, BoundedMcpStream.ResponseLimit, false)
        {
            FrameObserver = budget.Complete
        };
        await using var server = CreateCore(boundedInput, boundedOutput, call);
        await server.RunAsync(token).ConfigureAwait(false);
        if (boundedInput.Refused || boundedOutput.Refused)
            throw new IOException("MCP transport refused.");
    }

    private static SdkMcpServer CreateCore(Stream input, Stream output,
        Func<string, JsonElement, CancellationToken, Task<CallToolResult>> call)
    {
        // No logger factory: SDK trace logging contains complete protocol payloads.
        var transport = new StreamServerTransport(input, output);
        var busy = 0;
        return SdkMcpServer.Create(transport, new McpServerOptions
        {
            ServerInfo = new()
            {
                Name = "PodWin",
                Version = typeof(SandboxMcpServer).Assembly.GetName().Version?.ToString(3) ?? "1.3.0"
            },
            ProtocolVersion = SandboxToolSchemas.ProtocolVersion,
            InitializationTimeout = TimeSpan.FromSeconds(10),
            Capabilities = new() { Tools = new() },
            Filters = new()
            {
                Message = new() { IncomingFilters = [GuardToolParams] }
            },
            Handlers = new()
            {
                ListToolsHandler = (_, _) => ValueTask.FromResult(new ListToolsResult
                {
                    Tools = [.. SandboxToolSchemas.CreateTools()]
                }),
                CallToolHandler = async (context, token) =>
                {
                    if (context.Params?.Name is not { } name)
                        throw new McpProtocolException("Invalid sandbox tool arguments.", McpErrorCode.InvalidParams);
                    if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
                        return SandboxMcpTools.Failure("Busy");
                    try
                    {
                        var args = JsonSerializer.SerializeToElement(context.Params.Arguments ?? new Dictionary<string, JsonElement>(),
                            SandboxMcpTools.JsonOptions);
                        return await call(name, args, token).ConfigureAwait(false);
                    }
                    finally { Volatile.Write(ref busy, 0); }
                }
            }
        });
    }

    private static McpMessageHandler GuardToolParams(McpMessageHandler next) => async (context, token) =>
    {
        if (context.JsonRpcMessage is JsonRpcRequest request && !ValidSdkParams(request))
        {
            // Typed SDK deserialization otherwise maps these failures to InternalError.
            // Use the supported filter/send pipeline, not a second RPC dispatcher.
            await context.Server.SendMessageAsync(new JsonRpcError
            {
                Id = request.Id,
                Error = new() { Code = (int)McpErrorCode.InvalidParams, Message = "Invalid MCP parameters." }
            }, token).ConfigureAwait(false);
            return;
        }
        await next(context, token).ConfigureAwait(false);
    };

    private static bool ValidSdkParams(JsonRpcRequest request)
    {
        if (request.Params is not null and not JsonObject)
            return false;
        try
        {
            switch (request.Method)
            {
                case "initialize":
                    var initialize = request.Params?.Deserialize<InitializeRequestParams>(McpJsonUtilities.DefaultOptions);
                    return initialize?.Capabilities is not null && initialize.ClientInfo is not null &&
                        !string.IsNullOrEmpty(initialize.ProtocolVersion) &&
                        !string.IsNullOrEmpty(initialize.ClientInfo.Name) &&
                        !string.IsNullOrEmpty(initialize.ClientInfo.Version);
                case "tools/list":
                    _ = request.Params?.Deserialize<ListToolsRequestParams>(McpJsonUtilities.DefaultOptions);
                    break;
                case "tools/call":
                    if (!ValidToolParams(request.Params))
                        return false;
                    _ = request.Params!.Deserialize<CallToolRequestParams>(McpJsonUtilities.DefaultOptions);
                    break;
            }
            return true;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or NotSupportedException)
        {
            return false;
        }
    }

    private static bool ValidToolParams(JsonNode? node)
    {
        if (node is not JsonObject fields ||
            fields["name"] is not JsonValue name || !name.TryGetValue<string>(out var text) ||
            string.IsNullOrEmpty(text) || !SandboxToolSchemas.CreateTools().Any(tool => tool.Name == text))
            return false;
        foreach (var field in fields)
            if (field.Key is not ("name" or "arguments" or "_meta"))
                return false;
        return (!fields.TryGetPropertyValue("arguments", out var args) || args is JsonObject) &&
            (!fields.TryGetPropertyValue("_meta", out var meta) || meta is JsonObject);
    }
}

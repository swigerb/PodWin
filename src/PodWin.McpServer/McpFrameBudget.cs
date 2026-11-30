using System.Text.Json;

namespace PodWin.McpServer;

// Transport admission/accounting only. The official SDK still owns JSON-RPC
// dispatch, parameter deserialization, error codes, cancellation and responses.
internal sealed class McpFrameBudget
{
    private readonly HashSet<string> pending = new(StringComparer.Ordinal);
    private int notifications;

    public void Admit(JsonElement frame)
    {
        if (frame.ValueKind != JsonValueKind.Object ||
            !frame.TryGetProperty("jsonrpc", out var version) || version.ValueKind != JsonValueKind.String ||
            version.GetString() != "2.0" ||
            !frame.TryGetProperty("method", out var method) || method.ValueKind != JsonValueKind.String ||
            string.IsNullOrEmpty(method.GetString()))
            throw new IOException("MCP request refused.");
        lock (pending)
        {
            if (frame.TryGetProperty("id", out var id))
            {
                if (id.ValueKind is not (JsonValueKind.String or JsonValueKind.Number) ||
                    (id.ValueKind == JsonValueKind.Number && !id.TryGetInt64(out _)) ||
                    pending.Count == 16 || !pending.Add(Key(id)))
                    throw new IOException("MCP pending request limit exceeded.");
            }
            else if (++notifications > 64)
                throw new IOException("MCP notification limit exceeded.");
        }
    }

    public void Complete(JsonElement frame)
    {
        if (frame.ValueKind == JsonValueKind.Object && frame.TryGetProperty("id", out var id))
            lock (pending)
                pending.Remove(Key(id));
    }

    private static string Key(JsonElement id) => id.ValueKind == JsonValueKind.String
        ? "s:" + id.GetString() : "n:" + id.GetRawText();
}

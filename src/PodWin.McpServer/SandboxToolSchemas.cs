using System.Text.Json;
using ModelContextProtocol.Protocol;

namespace PodWin.McpServer;

public static class SandboxToolSchemas
{
    public const string ProtocolVersion = "2025-11-25";

    public static IReadOnlyList<Tool> CreateTools() =>
    [
        Make("create_sandbox", """
            {"type":"object","additionalProperties":false,"required":["image"],"properties":{
            "image":{"type":"string","minLength":1,"maxLength":512},
            "cpu_count":{"type":"integer","minimum":1,"maximum":64},
            "memory_size_mb":{"type":"integer","minimum":256,"maximum":65536},
            "allowed_hosts":{"type":"array","maxItems":64,"uniqueItems":true,"items":{"type":"string","minLength":1,"maxLength":254}},
            "runtime_ttl_seconds":{"type":"integer","minimum":1,"maximum":86400},
            "command_timeout_seconds":{"type":"integer","minimum":1,"maximum":300},
            "output_limit_bytes":{"type":"integer","minimum":1,"maximum":1048576},
            "output_budget_bytes":{"type":"integer","minimum":1,"maximum":67108864},
            "token_budget":{"type":["integer","null"],"minimum":1,"maximum":1000000}}}
            """, instanceSchema),
        Make("exec_command", """
            {"type":"object","additionalProperties":false,"required":["sandbox_id","command"],"properties":{
            "sandbox_id":{"type":"string","format":"uuid"},
            "command":{"type":"array","minItems":1,"maxItems":128,"items":{"type":"string"}}}}
            """, """
            {"type":"object","additionalProperties":false,"required":["exit_code","stdout","stderr","output_truncated"],
            "properties":{"exit_code":{"type":"integer"},"stdout":{"type":"string"},"stderr":{"type":"string"},"output_truncated":{"type":"boolean"},
            "stdout_accounting":
            """ + accountingSchema + """
            ,"stderr_accounting":
            """ + accountingSchema + """
            ,"output_budget":
            """ + budgetSchema + """
            }}
            """),
        Make("list_sandboxes", """{"type":"object","additionalProperties":false,"properties":{}}""",
            """
            {"type":"object","additionalProperties":false,"required":["sandboxes"],"properties":{"sandboxes":{"type":"array","items":
            """ + instanceSchema + """
            }}}
            """),
        Make("destroy_sandbox", """
            {"type":"object","additionalProperties":false,"required":["sandbox_id"],"properties":{"sandbox_id":{"type":"string","format":"uuid"}}}
            """, """
            {"type":"object","additionalProperties":false,"required":["sandbox_id","destroyed"],
            "properties":{"sandbox_id":{"type":"string","format":"uuid"},"destroyed":{"type":"boolean","const":true}}}
            """)
    ];

    // Per-stream byte accounting (counts only); optional and nullable, shared by stdout and stderr.
    private const string accountingSchema = """
        {"type":["object","null"],"additionalProperties":false,
        "required":["observed_bytes","head_bytes","tail_bytes","retained_bytes","marker_bytes","delivered_bytes","omitted_bytes","truncated"],
        "properties":{"observed_bytes":{"type":"integer","minimum":0},"head_bytes":{"type":"integer","minimum":0},
        "tail_bytes":{"type":"integer","minimum":0},"retained_bytes":{"type":"integer","minimum":0},
        "marker_bytes":{"type":"integer","minimum":0},"delivered_bytes":{"type":"integer","minimum":0},
        "omitted_bytes":{"type":"integer","minimum":0},"truncated":{"type":"boolean"}}}
        """;

    // Cumulative output BYTE budget (not tokens); optional and nullable.
    private const string budgetSchema = """
        {"type":["object","null"],"additionalProperties":false,
        "required":["limit_bytes","used_bytes","remaining_bytes"],
        "properties":{"limit_bytes":{"type":"integer","minimum":0},"used_bytes":{"type":"integer","minimum":0},
        "remaining_bytes":{"type":"integer","minimum":0}}}
        """;

    private const string instanceSchema = """
        {"type":"object","additionalProperties":false,
        "required":["sandbox_id","container_id","state","created_at","expires_at","tokens_used"],
        "properties":{"sandbox_id":{"type":"string","format":"uuid"},"container_id":{"type":"string"},
        "state":{"type":"string","enum":["unknown","running","stopping","stopped","destroyed"]},
        "created_at":{"type":"string","format":"date-time"},"expires_at":{"type":"string","format":"date-time"},
        "tokens_used":{"type":["integer","null"]}}}
        """;

    private static Tool Make(string name, string input, string output) => new()
    {
        Name = name,
        InputSchema = Parse(input),
        OutputSchema = Parse(output)
    };

    private static JsonElement Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}

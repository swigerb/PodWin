using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using PodWin.Core;
using PodWin.Core.Contracts;
using PodWin.McpServer;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class SandboxMcpProtocolTests
{
    [Fact]
    public async Task OfficialHandshakeSchemasAndCallsUseExactWireObjectsAndIds()
    {
        await using var harness = await McpHarness.StartAsync();
        await harness.Client.ListToolsAsync(cancellationToken: harness.Token);
        var created = await harness.CallAsync("create_sandbox", """{"image":"nginx"}""");
        var instance = Structured(created);
        Assert.Equal(harness.Manager.Instance.Id, instance.GetProperty("sandbox_id").GetGuid());
        Assert.Equal("container-1", instance.GetProperty("container_id").GetString());
        Assert.Equal("running", instance.GetProperty("state").GetString());
        Assert.Equal(JsonValueKind.Null, instance.GetProperty("tokens_used").ValueKind);
        Assert.Equal(["container_id", "created_at", "expires_at", "sandbox_id", "state", "tokens_used"],
            instance.EnumerateObject().Select(p => p.Name).Order().ToArray());
        Assert.Equal(harness.Manager.Instance.CreatedAt, instance.GetProperty("created_at").GetDateTimeOffset());
        var executed = await harness.CallAsync("exec_command",
            $$"""{"sandbox_id":"{{harness.Manager.Instance.Id}}","command":["printf","a b",";not a shell"]}""");
        var output = Structured(executed);
        Assert.Equal(17, output.GetProperty("exit_code").GetInt32());
        Assert.Equal("out\n", output.GetProperty("stdout").GetString());
        Assert.Equal("err", output.GetProperty("stderr").GetString());
        Assert.True(output.GetProperty("output_truncated").GetBoolean());
        Assert.Equal(["exit_code", "output_budget", "output_truncated", "stderr", "stderr_accounting", "stdout", "stdout_accounting"],
            output.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(["printf", "a b", ";not a shell"], harness.Manager.Command.ToArray());
        var list = Structured(await harness.CallAsync("list_sandboxes", "{}"));
        Assert.Equal(instance.GetRawText(), Assert.Single(list.GetProperty("sandboxes").EnumerateArray()).GetRawText());
        var destroyed = Structured(await harness.CallAsync("destroy_sandbox",
            $$"""{"sandbox_id":"{{harness.Manager.Instance.Id}}"}"""));
        Assert.Equal(harness.Manager.Instance.Id, destroyed.GetProperty("sandbox_id").GetGuid());
        Assert.True(destroyed.GetProperty("destroyed").GetBoolean());
        Assert.Equal(["destroyed", "sandbox_id"], destroyed.EnumerateObject().Select(p => p.Name).Order());

        var requests = harness.ClientWire.Frames;
        Assert.Equal("initialize", requests[0].GetProperty("method").GetString());
        Assert.Equal("2025-11-25", requests[0].GetProperty("params").GetProperty("protocolVersion").GetString());
        Assert.Equal("notifications/initialized", requests[1].GetProperty("method").GetString());
        var responses = harness.ServerWire.Frames;
        foreach (var request in requests.Where(r => r.TryGetProperty("id", out _)))
            Assert.Single(responses, r => r.GetProperty("id").GetRawText() == request.GetProperty("id").GetRawText());
        var tools = responses.Single(r => r.TryGetProperty("result", out var result) && result.TryGetProperty("tools", out _))
            .GetProperty("result").GetProperty("tools").EnumerateArray().ToArray();
        Assert.Equal(["create_sandbox", "exec_command", "list_sandboxes", "destroy_sandbox"],
            tools.Select(t => t.GetProperty("name").GetString()));
        foreach (var tool in tools)
        {
            Assert.False(tool.GetProperty("inputSchema").GetProperty("additionalProperties").GetBoolean());
            Assert.False(tool.GetProperty("outputSchema").GetProperty("additionalProperties").GetBoolean());
        }
        var properties = tools[0].GetProperty("inputSchema").GetProperty("properties");
        Assert.Equal(["allowed_hosts", "command_timeout_seconds", "cpu_count", "image", "memory_size_mb",
            "output_budget_bytes", "output_limit_bytes", "runtime_ttl_seconds", "token_budget"], properties.EnumerateObject().Select(p => p.Name).Order());
        Assert.Equal(1048576, properties.GetProperty("output_limit_bytes").GetProperty("maximum").GetInt32());
        Assert.Equal(["image"], tools[0].GetProperty("inputSchema").GetProperty("required").EnumerateArray().Select(p => p.GetString()));
    }

    [Theory]
    [InlineData("create_sandbox", "{}")]
    [InlineData("create_sandbox", """{"image":"nginx","extra":1}""")]
    [InlineData("create_sandbox", """{"image":null}""")]
    [InlineData("create_sandbox", """{"image":5}""")]
    [InlineData("create_sandbox", """{"image":"nginx","cpu_count":1.5}""")]
    [InlineData("create_sandbox", """{"image":"nginx","cpu_count":1.0}""")]
    [InlineData("create_sandbox", """{"image":"nginx","cpu_count":"1"}""")]
    [InlineData("create_sandbox", """{"image":"nginx","memory_size_mb":255}""")]
    [InlineData("create_sandbox", """{"image":"nginx","allowed_hosts":["EXAMPLE.com","example.com."]}""")]
    [InlineData("exec_command", """{"sandbox_id":"00000000-0000-0000-0000-000000000000","command":["echo"]}""")]
    [InlineData("exec_command", """{"sandbox_id":1,"command":["echo"]}""")]
    [InlineData("exec_command", """{"sandbox_id":"fbfcdd3f-10c6-40b6-b11c-8e81184c5944","command":[]}""")]
    [InlineData("exec_command", """{"sandbox_id":"fbfcdd3f-10c6-40b6-b11c-8e81184c5944","command":[""]}""")]
    [InlineData("exec_command", """{"sandbox_id":"fbfcdd3f-10c6-40b6-b11c-8e81184c5944","command":[null]}""")]
    [InlineData("exec_command", """{"sandbox_id":"fbfcdd3f-10c6-40b6-b11c-8e81184c5944","command":["echo","\u0000"]}""")]
    [InlineData("destroy_sandbox", """{"sandbox_id":"not-guid"}""")]
    [InlineData("list_sandboxes", """{"extra":true}""")]
    [InlineData("unknown", "{}")]
    public async Task InvalidSdkCallsHaveProtocolErrorsAndZeroManagerDispatch(string name, string json)
    {
        await using var harness = await McpHarness.StartAsync();
        var failure = await Assert.ThrowsAsync<McpProtocolException>(() => harness.CallAsync(name, json));
        Assert.Equal(McpErrorCode.InvalidParams, failure.ErrorCode);
        Assert.Equal(0, harness.Manager.Dispatches);
        Assert.DoesNotContain("nginx", failure.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("cpu_count", "3")]
    [InlineData("memory_size_mb", "2049")]
    [InlineData("runtime_ttl_seconds", "1801")]
    [InlineData("command_timeout_seconds", "121")]
    [InlineData("output_limit_bytes", "65537")]
    [InlineData("token_budget", "null")]
    [InlineData("token_budget", "101")]
    [InlineData("output_budget_bytes", "4194305")]
    [InlineData("output_budget_bytes", "null")]
    [InlineData("output_budget_bytes", "\"1\"")]
    [InlineData("output_budget_bytes", "0")]
    [InlineData("output_budget_bytes", "1.5")]
    [InlineData("allowed_hosts", """["different.com"]""")]
    [InlineData("allowed_hosts", """["EXAMPLE.com","example.com."]""")]
    public async Task OptionalOverridesCannotWidenCurrentServerCaps(string property, string value)
    {
        await using var harness = await McpHarness.StartAsync(() => new(new NetworkPolicy(["example.com"]),
            new SandboxLimits(tokenBudget: 100)));
        await Assert.ThrowsAsync<McpProtocolException>(() => harness.CallAsync("create_sandbox",
            $$"""{"image":"nginx","{{property}}":{{value}}}"""));
        Assert.Equal(0, harness.Manager.Dispatches);
    }

    [Fact]
    public async Task FreshSnapshotIsBoundBeforeManagerConsentAndOverridesOnlyNarrow()
    {
        var defaults = new SandboxServerDefaults(new NetworkPolicy(["example.com", "nuget.org"]),
            new SandboxLimits(tokenBudget: 100), 4, 4096);
        await using var harness = await McpHarness.StartAsync(() => defaults);
        await harness.CallAsync("create_sandbox", """{"image":"nginx","cpu_count":2,"allowed_hosts":["EXAMPLE.com."]}""");
        var bound = Assert.IsType<SandboxConfig>(harness.Manager.Config);
        defaults = new(new NetworkPolicy([]),
            new SandboxLimits(100, 50, 1000, 20, 2 * AgentSandboxSettings.BytesPerMiB), 1, 512);
        Assert.Equal(2u, bound.CpuCount);
        Assert.Equal(4096u, bound.MemorySizeInMB);
        Assert.Equal(100, bound.Limits.TokenBudget);
        Assert.Equal(SandboxLimits.DefaultCumulativeOutputBudgetBytes,
            bound.Limits.CumulativeOutputBudgetBytes);
        Assert.Equal(["example.com"], bound.NetworkPolicy.AllowedHosts.ToArray());
        await harness.CallAsync("create_sandbox", """{"image":"nginx"}""");
        Assert.Equal(1u, harness.Manager.Config!.CpuCount);
        Assert.Equal(20, harness.Manager.Config.Limits.TokenBudget);
        Assert.Equal(2 * AgentSandboxSettings.BytesPerMiB,
            harness.Manager.Config.Limits.CumulativeOutputBudgetBytes);
        Assert.Equal(SandboxLimits.DefaultCumulativeOutputBudgetBytes,
            bound.Limits.CumulativeOutputBudgetBytes);
        Assert.Empty(harness.Manager.Config.NetworkPolicy.AllowedHosts);
    }

    [Theory]
    [InlineData("*.example.com", "api.example.com")]
    [InlineData("*.example.com", "*.sub.example.com")]
    public async Task AllowedHostsMayNarrowAUserWildcardPolicy(
        string allowedByUser, string agentRequest)
    {
        var diagnostics = new List<SandboxMcpDiagnosticEvent>();
        await using var harness = await McpHarness.StartAsync(() =>
            new(
                new NetworkPolicy([allowedByUser]),
                new SandboxLimits(),
                Diagnostic: diagnostics.Add));

        await harness.CallAsync(
            "create_sandbox",
            $$"""{"image":"nginx","allowed_hosts":["{{agentRequest}}"]}""");

        Assert.Equal(
            [agentRequest],
            harness.Manager.Config!.NetworkPolicy.AllowedHosts.ToArray());
        Assert.Equal(
            [SandboxMcpDiagnosticEvent.NetworkPolicyNarrowed],
            diagnostics);
    }

    [Theory]
    [InlineData("*.example.com", "*.com")]
    [InlineData("*.example.com", "example.net")]
    [InlineData("api.example.com", "*.example.com")]
    [InlineData("*.sub.example.com", "*.example.com")]
    public async Task UncoveredAllowedHostsAreRejectedWithoutEchoingTheHost(
        string allowedByUser, string agentRequest)
    {
        var diagnostics = new List<SandboxMcpDiagnosticEvent>();
        await using var harness = await McpHarness.StartAsync(() =>
            new(
                new NetworkPolicy([allowedByUser]),
                new SandboxLimits(),
                Diagnostic: diagnostics.Add));

        var failure = await Assert.ThrowsAsync<McpProtocolException>(() =>
            harness.CallAsync(
                "create_sandbox",
                $$"""{"image":"nginx","allowed_hosts":["{{agentRequest}}"]}"""));

        Assert.Equal(McpErrorCode.InvalidParams, failure.ErrorCode);
        Assert.Contains("Invalid sandbox tool arguments.", failure.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(
            agentRequest,
            Encoding.UTF8.GetString(harness.ServerWire.Written),
            StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(agentRequest, failure.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, harness.Manager.Dispatches);
        Assert.Equal(
            [SandboxMcpDiagnosticEvent.NetworkPolicyRejected],
            diagnostics);
    }

    [Fact]
    public async Task MaximumOutputSurvivesRealSdkSerialization()
    {
        await using var harness = await McpHarness.StartAsync();
        harness.Manager.Execution = new(0, new string('\u0001', 1048576), "", false);
        var output = Structured(await harness.CallAsync("exec_command",
            $$"""{"sandbox_id":"{{harness.Manager.Instance.Id}}","command":["echo"]}"""));
        Assert.Equal(1048576, output.GetProperty("stdout").GetString()!.Length);
    }

    [Fact]
    public async Task OutputAboveMaximumUsesOutputLimitExceeded()
    {
        await using var harness = await McpHarness.StartAsync();
        harness.Manager.Execution = new(0, new string('a', 1048577), "", false);
        var result = await harness.CallAsync("exec_command",
            $$"""{"sandbox_id":"{{harness.Manager.Instance.Id}}","command":["echo"]}""");
        Assert.True(result.IsError);
        Assert.Null(result.StructuredContent);
        Assert.Equal("OutputLimitExceeded",
            Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
    }

    [Fact]
    public void EscapedOutputAboveResponseLimitUsesOutputLimitExceeded()
    {
        var result = SandboxMcpTools.Result(new
        {
            stdout = new string('\u0001', 1_400_000)
        });
        Assert.True(result.IsError);
        Assert.Null(result.StructuredContent);
        Assert.Equal("OutputLimitExceeded",
            Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
    }

    [Fact]
    public async Task ExecWireCarriesPerStreamAccountingAndKeepsRequiredFields()
    {
        await using var harness = await McpHarness.StartAsync();
        harness.Manager.Execution = new(0, "abc", "", true)
        {
            StandardOutputAccounting = new ExecStreamAccounting(5000, 3, 0, 0, 3),
            StandardErrorAccounting = new ExecStreamAccounting(0, 0, 0, 0, 0)
        };
        var output = Structured(await harness.CallAsync("exec_command",
            $$"""{"sandbox_id":"{{harness.Manager.Instance.Id}}","command":["echo"]}"""));
        Assert.Equal(["exit_code", "output_budget", "output_truncated", "stderr", "stderr_accounting", "stdout", "stdout_accounting"],
            output.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.True(output.GetProperty("output_truncated").GetBoolean());
        var stdout = output.GetProperty("stdout_accounting");
        Assert.Equal(["delivered_bytes", "head_bytes", "marker_bytes", "observed_bytes", "omitted_bytes",
            "retained_bytes", "tail_bytes", "truncated"], stdout.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(5000, stdout.GetProperty("observed_bytes").GetInt64());
        Assert.Equal(3, stdout.GetProperty("head_bytes").GetInt32());
        Assert.Equal(0, stdout.GetProperty("tail_bytes").GetInt32());
        Assert.Equal(3, stdout.GetProperty("retained_bytes").GetInt32());
        Assert.Equal(0, stdout.GetProperty("marker_bytes").GetInt32());
        Assert.Equal(3, stdout.GetProperty("delivered_bytes").GetInt32());
        Assert.Equal(4997, stdout.GetProperty("omitted_bytes").GetInt64());
        Assert.True(stdout.GetProperty("truncated").GetBoolean());
        var stderr = output.GetProperty("stderr_accounting");
        Assert.Equal(0, stderr.GetProperty("observed_bytes").GetInt64());
        Assert.False(stderr.GetProperty("truncated").GetBoolean());
    }

    [Fact]
    public async Task ExecWireEmitsNullAccountingForFakeWithoutCounts()
    {
        await using var harness = await McpHarness.StartAsync();
        var output = Structured(await harness.CallAsync("exec_command",
            $$"""{"sandbox_id":"{{harness.Manager.Instance.Id}}","command":["echo"]}"""));
        Assert.Equal(JsonValueKind.Null, output.GetProperty("stdout_accounting").ValueKind);
        Assert.Equal(JsonValueKind.Null, output.GetProperty("stderr_accounting").ValueKind);
    }

    [Fact]
    public async Task ExecOutputSchemaStillRejectsExtraPropertiesAtEveryObjectLevel()
    {
        await using var harness = await McpHarness.StartAsync();
        await harness.Client.ListToolsAsync(cancellationToken: harness.Token);
        var responses = harness.ServerWire.Frames;
        var tools = responses.Single(r => r.TryGetProperty("result", out var result) && result.TryGetProperty("tools", out _))
            .GetProperty("result").GetProperty("tools").EnumerateArray().ToArray();
        var exec = tools.Single(t => t.GetProperty("name").GetString() == "exec_command");
        var schema = exec.GetProperty("outputSchema");
        Assert.False(schema.GetProperty("additionalProperties").GetBoolean());
        var accounting = schema.GetProperty("properties").GetProperty("stdout_accounting");
        Assert.False(accounting.GetProperty("additionalProperties").GetBoolean());
        Assert.Equal(["observed_bytes", "head_bytes", "tail_bytes", "retained_bytes", "marker_bytes", "delivered_bytes",
            "omitted_bytes", "truncated"], accounting.GetProperty("required").EnumerateArray().Select(p => p.GetString()));
        Assert.Equal(["object", "null"], accounting.GetProperty("type").EnumerateArray().Select(p => p.GetString()));
    }

    [Fact]
    public async Task AgentCanLowerOutputBudget()
    {
        await using var harness = await McpHarness.StartAsync();
        await harness.CallAsync("create_sandbox", """{"image":"nginx","output_budget_bytes":1024}""");
        Assert.Equal(1024, harness.Manager.Config!.Limits.CumulativeOutputBudgetBytes);
    }

    [Fact]
    public async Task ExecWireEmitsExactOutputBudgetOrNull()
    {
        await using var harness = await McpHarness.StartAsync();
        harness.Manager.Execution = new(0, "a", "", false) { OutputBudget = new ExecOutputBudget(4194304, 1000) };
        var output = Structured(await harness.CallAsync("exec_command",
            $$"""{"sandbox_id":"{{harness.Manager.Instance.Id}}","command":["echo"]}"""));
        var budget = output.GetProperty("output_budget");
        Assert.Equal(["limit_bytes", "remaining_bytes", "used_bytes"], budget.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).ToArray());
        Assert.Equal(4194304L, budget.GetProperty("limit_bytes").GetInt64());
        Assert.Equal(1000L, budget.GetProperty("used_bytes").GetInt64());
        Assert.Equal(4193304L, budget.GetProperty("remaining_bytes").GetInt64());

        harness.Manager.Execution = new(0, "a", "", false);
        output = Structured(await harness.CallAsync("exec_command",
            $$"""{"sandbox_id":"{{harness.Manager.Instance.Id}}","command":["echo"]}"""));
        Assert.Equal(JsonValueKind.Null, output.GetProperty("output_budget").ValueKind);
    }

    [Fact]
    public async Task ExhaustedBudgetUsesDistinctCodeWithCounts()
    {
        await using var harness = await McpHarness.StartAsync();
        var exhausted = new SandboxOutputBudgetExhaustedException(4194304, 4194304);
        harness.Manager.ExecFailure = exhausted;
        var result = await harness.CallAsync("exec_command",
            $$"""{"sandbox_id":"{{harness.Manager.Instance.Id}}","command":["echo"]}""");
        Assert.True(result.IsError);
        Assert.Null(result.StructuredContent);
        Assert.Equal(2, result.Content.Count);
        Assert.Equal("OutputBudgetExhausted", Assert.IsType<TextContentBlock>(result.Content[0]).Text);
        using var detail = JsonDocument.Parse(Assert.IsType<TextContentBlock>(result.Content[1]).Text);
        Assert.Equal(["code", "limit_bytes", "remaining_bytes", "used_bytes"],
            detail.RootElement.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).ToArray());
        Assert.Equal("OutputBudgetExhausted", detail.RootElement.GetProperty("code").GetString());
        Assert.Equal(4194304L, detail.RootElement.GetProperty("limit_bytes").GetInt64());
        Assert.Equal(4194304L, detail.RootElement.GetProperty("used_bytes").GetInt64());
        Assert.Equal(0L, detail.RootElement.GetProperty("remaining_bytes").GetInt64());
        Assert.Equal(0, harness.Manager.Dispatches);
        Assert.DoesNotContain(exhausted.Message, Encoding.UTF8.GetString(harness.ServerWire.Written), StringComparison.Ordinal);
    }

    [Fact]
    public async Task BudgetSchemasRejectExtraPropertiesAndKeepRequiredLists()
    {
        await using var harness = await McpHarness.StartAsync();
        var tools = await ListToolsAsync(harness);
        var create = tools.Single(t => t.GetProperty("name").GetString() == "create_sandbox");
        var exec = tools.Single(t => t.GetProperty("name").GetString() == "exec_command");
        Assert.False(create.GetProperty("inputSchema").GetProperty("additionalProperties").GetBoolean());
        Assert.Equal(["image"], Names(create.GetProperty("inputSchema").GetProperty("required")));
        Assert.Equal(["exit_code", "stdout", "stderr", "output_truncated"],
            Names(exec.GetProperty("outputSchema").GetProperty("required")));
        Assert.Equal(["sandbox_id", "command"], Names(exec.GetProperty("inputSchema").GetProperty("required")));
        Assert.False(exec.GetProperty("outputSchema").GetProperty("additionalProperties").GetBoolean());
        var budget = exec.GetProperty("outputSchema").GetProperty("properties").GetProperty("output_budget");
        Assert.False(budget.GetProperty("additionalProperties").GetBoolean());
        Assert.Equal(["limit_bytes", "used_bytes", "remaining_bytes"], Names(budget.GetProperty("required")));
        Assert.Equal(["object", "null"], Names(budget.GetProperty("type")));
    }

    [Fact]
    public async Task TokensUsedStaysNullWithBudgetActive()
    {
        await using var harness = await McpHarness.StartAsync(() => new(new NetworkPolicy([]),
            new SandboxLimits(tokenBudget: 100)));
        var instance = Structured(await harness.CallAsync("create_sandbox", """{"image":"nginx"}"""));
        Assert.Equal(JsonValueKind.Null, instance.GetProperty("tokens_used").ValueKind);
    }

    [Theory]
    [InlineData("consent", "ConsentRequired")]
    [InlineData("capability", "CapabilityUnavailable")]
    [InlineData("timeout", "Timeout")]
    [InlineData("cancel", "Canceled")]
    [InlineData("native", "SandboxOperationFailed")]
    [InlineData("token", "TokenBudgetUnavailable")]
    public async Task FailuresAreVisibleRedactedToolErrors(string failure, string code)
    {
        await using var harness = await McpHarness.StartAsync();
        harness.Manager.Failure = failure switch
        {
            "consent" => new SandboxConsentRequiredException("SECRET"),
            "capability" => new SandboxCapabilityUnavailableException("SECRET"),
            "timeout" => new TimeoutException("SECRET"),
            "cancel" => new OperationCanceledException("SECRET"),
            "token" => new SandboxTokenBudgetException("SECRET"),
            _ => new IOException("SECRET")
        };
        var result = await harness.CallAsync("create_sandbox", """{"image":"nginx"}""");
        Assert.True(result.IsError);
        Assert.Equal(code, Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
        Assert.Null(result.StructuredContent);
        Assert.DoesNotContain("SECRET", Encoding.UTF8.GetString(harness.ServerWire.Written), StringComparison.Ordinal);
    }

    public static TheoryData<int, string> FixableFailures => new()
    {
        { unchecked((int)0x8004060B), "PodWinUpdateNeeded" },
        { unchecked((int)0x80040615), "WslUpdateNeeded" },
        { unchecked((int)0x8004060C), "ContainersBlockedByPolicy" },
        { unchecked((int)0x8004060D), "RegistryBlockedByPolicy" }
    };

    [Theory]
    [MemberData(nameof(FixableFailures))]
    public async Task FailuresThatTheUserCanFixKeepRedactedFixedCodes(int hresult, string code)
    {
        await using var harness = await McpHarness.StartAsync();
        // PodWin wraps SDK failures, so the code sits on an inner exception.
        harness.Manager.Failure = new SessionOwnerException(
            "create", new IOException(@"SECRET at C:\private\path", hresult));

        var result = await harness.CallAsync("create_sandbox", """{"image":"nginx"}""");

        Assert.True(result.IsError);
        Assert.Equal(code, Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
        Assert.Null(result.StructuredContent);
        var wire = Encoding.UTF8.GetString(harness.ServerWire.Written);
        Assert.DoesNotContain("SECRET", wire, StringComparison.Ordinal);
        Assert.DoesNotContain(@"private", wire, StringComparison.Ordinal);
        Assert.DoesNotContain("800406", wire, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SdkFailuresWithoutAFixableCauseStayGeneral()
    {
        await using var harness = await McpHarness.StartAsync();
        harness.Manager.Failure = new SessionOwnerException(
            "create", new IOException("SECRET", unchecked((int)0x80040609)));

        var result = await harness.CallAsync("create_sandbox", """{"image":"nginx"}""");

        Assert.True(result.IsError);
        Assert.Equal("SandboxOperationFailed", Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
    }

    [Fact]
    public async Task SdkRejectsUnknownMethodWithoutDispatch()
    {
        await using var harness = await McpHarness.StartAsync();
        var failure = await Assert.ThrowsAsync<McpProtocolException>(() =>
            harness.Client.SendRequestAsync(new JsonRpcRequest { Id = new("bad-method"), Method = "no/such-method" }, harness.Token));
        Assert.Equal(McpErrorCode.MethodNotFound, failure.ErrorCode);
        Assert.Equal(0, harness.Manager.Dispatches);
    }

    private static async Task<JsonElement[]> ListToolsAsync(McpHarness harness)
    {
        await harness.Client.ListToolsAsync(cancellationToken: harness.Token);
        return harness.ServerWire.Frames
            .Single(r => r.TryGetProperty("result", out var result) && result.TryGetProperty("tools", out _))
            .GetProperty("result").GetProperty("tools").EnumerateArray().ToArray();
    }

    private static string[] Names(JsonElement array) =>
        array.EnumerateArray().Select(p => p.GetString() ?? string.Empty).ToArray();

    private static JsonElement Structured(CallToolResult result)
    {
        Assert.NotEqual(true, result.IsError);
        var structured = Assert.IsType<JsonElement>(result.StructuredContent);
        using var text = JsonDocument.Parse(Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
        Assert.True(JsonElement.DeepEquals(structured, text.RootElement));
        return structured;
    }
}

internal sealed class McpHarness : IAsyncDisposable
{
    private readonly CancellationTokenSource stop = new(TimeSpan.FromSeconds(30));
    private readonly Task serving;
    public McpFakeManager Manager { get; } = new();
    public McpClient Client { get; private set; } = null!;
    public McpTestStream ClientWire { get; }
    public McpTestStream ServerWire { get; }
    public CancellationToken Token => stop.Token;

    private McpHarness(Func<SandboxServerDefaults>? defaults)
    {
        (ClientWire, ServerWire) = McpTestStream.CreatePair();
        var tools = defaults is null ? new SandboxMcpTools(Manager) : new SandboxMcpTools(Manager, defaults);
        serving = SandboxMcpServer.RunAsync(ServerWire, ServerWire, tools.CallAsync, Token);
    }

    public static async Task<McpHarness> StartAsync(Func<SandboxServerDefaults>? defaults = null)
    {
        var result = new McpHarness(defaults);
        result.Client = await McpClient.CreateAsync(new StreamClientTransport(result.ClientWire, result.ClientWire),
            new McpClientOptions { ProtocolVersion = SandboxToolSchemas.ProtocolVersion }, cancellationToken: result.Token);
        return result;
    }

    public async Task<CallToolResult> CallAsync(string name, string json)
    {
        using var document = JsonDocument.Parse(json);
        return await Client.CallToolAsync(name, document.RootElement.EnumerateObject()
            .ToDictionary(p => p.Name, p => (object?)p.Value.Clone()), cancellationToken: Token);
    }

    public async ValueTask DisposeAsync()
    {
        await Client.DisposeAsync();
        await ClientWire.DisposeAsync();
        await stop.CancelAsync();
        try { await serving; }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        await ServerWire.DisposeAsync();
        stop.Dispose();
    }
}

internal sealed class McpFakeManager : ISandboxManager
{
    public event EventHandler? Changed { add { } remove { } }
    public int Dispatches { get; private set; }
    public SandboxConfig? Config { get; private set; }
    public ImmutableArray<string> Command { get; private set; }
    public Exception? Failure { get; set; }
    public ExecResult Execution { get; set; } = new(17, "out\n", "err", true);
    public SandboxInstance Instance { get; } = new(Guid.NewGuid(), "container-1", SandboxState.Running,
        DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddMinutes(30), null);
    public Task<SandboxInstance> CreateAsync(SandboxConfig config, CancellationToken token)
    {
        Dispatches++;
        Config = config;
        return Failure is null ? Task.FromResult(Instance) : Task.FromException<SandboxInstance>(Failure);
    }
    public Exception? ExecFailure { get; set; }
    public Task<ExecResult> ExecuteAsync(Guid id, ImmutableArray<string> command, CancellationToken token)
    {
        if (ExecFailure is not null)
            return Task.FromException<ExecResult>(ExecFailure);
        Dispatches++;
        Assert.Equal(Instance.Id, id);
        Command = command;
        return Task.FromResult(Execution);
    }
    public Task<ImmutableArray<SandboxInstance>> ListAsync(CancellationToken token)
    {
        Dispatches++;
        return Task.FromResult(ImmutableArray.Create(Instance));
    }
    public Task DestroyAsync(Guid id, CancellationToken token)
    {
        Dispatches++;
        Assert.Equal(Instance.Id, id);
        return Task.CompletedTask;
    }
    public Task KillAsync(Guid id, CancellationToken token) => throw new InvalidOperationException("UI only.");
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

// Original test-only duplex stream: channels are bounded and closure is observable.
internal sealed class McpTestStream(Channel<byte[]> input, Channel<byte[]> output) : Stream
{
    private readonly MemoryStream written = new();
    private byte[] current = [];
    private int offset;
    public byte[] Written { get { lock (written) return written.ToArray(); } }
    public JsonElement[] Frames => Encoding.UTF8.GetString(Written).Split('\n', StringSplitOptions.RemoveEmptyEntries)
        .Select(line => { using var json = JsonDocument.Parse(line); return json.RootElement.Clone(); }).ToArray();

    public static (McpTestStream, McpTestStream) CreatePair()
    {
        var first = Channel.CreateBounded<byte[]>(8);
        var second = Channel.CreateBounded<byte[]>(8);
        return (new(first, second), new(second, first));
    }
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (buffer.IsEmpty)
            return 0;
        if (offset == current.Length)
        {
            if (!await input.Reader.WaitToReadAsync(cancellationToken))
                return 0;
            current = await input.Reader.ReadAsync(cancellationToken);
            offset = 0;
        }
        var count = Math.Min(buffer.Length, current.Length - offset);
        current.AsMemory(offset, count).CopyTo(buffer);
        offset += count;
        return count;
    }
    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        lock (written) written.Write(buffer.Span);
        await output.Writer.WriteAsync(buffer.ToArray(), cancellationToken);
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            output.Writer.TryComplete();
            written.Dispose();
        }
        base.Dispose(disposing);
    }
    public override bool CanRead => true;
    public override bool CanWrite => true;
    public override bool CanSeek => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
}

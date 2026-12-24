using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using PodWin.Core;
using PodWin.Core.Contracts;

namespace PodWin.McpServer;

public enum SandboxMcpDiagnosticEvent
{
    NetworkPolicyNarrowed,
    NetworkPolicyRejected
}

/// <summary>
/// How a create request is read when it names hosts.
/// <see cref="Legacy"/> keeps the 1.6.0 behavior: a request that omits the hosts inherits the saved hosts, and a host
/// that the person did not allow rejects the whole request.
/// <see cref="NarrowToAllowed"/> reads a request as exactly what the agent named. A request without hosts has no network.
/// A host that the person did not allow is not rejected and not added: the sandbox starts without it, and the approval
/// dialog shows the host as not allowed. Either way a request can only narrow what the person allowed.
/// </summary>
public enum SandboxHostRequestMode
{
    Legacy,
    NarrowToAllowed
}

// The App supplies a fresh immutable snapshot. No Presentation dependency or client-held consent.
public sealed record SandboxServerDefaults(NetworkPolicy NetworkPolicy, SandboxLimits Limits,
    uint CpuCount = 2, uint MemorySizeInMB = 2048,
    Action<SandboxMcpDiagnosticEvent>? Diagnostic = null,
    SandboxHostRequestMode HostRequests = SandboxHostRequestMode.Legacy);

public sealed class SandboxMcpTools(ISandboxManager manager, Func<SandboxServerDefaults> defaultsProvider)
{
    private static readonly UTF8Encoding strictUtf8 = new(false, true);
    internal static JsonSerializerOptions JsonOptions { get; } = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public SandboxMcpTools(ISandboxManager manager)
        : this(manager, () => new(new NetworkPolicy([]), new SandboxLimits())) { }

    public async Task<CallToolResult> CallAsync(string toolName, JsonElement arguments, CancellationToken token)
    {
        SandboxConfig? config = null;
        Guid id = default;
        ImmutableArray<string> command = [];
        try
        {
            BoundedMcpStream.ValidateJson(strictUtf8.GetBytes(arguments.GetRawText()), BoundedMcpStream.RequestLimit);
            var schema = SandboxToolSchemas.CreateTools().FirstOrDefault(t => t.Name == toolName)
                ?? throw new ArgumentException("Unknown tool.");
            if (arguments.ValueKind != JsonValueKind.Object)
                throw new ArgumentException("Expected object.");
            var properties = schema.InputSchema.GetProperty("properties");
            foreach (var property in arguments.EnumerateObject())
                if (!properties.TryGetProperty(property.Name, out _))
                    throw new ArgumentException("Unknown argument.");
            if (schema.InputSchema.TryGetProperty("required", out var required))
                foreach (var property in required.EnumerateArray())
                    if (!arguments.TryGetProperty(property.GetString()!, out _))
                        throw new ArgumentException("Missing argument.");
            if (toolName == "create_sandbox")
                config = BindConfig(arguments, defaultsProvider());
            if (toolName is "exec_command" or "destroy_sandbox")
            {
                var value = arguments.GetProperty("sandbox_id");
                if (value.ValueKind != JsonValueKind.String || !value.TryGetGuid(out id) || id == Guid.Empty)
                    throw new ArgumentException("Invalid identifier.");
            }
            if (toolName == "exec_command")
                command = BindCommand(arguments.GetProperty("command"));
        }
        catch (Exception ex) when (ex is ArgumentException or JsonException or InvalidOperationException or IOException)
        {
            throw new McpProtocolException("Invalid sandbox tool arguments.", McpErrorCode.InvalidParams);
        }

        try
        {
            token.ThrowIfCancellationRequested();
            switch (toolName)
            {
                case "create_sandbox":
                    return Result(ToWire(await manager.CreateAsync(config!, token).ConfigureAwait(false)));
                case "exec_command":
                    var result = await manager.ExecuteAsync(id, command, token).ConfigureAwait(false);
                    if (strictUtf8.GetByteCount(result.StandardOutput) + (long)strictUtf8.GetByteCount(result.StandardError)
                        > SandboxLimits.MaxOutputLimitBytes)
                        return Failure("OutputLimitExceeded");
                    return Result(new
                    {
                        exit_code = result.ExitCode, stdout = result.StandardOutput,
                        stderr = result.StandardError, output_truncated = result.OutputTruncated,
                        stdout_accounting = AccountingToWire(result.StandardOutputAccounting),
                        stderr_accounting = AccountingToWire(result.StandardErrorAccounting),
                        output_budget = BudgetToWire(result.OutputBudget)
                    });
                case "list_sandboxes":
                    var instances = await manager.ListAsync(token).ConfigureAwait(false);
                    return Result(new { sandboxes = instances.Select(ToWire).ToArray() });
                case "destroy_sandbox":
                    await manager.DestroyAsync(id, token).ConfigureAwait(false);
                    return Result(new { sandbox_id = id, destroyed = true });
                default:
                    throw new InvalidOperationException("Unreachable tool.");
            }
        }
        catch (SandboxOutputBudgetExhaustedException ex)
        {
            // Byte counts only; never output content or exception messages.
            return Failure("OutputBudgetExhausted", new
            {
                code = "OutputBudgetExhausted", limit_bytes = ex.LimitBytes,
                used_bytes = ex.UsedBytes, remaining_bytes = ex.RemainingBytes
            });
        }
        catch (Exception ex)
        {
            // This protocol boundary reports fixed errors, never exception messages or native payloads.
            return Failure(ex switch
            {
                SandboxConsentRequiredException => "ConsentRequired",
                SandboxCapabilityUnavailableException => "CapabilityUnavailable",
                SandboxNotFoundException => "SandboxNotFound",
                SandboxBusyException => "Busy",
                SandboxTtlExpiredException or TimeoutException => "Timeout",
                SandboxTokenBudgetException => "TokenBudgetUnavailable",
                OperationCanceledException => "Canceled",
                _ => WslcSdkFailures.Classify(ex) switch
                {
                    // Causes that the user or an administrator can fix. The code carries no number or message.
                    WslcSdkFailure.PodWinUpdateNeeded => "PodWinUpdateNeeded",
                    WslcSdkFailure.WslUpdateNeeded => "WslUpdateNeeded",
                    WslcSdkFailure.ContainersBlockedByPolicy => "ContainersBlockedByPolicy",
                    WslcSdkFailure.RegistryBlockedByPolicy => "RegistryBlockedByPolicy",
                    _ => "SandboxOperationFailed"
                }
            });
        }
    }

    private static SandboxConfig BindConfig(JsonElement args, SandboxServerDefaults defaults)
    {
        var image = args.GetProperty("image");
        if (image.ValueKind != JsonValueKind.String || image.GetString() is not { Length: > 0 and <= 512 } name)
            throw new ArgumentException("Invalid image.");
        var cpu = Narrow(args, "cpu_count", checked((int)defaults.CpuCount));
        var memory = Narrow(args, "memory_size_mb", checked((int)defaults.MemorySizeInMB));
        var ttl = Narrow(args, "runtime_ttl_seconds", defaults.Limits.RuntimeTtlSeconds);
        var timeout = Narrow(args, "command_timeout_seconds", defaults.Limits.CommandTimeoutSeconds);
        var output = Narrow(args, "output_limit_bytes", defaults.Limits.OutputLimitBytes);
        var outputBudget = Narrow(args, "output_budget_bytes", defaults.Limits.CumulativeOutputBudgetBytes);
        var budget = defaults.Limits.TokenBudget;
        if (args.TryGetProperty("token_budget", out var value))
        {
            if (value.ValueKind == JsonValueKind.Null)
            {
                if (budget is not null)
                    throw new ArgumentException("Cannot remove token cap.");
            }
            else
                budget = Narrow(args, "token_budget", budget ?? SandboxLimits.MaxTokenBudget);
        }
        var policy = defaults.NetworkPolicy;
        // NarrowToAllowed starts from no network and keeps what the agent named, so that the dialog can show it.
        var narrowing = defaults.HostRequests == SandboxHostRequestMode.NarrowToAllowed;
        var requestedHosts = ImmutableArray<string>.Empty;
        if (narrowing)
            policy = new NetworkPolicy([]);
        if (args.TryGetProperty("allowed_hosts", out var hosts))
        {
            if (hosts.ValueKind != JsonValueKind.Array || hosts.GetArrayLength() > 64)
            {
                defaults.Diagnostic?.Invoke(SandboxMcpDiagnosticEvent.NetworkPolicyRejected);
                throw new ArgumentException("Invalid hosts.");
            }
            NetworkPolicy requested;
            try
            {
                requested = new NetworkPolicy(hosts.EnumerateArray().Select(h =>
                    h.ValueKind == JsonValueKind.String && h.GetString() is { Length: > 0 and <= 254 } host
                        ? host : throw new ArgumentException("Invalid host.")).ToArray());
            }
            catch (ArgumentException)
            {
                defaults.Diagnostic?.Invoke(SandboxMcpDiagnosticEvent.NetworkPolicyRejected);
                throw;
            }
            if (narrowing)
            {
                requestedHosts = requested.AllowedHosts;
                // A host that was not allowed is not added and does not reject the request. It is counted as refused.
                if (requested.AllowedHosts.Any(host => !defaults.NetworkPolicy.Covers(host)))
                    defaults.Diagnostic?.Invoke(SandboxMcpDiagnosticEvent.NetworkPolicyRejected);
                policy = new NetworkPolicy(requested.AllowedHosts.Where(defaults.NetworkPolicy.Covers).ToArray());
                if (policy.AllowedHosts.Length != defaults.NetworkPolicy.AllowedHosts.Length ||
                    policy.AllowedHosts.Except(
                        defaults.NetworkPolicy.AllowedHosts, StringComparer.Ordinal).Any())
                    defaults.Diagnostic?.Invoke(SandboxMcpDiagnosticEvent.NetworkPolicyNarrowed);
            }
            else
            {
                if (requested.AllowedHosts.Any(host => !defaults.NetworkPolicy.Covers(host)))
                {
                    defaults.Diagnostic?.Invoke(SandboxMcpDiagnosticEvent.NetworkPolicyRejected);
                    throw new ArgumentException("Cannot widen network policy.");
                }
                if (requested.AllowedHosts.Length != defaults.NetworkPolicy.AllowedHosts.Length ||
                    requested.AllowedHosts.Except(
                        defaults.NetworkPolicy.AllowedHosts, StringComparer.Ordinal).Any())
                {
                    defaults.Diagnostic?.Invoke(SandboxMcpDiagnosticEvent.NetworkPolicyNarrowed);
                }
                policy = requested;
            }
        }
        var config = new SandboxConfig(
            name, policy, new SandboxLimits(ttl, timeout, output, budget, outputBudget), checked((uint)cpu), checked((uint)memory));
        if (narrowing)
            SandboxRequestedDestinations.Record(config, requestedHosts);
        return config;
    }

    private static int Narrow(JsonElement args, string name, int maximum)
    {
        if (!args.TryGetProperty(name, out var value))
            return maximum;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var result) || result < 1 || result > maximum)
            throw new ArgumentException("Invalid limit.");
        return result;
    }

    private static ImmutableArray<string> BindCommand(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() is < 1 or > 128)
            throw new ArgumentException("Invalid argv.");
        var result = ImmutableArray.CreateBuilder<string>(value.GetArrayLength());
        var bytes = 0;
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String || item.GetString() is not { } text || text.Contains('\0'))
                throw new ArgumentException("Invalid argv item.");
            bytes = checked(bytes + strictUtf8.GetByteCount(text));
            if (bytes > 32768)
                throw new ArgumentException("Command too large.");
            result.Add(text);
        }
        if (string.IsNullOrWhiteSpace(result[0]))
            throw new ArgumentException("Invalid executable.");
        return result.MoveToImmutable();
    }

    private static object? AccountingToWire(ExecStreamAccounting? a) => a is null ? null : new
    {
        observed_bytes = a.ObservedBytes, head_bytes = a.HeadBytes, tail_bytes = a.TailBytes,
        retained_bytes = a.RetainedBytes, marker_bytes = a.MarkerBytes, delivered_bytes = a.DeliveredBytes,
        omitted_bytes = a.OmittedBytes, truncated = a.Truncated
    };

    private static object? BudgetToWire(ExecOutputBudget? b) => b is null ? null : new
    {
        limit_bytes = b.LimitBytes, used_bytes = b.UsedBytes, remaining_bytes = b.RemainingBytes
    };

    private static object ToWire(SandboxInstance instance) => new
    {
        sandbox_id = instance.Id, container_id = instance.ContainerId,
        state = instance.State.ToString().ToLowerInvariant(),
        created_at = instance.CreatedAt, expires_at = instance.ExpiresAt, tokens_used = instance.TokensUsed
    };

    internal static CallToolResult Failure(string code) => new()
    {
        IsError = true,
        Content = [new TextContentBlock { Text = code }]
    };

    // Block 1 is the bare code; block 2 is JSON detail. StructuredContent stays null.
    internal static CallToolResult Failure(string code, object detail) => new()
    {
        IsError = true,
        Content =
        [
            new TextContentBlock { Text = code },
            new TextContentBlock { Text = JsonSerializer.Serialize(detail, JsonOptions) }
        ]
    };

    internal static CallToolResult Result(object value)
    {
        var structured = JsonSerializer.SerializeToElement(value, JsonOptions);
        var text = structured.GetRawText();
        if (strictUtf8.GetByteCount(text) > BoundedMcpStream.ResponseLimit / 2)
            return Failure("OutputLimitExceeded");
        return new() { StructuredContent = structured, Content = [new TextContentBlock { Text = text }] };
    }
}

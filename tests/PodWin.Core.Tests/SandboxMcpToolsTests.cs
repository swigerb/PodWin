using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using PodWin.Core;
using PodWin.Core.Contracts;
using PodWin.McpServer;

namespace PodWin.Core.Tests;

public sealed class SandboxMcpToolsTests
{
    [Theory]
    [InlineData("*.example.com", "api.example.com")]
    [InlineData("*.example.com", "*.sub.example.com")]
    public async Task CreateAcceptsHostEntriesCoveredByTheUserPolicy(
        string userEntry, string requestedEntry)
    {
        var manager = new McpFakeManager();
        var diagnostics = new List<SandboxMcpDiagnosticEvent>();
        var tools = new SandboxMcpTools(manager, () => new SandboxServerDefaults(
            new NetworkPolicy([userEntry]),
            new SandboxLimits(),
            Diagnostic: diagnostics.Add));
        using var arguments = JsonDocument.Parse(
            $$"""{"image":"nginx","allowed_hosts":["{{requestedEntry}}"]}""");

        var result = await tools.CallAsync(
            "create_sandbox", arguments.RootElement, CancellationToken.None);

        Assert.NotEqual(true, result.IsError);
        Assert.Equal(
            [requestedEntry],
            manager.Config!.NetworkPolicy.AllowedHosts.ToArray());
        Assert.Equal([SandboxMcpDiagnosticEvent.NetworkPolicyNarrowed], diagnostics);
    }

    [Theory]
    [InlineData("*.example.com", "*.com")]
    [InlineData("*.example.com", "private.example.net")]
    [InlineData("api.example.com", "*.example.com")]
    [InlineData("*.sub.example.com", "*.example.com")]
    public async Task CreateRejectsUncoveredEntriesWithoutEchoAndRecordsFixedDiagnostic(
        string userEntry, string requestedEntry)
    {
        var manager = new McpFakeManager();
        var diagnostics = new List<SandboxMcpDiagnosticEvent>();
        var tools = new SandboxMcpTools(manager, () => new SandboxServerDefaults(
            new NetworkPolicy([userEntry]),
            new SandboxLimits(),
            Diagnostic: diagnostics.Add));
        using var arguments = JsonDocument.Parse(
            $$"""{"image":"nginx","allowed_hosts":["{{requestedEntry}}"]}""");

        var failure = await Assert.ThrowsAsync<McpProtocolException>(() =>
            tools.CallAsync("create_sandbox", arguments.RootElement, CancellationToken.None));

        Assert.Equal(McpErrorCode.InvalidParams, failure.ErrorCode);
        Assert.Contains("Invalid sandbox tool arguments.", failure.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(requestedEntry, failure.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, manager.Dispatches);
        Assert.Equal([SandboxMcpDiagnosticEvent.NetworkPolicyRejected], diagnostics);
    }
}

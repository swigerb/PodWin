using System.Runtime.Versioning;
using PodWin.Core;
using PodWin.McpServer;
using PodWin.Presentation;

namespace PodWin.App.AgentSandboxes;

[SupportedOSPlatform("windows")]
internal sealed class AgentMcpController : IAgentMcpController, IDisposable
{
    private readonly AgentMcpHost host;
    private readonly AgentSandboxSession session;
    private readonly IUiStrings strings;
    private readonly PodWinChannelCapabilities channelCapabilities;
    private readonly LocalDiagnostics diagnostics;
    private readonly SandboxHostRequestMode hostRequests;
    public AgentMcpController(AgentMcpHost host, AgentSandboxSession session, IUiStrings strings,
        PodWinChannelCapabilities channelCapabilities, LocalDiagnostics diagnostics,
        SandboxHostRequestMode hostRequests = SandboxHostRequestMode.Legacy)
    {
        this.host = host;
        this.session = session;
        this.strings = strings;
        this.channelCapabilities = channelCapabilities;
        this.diagnostics = diagnostics;
        this.hostRequests = hostRequests;
        host.Changed += HostChanged;
    }

    public event EventHandler? Changed;
    public bool IsEnabled => host.Endpoint is not null;
    public string Status => channelCapabilities.SupportsMcp
        ? AgentMcpText.ListenerStatus(strings, IsEnabled, host.FailureCode)
        : strings.GetString("AgentSandboxesListenerUnavailable");
    public AgentMcpState State => channelCapabilities.SupportsMcp
        ? AgentMcpText.State(IsEnabled, host.FailureCode)
        : AgentMcpState.Unavailable;
    public string ClientConfiguration => host.Endpoint is { } endpoint
        ? BuildClientConfiguration(channelCapabilities.Channel, endpoint.PipeName, endpoint.AppExecutable)
        : "";

    internal static string BuildClientConfiguration(RuntimeChannel channel, string pipeName, string appExecutable) =>
        McpClientConfigurations.Build(McpClientFormat.Json, McpClientLaunch.CommandFor(channel),
            ["--pipe", pipeName, "--app-executable", appExecutable]);

    public Task EnableAsync(Func<AgentSandboxSettings> defaults, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!channelCapabilities.SupportsMcp)
            throw new NotSupportedException("MCP is unavailable for this distribution channel.");
        host.EnableFromUserAction(() =>
        {
            var current = defaults();
            return new SandboxServerDefaults(
                // With destinations the saved hosts reach an agent only when the saved choice explains them. Without
                // destinations the saved hosts are read as 1.6.0 read them.
                hostRequests == SandboxHostRequestMode.NarrowToAllowed ? current.InForce : current.NetworkPolicy,
                current.Limits,
                current.CpuCount,
                current.MemorySizeInMB,
                RecordNetworkPolicyDiagnostic,
                hostRequests);
        });
        return Task.CompletedTask;
    }

    private void RecordNetworkPolicyDiagnostic(SandboxMcpDiagnosticEvent operation) =>
        diagnostics.Record(operation switch
        {
            SandboxMcpDiagnosticEvent.NetworkPolicyNarrowed =>
                DiagnosticEvent.AgentSandboxNetworkPolicyNarrowed,
            SandboxMcpDiagnosticEvent.NetworkPolicyRejected =>
                DiagnosticEvent.AgentSandboxNetworkPolicyRejected,
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        });

    public Task DisableAsync(CancellationToken token)
    {
        session.SetEnabled(false);
        return host.DisableAsync(token);
    }

    private void HostChanged(object? sender, EventArgs args)
    {
        session.SetEnabled(IsEnabled);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        session.SetEnabled(false);
        host.Changed -= HostChanged;
    }
}

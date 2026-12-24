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
    private readonly SandboxDestinationsAvailability? destinations;
    public AgentMcpController(AgentMcpHost host, AgentSandboxSession session, IUiStrings strings,
        PodWinChannelCapabilities channelCapabilities, LocalDiagnostics diagnostics,
        SandboxDestinationsAvailability? destinations = null)
    {
        this.host = host;
        this.session = session;
        this.strings = strings;
        this.channelCapabilities = channelCapabilities;
        this.diagnostics = diagnostics;
        this.destinations = destinations;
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
        host.EnableFromUserAction(() => ReadDefaults(defaults));
        return Task.CompletedTask;
    }

    // What an agent request is read against, taken for every request. With destinations the saved hosts reach an agent only
    // when the saved choice explains them, and a request is read as exactly what the agent named. Without destinations the
    // saved hosts are read as 1.6.0 read them. The answer is asked once here, so that the hosts and the mode agree, and it is
    // the answer that the dialogs ask as well.
    internal SandboxServerDefaults ReadDefaults(Func<AgentSandboxSettings> defaults)
    {
        var current = defaults();
        var narrowing = destinations?.IsAvailable == true;
        return new SandboxServerDefaults(
            narrowing ? current.InForce : current.NetworkPolicy,
            current.Limits,
            current.CpuCount,
            current.MemorySizeInMB,
            RecordNetworkPolicyDiagnostic,
            narrowing ? SandboxHostRequestMode.NarrowToAllowed : SandboxHostRequestMode.Legacy);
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

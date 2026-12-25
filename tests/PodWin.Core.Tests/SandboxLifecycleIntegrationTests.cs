using System.Collections.Immutable;
using System.Net;
using System.Runtime.InteropServices;
using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using PodWin.App.AgentSandboxes;
using PodWin.Core;
using PodWin.Core.Contracts;
using PodWin.Core.Egress;
using PodWin.McpServer;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class SandboxLifecycleIntegrationTests
{
    private static readonly string[] executionArgv = ["printf", "a b", ";not a shell"];

    [Fact]
    public async Task AgentCreateContainerFailureKeepsFixedMcpResult()
    {
        await using var h = new SandboxUiHarness();
        await h.View.SetMcpEnabledAsync(true, CancellationToken.None);
        h.Scopes.Owner.CreateContainerFailure = new WslcCommandException(
            31, "PRIVATE_CONTAINER_CREATE_FAILURE HCS_E_SERVICE_NOT_AVAILABLE");
        using var arguments = JsonDocument.Parse("""{"image":"nginx"}""");

        var result = await new SandboxMcpTools(h.Manager).CallAsync(
            "create_sandbox", arguments.RootElement, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal("SandboxOperationFailed",
            Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
        Assert.Null(result.StructuredContent);
        var wire = JsonSerializer.Serialize(result);
        Assert.DoesNotContain("PRIVATE_CONTAINER_CREATE_FAILURE", wire, StringComparison.Ordinal);
        Assert.DoesNotContain("HCS_E_SERVICE_NOT_AVAILABLE", wire, StringComparison.Ordinal);
        Assert.DoesNotContain("nginx", wire, StringComparison.Ordinal);
        Assert.DoesNotContain(h.Scopes.Owner.ContainerId, wire, StringComparison.Ordinal);
        Assert.DoesNotContain(h.Scopes.SessionName, wire, StringComparison.Ordinal);
        Assert.Equal(
            SandboxFailureOperation.AgentCreate,
            Assert.Single(h.Failures.Events).Operation);
        Assert.Empty(await h.Manager.ListAsync(CancellationToken.None));
    }

    public static TheoryData<int, string> AgentCreateCauses => new()
    {
        { unchecked((int)0x8004060B), "This version of PodWin does not support the installed version of WSL. Check the Microsoft Store for a PodWin update." },
        { unchecked((int)0x80040615), "The installed version of WSL is too old for this action. Run wsl --update in a terminal, then try again." },
        { unchecked((int)0x8004060C), "Your organization has turned off WSL containers on this PC. Contact your administrator." },
        { unchecked((int)0x8004060D), "Your organization does not allow images from this registry. Use an allowed registry, or contact your administrator." }
    };

    [Theory]
    [MemberData(nameof(AgentCreateCauses))]
    public async Task AgentCreateFailureTellsTheUserTheCauseOnTheAgentSandboxesPage(int hresult, string reason)
    {
        await using var h = new SandboxUiHarness();
        h.Failures.PageSignal = h.Session.ReportCreateFailure;
        await h.View.SetMcpEnabledAsync(true, CancellationToken.None);
        h.View.Activate();
        await h.View.RefreshAsync(CancellationToken.None);
#pragma warning disable CA2201 // The WinRT projection raises COMException for a failed HRESULT.
        h.Scopes.Owner.CreateContainerFailure = new COMException(@"PRIVATE_NATIVE_TEXT C:\secret", hresult);
#pragma warning restore CA2201
        using var arguments = JsonDocument.Parse("""{"image":"nginx"}""");

        var result = await new SandboxMcpTools(h.Manager).CallAsync(
            "create_sandbox", arguments.RootElement, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal("PodWin could not finish creating the sandbox.", h.View.LastAction);
        Assert.Equal(reason + " PodWin did not add an active sandbox to the Agent Sandboxes list.",
            h.View.LastActionErrorDetail);
        var shown = h.View.LastAction + h.View.LastActionErrorDetail;
        Assert.DoesNotContain("PRIVATE_NATIVE_TEXT", shown, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", shown, StringComparison.Ordinal);
        Assert.DoesNotContain("0x", shown, StringComparison.OrdinalIgnoreCase);
        Assert.Equal([WslcSdkFailures.Classify(hresult)], h.Failures.AgentCreateCauses);
        Assert.Empty(await h.Manager.ListAsync(CancellationToken.None));
    }

    [Fact]
    public async Task AgentCreateFailureWithoutAFixableCauseKeepsTheStandingDetail()
    {
        await using var h = new SandboxUiHarness();
        h.Failures.PageSignal = h.Session.ReportCreateFailure;
        await h.View.SetMcpEnabledAsync(true, CancellationToken.None);
        h.View.Activate();
        await h.View.RefreshAsync(CancellationToken.None);
#pragma warning disable CA2201 // The WinRT projection raises COMException for a failed HRESULT.
        h.Scopes.Owner.CreateContainerFailure = new COMException("PRIVATE_NATIVE_TEXT", unchecked((int)0x80004005));
#pragma warning restore CA2201
        using var arguments = JsonDocument.Parse("""{"image":"nginx"}""");

        await new SandboxMcpTools(h.Manager).CallAsync(
            "create_sandbox", arguments.RootElement, CancellationToken.None);

        Assert.Equal("PodWin did not add an active sandbox to the Agent Sandboxes list.", h.View.LastActionErrorDetail);
        Assert.Equal([WslcSdkFailure.None], h.Failures.AgentCreateCauses);
    }

    [Fact]
    public async Task OfficialSdkCreateShowsSameIdAndOneClickKillStopsOnlyExactRetainedOwnerDuringExec()
    {
        await using var h = new SandboxUiHarness();
        await h.View.SetMcpEnabledAsync(true, CancellationToken.None);
        var pair = McpTestStream.CreatePair();
        await using var clientWire = pair.Item1;
        await using var serverWire = pair.Item2;
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var tools = new SandboxMcpTools(h.Manager);
        var serving = SandboxMcpServer.RunAsync(serverWire, serverWire, tools.CallAsync, stop.Token);
        await using var client = await McpClient.CreateAsync(new StreamClientTransport(clientWire, clientWire),
            new McpClientOptions { ProtocolVersion = SandboxToolSchemas.ProtocolVersion }, cancellationToken: stop.Token);
        try
        {
            var result = await client.CallToolAsync("create_sandbox",
                new Dictionary<string, object?> { ["image"] = "nginx" }, cancellationToken: stop.Token);
            Assert.NotEqual(true, result.IsError);
            var wire = Assert.IsType<JsonElement>(result.StructuredContent);
            await h.View.RefreshAsync(stop.Token);
            var row = Assert.Single(h.View.Items);
            Assert.Equal(wire.GetProperty("sandbox_id").GetGuid(), row.Id);
            Assert.Equal(h.Scopes.Owner.ContainerId, row.ContainerId);
            Assert.Equal("Running", row.State);
            Assert.Equal("Unavailable", row.Tokens);
            Assert.StartsWith("TTL ends ", row.Caption, StringComparison.Ordinal);
            Assert.Equal(h.Clock.GetUtcNow(), wire.GetProperty("created_at").GetDateTimeOffset());
            h.Scopes.Owner.BlockExecution = true;
            var executing = client.CallToolAsync("exec_command", new Dictionary<string, object?>
            {
                ["sandbox_id"] = row.Id.ToString(), ["command"] = executionArgv
            }, cancellationToken: stop.Token).AsTask();
            await h.Scopes.Owner.Executing.Task.WaitAsync(stop.Token);
            await h.View.RefreshAsync(stop.Token);
            row = Assert.Single(h.View.Items);
            Assert.Equal("Command executing", row.Busy);
            Assert.True(row.KillCommand.CanExecute(null));
            var prompts = h.Dialogs.Operations.Count;
            await row.KillCommand.ExecuteAsync(null).WaitAsync(stop.Token);
            Assert.Equal(prompts, h.Dialogs.Operations.Count); // The click, not a second dialog, is the authority.
            Assert.Equal([row.ContainerId], h.Scopes.Owner.Kills);
            Assert.Equal("Stopped", Assert.Single(h.View.Items).State);
            Assert.Equal(LocalizationTests.English.GetString("AgentSandboxesStopConfirmed"), h.View.LastAction);
            Assert.True((await executing).IsError);
            await h.View.KillAsync(row.Id, stop.Token);
            Assert.Single(h.Scopes.Owner.Kills);
            await Assert.ThrowsAsync<SandboxConsentRequiredException>(() => h.Manager.KillAsync(row.Id, stop.Token));
            Assert.Empty(h.Scopes.Owner.Deletes);
            Assert.Equal(1, h.Scopes.Created);
            Assert.Equal([["info", "--format", "json"], ["info", "--format", "json"]], h.Scopes.Commands);
            Assert.Equal(executionArgv, h.Scopes.Owner.Argv.ToArray());
            Assert.DoesNotContain(await client.ListToolsAsync(cancellationToken: stop.Token), tool => tool.Name.Contains("kill", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            await stop.CancelAsync();
            try { await serving; }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        }
    }

    // Found with WSLc 3.1.0 on a real PC: the stop failed and the sandbox kept running, but the registry said Stopping, so the
    // button of the emergency stop stayed off and nobody could ask again.
    [Fact]
    public async Task AfterAStopThatFailedKillSwitchCanBeUsedAgain()
    {
        await using var h = new SandboxUiHarness();
        await h.View.SetMcpEnabledAsync(true, CancellationToken.None);
        await h.Manager.CreateAsync(h.Config, CancellationToken.None);
        await h.View.RefreshAsync(CancellationToken.None);
        var row = Assert.Single(h.View.Items);
        var changed = new List<string?>();
        row.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
#pragma warning disable CA2201 // The WinRT projection raises COMException for a failed HRESULT.
        h.Scopes.Owner.KillFailure = new COMException("PRIVATE_NATIVE_TEXT", unchecked((int)0x8001010E));
#pragma warning restore CA2201

        await row.KillCommand.ExecuteAsync(null);

        Assert.True(h.View.HasLastActionError);
        Assert.Contains("0x8001010E", h.View.LastActionErrorDetail, StringComparison.Ordinal);
        Assert.Same(row, Assert.Single(h.View.Items));
        Assert.Equal("Stopping", row.State);
        Assert.False(row.IsStopPending);
        Assert.False(row.IsKillOff);
        Assert.Contains("PodWin doesn't ask you to confirm.", row.KillHelp, StringComparison.Ordinal);
        Assert.Contains(nameof(row.IsStopPending), changed);
        Assert.Contains(nameof(row.IsKillOff), changed);
        Assert.Contains(nameof(row.KillHelp), changed);

        h.Scopes.Owner.KillFailure = null;
        await row.KillCommand.ExecuteAsync(null);

        Assert.Equal([row.ContainerId, row.ContainerId], h.Scopes.Owner.Kills);
        Assert.False(h.View.HasLastActionError);
        Assert.Equal("Stopped", row.State);
        Assert.True(row.IsKillOff);
        Assert.False(row.IsStopPending);

        // The sandbox stopped, so a third click asks for nothing.
        await row.KillCommand.ExecuteAsync(null);
        Assert.Equal(2, h.Scopes.Owner.Kills.Count);
    }

    [Fact]
    public async Task NetworkStatusPropagatesToTheViewModelSnapshotAndSurvivesStop()
    {
        var lease = SandboxTestEgress.NewLease(
            new NetworkPolicy(["example.com"]));
        await using var h = new SandboxUiHarness(network: new SandboxTestNetwork(lease));
        await h.View.SetMcpEnabledAsync(true, CancellationToken.None);

        var instance = await h.Manager.CreateAsync(h.Config, CancellationToken.None);
        await h.View.RefreshAsync(CancellationToken.None);
        var row = Assert.Single(h.View.Items);
        Assert.Same(lease, Assert.Single(h.Scopes.Owner.EgressLeases));
        Assert.Equal(SandboxNetworkState.Disabled, row.NetworkStatus!.State);

        await h.View.KillAsync(instance.Id, CancellationToken.None);
        await h.View.RefreshAsync(CancellationToken.None);

        Assert.Equal(SandboxNetworkState.Stopped,
            Assert.Single(h.View.Items).NetworkStatus!.State);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RowKillReachesRetainedOwnerWhileDisabledOrDisconnectedExecutionIgnoresCancellation(bool disconnected)
    {
        await using var h = new SandboxUiHarness();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var connection = new CancellationTokenSource();
        await h.View.SetMcpEnabledAsync(true, timeout.Token);
        var instance = await h.Manager.CreateAsync(h.Config, timeout.Token);
        var release = h.Scopes.Owner.ExecutionResult = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var executing = new SandboxMcpTools(h.Manager).CallAsync("exec_command",
            JsonSerializer.SerializeToElement(new { sandbox_id = instance.Id, command = executionArgv }), connection.Token);
        Task? disabling = null;
        Task? disposing = null;
        try
        {
            await h.Scopes.Owner.Executing.Task.WaitAsync(timeout.Token);
            if (disconnected)
                h.Session.SetEnabled(false); // The controller revokes admission on transport failure/disconnect.
            else
            {
                h.Controller.Drain = executing;
                disabling = h.Controller.DisableAsync(timeout.Token);
                Assert.False(disabling.IsCompleted);
            }
            await connection.CancelAsync();
            Assert.True(h.Scopes.Owner.ExecutionToken.IsCancellationRequested);
            Assert.False(executing.IsCompleted);
            await Assert.ThrowsAsync<SandboxConsentRequiredException>(() => h.Manager.KillAsync(instance.Id, timeout.Token));
            var replacement = h.Scopes.NextOwner = new SandboxTestOwner();
            h.Scopes.ReportedId = 999;
            await h.View.RefreshAsync(timeout.Token);
            var row = Assert.Single(h.View.Items);
            Assert.Equal(instance.Id, row.Id);
            Assert.True(row.KillCommand.CanExecute(null));
            var prompts = h.Dialogs.Operations.Count;
            await row.KillCommand.ExecuteAsync(null).WaitAsync(timeout.Token);
            Assert.Equal(prompts, h.Dialogs.Operations.Count);
            Assert.Equal([instance.ContainerId], h.Scopes.Owner.Kills);
            Assert.Empty(replacement.Kills);
            Assert.Empty(replacement.Deletes);
            Assert.Equal("Stopped", row.State);
            Assert.True(h.Manager.IsExecuting(instance.Id));
            Assert.False(executing.IsCompleted);
            Assert.False(h.Scopes.StorageDisposed);
            Assert.False(h.Scopes.Owner.Disposed);
            Assert.Empty(h.Scopes.Owner.Deletes);
            disposing = h.Manager.DisposeAsync().AsTask();
            Assert.False(disposing.IsCompleted);
            Assert.False(h.Scopes.StorageDisposed);
            Assert.False(h.Scopes.Owner.Disposed);
        }
        finally
        {
            release.TrySetResult(new(0, "", "", false));
            await executing.WaitAsync(timeout.Token);
            if (disabling is not null) await disabling.WaitAsync(timeout.Token);
            if (disposing is not null) await disposing.WaitAsync(timeout.Token);
        }
        Assert.True((await executing).IsError);
        Assert.True(h.Scopes.StorageDisposed);
        Assert.True(h.Scopes.Owner.Disposed);
        Assert.Empty(h.Scopes.Owner.Deletes);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task RefusedOrStaleConsentNeverAllocatesNativeOwner(bool accepted, bool invalidate)
    {
        await using var h = new SandboxUiHarness();
        await h.View.SetMcpEnabledAsync(true, CancellationToken.None);
        h.Dialogs.Accept = accepted;
        h.Dialogs.BeforeReturn = () => { if (invalidate) h.Session.SetEnabled(false); };
        await Assert.ThrowsAsync<SandboxConsentRequiredException>(() => h.Manager.CreateAsync(h.Config, CancellationToken.None));
        Assert.Equal(0, h.Scopes.Created);
        Assert.Empty(await h.Manager.ListAsync(CancellationToken.None));
    }

    [Fact]
    public async Task ImmutableConsentBindsConfigIdAndArgvAndOwnerSwapCannotRedirectDispatch()
    {
        await using var h = new SandboxUiHarness();
        await h.View.SetMcpEnabledAsync(true, CancellationToken.None);
        var created = await h.Manager.CreateAsync(h.Config, CancellationToken.None);
        var request = Assert.Single(h.Dialogs.Operations);
        Assert.Same(h.Config, request.Config);
        Assert.Equal(created.Id, request.Id);
        h.Scopes.ReportedId = 999; // Ambient discovery and the factory's next owner cannot replace a retained lease.
        var replacement = h.Scopes.NextOwner = new SandboxTestOwner();
        await h.Manager.ExecuteAsync(created.Id, ["echo"], CancellationToken.None);
        Assert.Equal(["echo"], h.Scopes.Owner.Argv.ToArray());
        var execute = h.Dialogs.Operations.Last();
        Assert.Equal(SandboxOperation.Execute, execute.Operation);
        Assert.Equal(created.Id, execute.Id);
        Assert.Same(h.Config, execute.Config);
        Assert.Equal(["echo"], execute.Argv.ToArray());
        Assert.Empty(replacement.Argv);
        await h.View.KillAsync(created.Id, CancellationToken.None);
        Assert.Empty(replacement.Kills);
        Assert.Empty(replacement.Deletes);
        Assert.Equal([created.ContainerId], h.Scopes.Owner.Kills);
        Assert.Empty(h.Scopes.Owner.Deletes);
        Assert.Equal(1, h.Scopes.Created);
    }

    [Fact]
    public async Task SdkDisconnectDuringPendingUiConsentCannotDispatchAfterTheDialogCompletes()
    {
        await using var h = new SandboxUiHarness();
        await h.View.SetMcpEnabledAsync(true, CancellationToken.None);
        var pending = h.Dialogs.Pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var prompted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Dialogs.BeforeReturn = () => prompted.TrySetResult();
        var (clientWire, serverWire) = McpTestStream.CreatePair();
        await using var clientStream = clientWire;
        await using var serverStream = serverWire;
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var tools = new SandboxMcpTools(h.Manager);
        var serving = SandboxMcpServer.RunAsync(serverWire, serverWire, tools.CallAsync, stop.Token);
        var client = await McpClient.CreateAsync(new StreamClientTransport(clientWire, clientWire),
            new McpClientOptions { ProtocolVersion = SandboxToolSchemas.ProtocolVersion }, cancellationToken: stop.Token);
        var request = client.CallToolAsync("create_sandbox", new Dictionary<string, object?> { ["image"] = "nginx" },
            cancellationToken: stop.Token).AsTask();
        await prompted.Task.WaitAsync(stop.Token);
        await client.DisposeAsync();
        await stop.CancelAsync();
        pending.TrySetResult(true);
        await Assert.ThrowsAnyAsync<Exception>(() => request);
        try { await serving; }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        Assert.Equal(0, h.Scopes.Created);
        Assert.Empty(await h.Manager.ListAsync(CancellationToken.None));
    }

    [Fact]
    public async Task ProductionNetworkRefusalAfterUiConsentDoesNotAllocate()
    {
        await using var h = new SandboxUiHarness(refuseNetwork: true);
        await h.View.SetMcpEnabledAsync(true, CancellationToken.None);
        await Assert.ThrowsAsync<SandboxCapabilityUnavailableException>(() => h.Manager.CreateAsync(h.Config, CancellationToken.None));
        Assert.Single(h.Dialogs.Operations);
        Assert.Equal(0, h.Scopes.Created);
        Assert.Empty(h.View.Items);
    }

    [Fact]
    public async Task RaisedOutputBudgetTakesEffectOnlyThroughFreshCreateConsent()
    {
        await using var h = new SandboxUiHarness();
        await h.Settings.LoadAsync(CancellationToken.None);
        await h.View.SetMcpEnabledAsync(true, CancellationToken.None);

        var tools = new SandboxMcpTools(h.Manager, () =>
        {
            var defaults = h.Controller.Defaults!();
            return new SandboxServerDefaults(defaults.NetworkPolicy, defaults.Limits,
                defaults.CpuCount, defaults.MemorySizeInMB);
        });

        using var createAArgs = JsonDocument.Parse("""{"image":"nginx"}""");
        var createA = await tools.CallAsync("create_sandbox", createAArgs.RootElement, CancellationToken.None);
        Assert.NotEqual(true, createA.IsError);
        var instanceA = Assert.IsType<JsonElement>(createA.StructuredContent);
        var idA = instanceA.GetProperty("sandbox_id").GetGuid();
        Assert.Equal(4 * AgentSandboxSettings.BytesPerMiB,
            h.Dialogs.Operations[^1].Config.Limits.CumulativeOutputBudgetBytes);

        using var execAArgs = JsonDocument.Parse(
            $$"""{"sandbox_id":"{{idA:D}}","command":["echo"]}""");
        var execA = await tools.CallAsync("exec_command", execAArgs.RootElement, CancellationToken.None);
        Assert.NotEqual(true, execA.IsError);
        var execAWire = Assert.IsType<JsonElement>(execA.StructuredContent);
        Assert.Equal(4 * AgentSandboxSettings.BytesPerMiB,
            execAWire.GetProperty("output_budget").GetProperty("limit_bytes").GetInt64());

        Assert.True(await h.Settings.SetAgentSandboxOutputBudgetAsync(8, CancellationToken.None));

        execA = await tools.CallAsync("exec_command", execAArgs.RootElement, CancellationToken.None);
        Assert.NotEqual(true, execA.IsError);
        execAWire = Assert.IsType<JsonElement>(execA.StructuredContent);
        Assert.Equal(4 * AgentSandboxSettings.BytesPerMiB,
            execAWire.GetProperty("output_budget").GetProperty("limit_bytes").GetInt64());

        using var destroyAArgs = JsonDocument.Parse(
            $$"""{"sandbox_id":"{{idA:D}}"}""");
        var destroyA = await tools.CallAsync("destroy_sandbox", destroyAArgs.RootElement, CancellationToken.None);
        Assert.NotEqual(true, destroyA.IsError);

        var scopesBeforeDeclinedCreate = h.Scopes.Created;
        h.Dialogs.Accept = false;
        createA = await tools.CallAsync("create_sandbox", createAArgs.RootElement, CancellationToken.None);
        Assert.True(createA.IsError);
        Assert.Equal("ConsentRequired",
            Assert.IsType<TextContentBlock>(Assert.Single(createA.Content)).Text);
        Assert.Equal(8 * AgentSandboxSettings.BytesPerMiB,
            h.Dialogs.Operations[^1].Config.Limits.CumulativeOutputBudgetBytes);
        Assert.Equal(scopesBeforeDeclinedCreate, h.Scopes.Created);

        h.Dialogs.Accept = true;
        createA = await tools.CallAsync("create_sandbox", createAArgs.RootElement, CancellationToken.None);
        Assert.NotEqual(true, createA.IsError);
        instanceA = Assert.IsType<JsonElement>(createA.StructuredContent);
        var idB = instanceA.GetProperty("sandbox_id").GetGuid();

        using var execBArgs = JsonDocument.Parse(
            $$"""{"sandbox_id":"{{idB:D}}","command":["echo"]}""");
        var execB = await tools.CallAsync("exec_command", execBArgs.RootElement, CancellationToken.None);
        Assert.NotEqual(true, execB.IsError);
        var execBWire = Assert.IsType<JsonElement>(execB.StructuredContent);
        Assert.Equal(8 * AgentSandboxSettings.BytesPerMiB,
            execBWire.GetProperty("output_budget").GetProperty("limit_bytes").GetInt64());
    }

    [Fact]
    public async Task McpDenyAllCreateReachesDeclinedConsentOnceWithoutAllocation()
    {
        await using var h = new SandboxUiHarness(network: new NetworkPolicyEnforcer());
        var result = await CreateThroughMcpAsync(h, [], """{"image":"nginx"}""");
        await AssertRefusedWithoutAllocationAsync(h, result, "ConsentRequired", prompts: 1);
    }

    [Fact]
    public async Task McpNarrowedDenyAllCreateReachesDeclinedConsentOnceWithoutAllocation()
    {
        await using var h = new SandboxUiHarness(network: new NetworkPolicyEnforcer());
        var result = await CreateThroughMcpAsync(h, ["example.com"], """{"image":"nginx","allowed_hosts":[]}""");
        await AssertRefusedWithoutAllocationAsync(h, result, "ConsentRequired", prompts: 1);
    }

    [Fact]
    public async Task McpInheritedSavedSingleHostIsCapabilityUnavailableBeforeConsent()
    {
        await using var h = new SandboxUiHarness(network: new NetworkPolicyEnforcer());
        var result = await CreateThroughMcpAsync(h, ["example.com"], """{"image":"nginx"}""");
        await AssertRefusedWithoutAllocationAsync(h, result, "CapabilityUnavailable", prompts: 0);
    }

    [Fact]
    public async Task McpExplicitSavedSingleHostIsCapabilityUnavailableBeforeConsent()
    {
        await using var h = new SandboxUiHarness(network: new NetworkPolicyEnforcer());
        var result = await CreateThroughMcpAsync(h, ["example.com"], """{"image":"nginx","allowed_hosts":["example.com"]}""");
        await AssertRefusedWithoutAllocationAsync(h, result, "CapabilityUnavailable", prompts: 0);
    }

    [Fact]
    public async Task McpNarrowedWildcardHostIsCapabilityUnavailableBeforeConsentWhileFeatureIsOff()
    {
        await using var h = new SandboxUiHarness(network: new NetworkPolicyEnforcer());
        var result = await CreateThroughMcpAsync(
            h,
            ["*.example.com"],
            """{"image":"nginx","allowed_hosts":["api.example.com"]}""");
        await AssertRefusedWithoutAllocationAsync(h, result, "CapabilityUnavailable", prompts: 0);
    }

    private static async Task<CallToolResult> CreateThroughMcpAsync(SandboxUiHarness h, string[] savedHosts, string arguments)
    {
        await h.View.SetMcpEnabledAsync(true, CancellationToken.None);
        h.Dialogs.Accept = false;
        var defaults = new SandboxServerDefaults(new NetworkPolicy(savedHosts), new SandboxLimits());
        using var document = JsonDocument.Parse(arguments);
        return await new SandboxMcpTools(h.Manager, () => defaults)
            .CallAsync("create_sandbox", document.RootElement, CancellationToken.None);
    }

    private static async Task AssertRefusedWithoutAllocationAsync(SandboxUiHarness h, CallToolResult result, string code, int prompts)
    {
        Assert.True(result.IsError);
        Assert.Equal(code, Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
        Assert.Equal(prompts, h.Dialogs.Operations.Count);
        Assert.Equal(0, h.Scopes.Created);
        Assert.Empty(await h.Manager.ListAsync(CancellationToken.None));
    }
}

internal sealed class SandboxUiHarness : IAsyncDisposable
{
    public AgentSandboxSession Session { get; } = new();
    public SandboxTestDialogs Dialogs { get; } = new();
    public ImmediateSandboxDispatcher Dispatcher { get; } = new();
    public SandboxTestController Controller { get; }
    public SandboxTestSettings Store { get; } = new();
    public SandboxTestScopes Scopes { get; } = new();
    public SandboxTestFailureReporter Failures { get; } = new();
    public TimeProvider Clock { get; } = new SandboxTestClock();
    public WslcSandboxManager Manager { get; }
    public AgentSandboxConsent Consent { get; }
    public AgentSandboxesViewModel View { get; }
    public SettingsViewModel Settings { get; }
    public SandboxConfig Config { get; } = new("nginx", new NetworkPolicy(["example.com"]), new SandboxLimits());

    public SandboxUiHarness(bool refuseNetwork = false, ISandboxNetworkEnforcer? network = null)
    {
        Controller = new(Session);
        Consent = new(Session, Dialogs, Dispatcher);
        Settings = new(Store, LocalizationTests.English);
        ISandboxNetworkEnforcer enforcer = network ?? (refuseNetwork ? new RefusingSandboxNetworkEnforcer() : new SandboxTestNetwork());
        Manager = new(Scopes, new(Consent,
            enforcer,
            new AbsentSandboxTokenMeter(), new RefusingSandboxReclaimer()), Clock, Failures);
        View = new(Manager, Consent, Controller, Dialogs, Dispatcher, Settings,
            LocalizationTests.English, PodWinChannelCapabilities.Direct);
    }
    public async ValueTask DisposeAsync()
    {
        View.Dispose();
        await Manager.DisposeAsync();
    }
}

internal sealed class SandboxTestClock : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => new(2026, 11, 16, 0, 0, 0, TimeSpan.Zero);
}

internal sealed class ImmediateSandboxDispatcher : IAgentSandboxDispatcher
{
    public bool TryEnqueue(Action action) { action(); return true; }
}

internal sealed class SandboxTestDialogs : IAgentSandboxDialogs
{
    public bool Accept { get; set; } = true;
    public int EnablePrompts { get; private set; }
    public Action? BeforeReturn { get; set; }
    public TaskCompletionSource<bool>? Pending { get; set; }
    public TaskCompletionSource<bool>? PendingEnable { get; set; }
    public List<(SandboxOperation Operation, SandboxConfig Config, Guid Id, ImmutableArray<string> Argv)> Operations { get; } = [];
    public Task<bool> ConfirmEnableAsync(CancellationToken token)
    {
        EnablePrompts++;
        return PendingEnable?.Task.WaitAsync(token) ?? Task.FromResult(Accept);
    }
    public Task<bool> ConfirmOperationAsync(SandboxOperation operation, SandboxConfig config, Guid id, ImmutableArray<string> argv, CancellationToken token)
    {
        Operations.Add((operation, config, id, argv));
        BeforeReturn?.Invoke();
        return Pending?.Task.WaitAsync(token) ?? Task.FromResult(Accept);
    }
}

internal sealed class SandboxTestController(AgentSandboxSession session) : IAgentMcpController
{
    public event EventHandler? Changed;
    public bool IsEnabled => session.IsEnabled;
    public string Status => IsEnabled ? "Serving" : "Disabled";
    public string ClientConfiguration => IsEnabled ? "test-only" : "";
    public AgentMcpState State => IsEnabled ? AgentMcpState.Serving : AgentMcpState.Disabled;
    public int Enables { get; private set; }
    public Func<AgentSandboxSettings>? Defaults { get; private set; }
    public Task? Drain { get; set; }
    public Task EnableAsync(Func<AgentSandboxSettings> defaults, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Enables++;
        Defaults = defaults;
        session.SetEnabled(true);
        Changed?.Invoke(this, EventArgs.Empty);
        return Task.CompletedTask;
    }
    public Task DisableAsync(CancellationToken token)
    {
        session.SetEnabled(false);
        Changed?.Invoke(this, EventArgs.Empty);
        return Drain ?? Task.CompletedTask;
    }
}

internal sealed class SandboxTestSettings : ISettingsStore
{
    public AppSettings Settings { get; set; } = new(Appearance.Dark);
    public bool FailSave { get; set; }
    public Task<SettingsLoadResult> LoadAsync(CancellationToken token) => Task.FromResult(new SettingsLoadResult(Settings));
    public Task SaveAsync(AppSettings settings, CancellationToken token)
    {
        if (FailSave) throw new IOException("private data must not be shown");
        Settings = settings;
        return Task.CompletedTask;
    }
}

internal sealed class SandboxTestNetwork : ISandboxNetworkEnforcer
{
    private readonly SandboxEgressLease? egressLease;
    public SandboxTestNetwork(SandboxEgressLease? egressLease = null) =>
        this.egressLease = egressLease;

    public Task<ISandboxNetworkEnforcementLease?> EnforceAsync(NetworkPolicy policy, CancellationToken token) =>
        Task.FromResult<ISandboxNetworkEnforcementLease?>(
            egressLease is null ? new Lease() : egressLease);
    private sealed class Lease : ISandboxNetworkEnforcementLease
    {
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

internal sealed class SandboxTestScopes : ISandboxOwnerScopeFactory, ISessionOwnerFactory, ISessionStorage, ISessionStorageLease, ICommandRunner
{
    public SandboxTestOwner Owner { get; } = new();
    public SandboxTestOwner? NextOwner { get; set; }
    public int Created { get; private set; }
    public long ReportedId { get; set; } = 1;
    public List<IReadOnlyList<string>> Commands { get; } = [];
    public string SessionName { get; private set; } = "";
    public string StoragePath => "in-memory-test-storage";
    public bool StorageDisposed { get; private set; }
    public RuntimeSession? ExpectedSession { get; private set; }
    public OwnedSessionService CreateScope(Guid sandboxId)
    {
        Created++;
        return new(this, this, new WslcClient(this));
    }
    public ISessionOwner Create(SessionCreationRequest request, string storagePath)
    {
        SessionName = request.Name;
        return NextOwner ?? Owner;
    }
    public ISessionStorageLease CreateNew(SessionCreationRequest request) => this;
    public ISessionStorageLease OpenExisting(SessionCreationRequest request) => throw new NotSupportedException();
    public void MarkReady(RuntimeSession session) => ExpectedSession = session;
    public void Rebind(RuntimeSession session) => ExpectedSession = session;
    public void Dispose() => StorageDisposed = true;
    public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        Commands.Add(arguments.ToArray());
        Assert.Equal(["info", "--format", "json"], arguments);
        var sessions = Owner.Registered
            ? $$"""[{"ID":{{ReportedId}},"Name":"{{SessionName}}"}]"""
            : "[]";
        return Task.FromResult(new CommandResult(0,
            """{"Client":{"Version":"3.0.4"},"Server":{"SessionManagerVersion":"3.0.3","Sessions":""" + sessions + "}}", ""));
    }
}

internal sealed class SandboxTestFailureReporter : ISandboxFailureReporter
{
    public List<(SandboxFailureOperation Operation, int ErrorCode)> Events { get; } = [];
    public List<WslcSdkFailure> AgentCreateCauses { get; } = [];
    // Stands in for the App's reporter, which records the code and then tells the Agent Sandboxes page.
    public Action<WslcSdkFailure>? PageSignal { get; set; }
    public void Report(SandboxFailureOperation operation, int errorCode) => Events.Add((operation, errorCode));
    public void ReportAgentCreate(int errorCode, WslcSdkFailure cause)
    {
        Report(SandboxFailureOperation.AgentCreate, errorCode);
        AgentCreateCauses.Add(cause);
        PageSignal?.Invoke(cause);
    }
}

internal sealed class SandboxTestOwner : ISandboxSessionOwner, ISandboxEgressOwner
{
    public event Action? Terminated;
    public bool Registered { get; private set; }
    public string ContainerId { get; } = "exact-owned-container";
    public List<string> Kills { get; } = [];
    public Exception? KillFailure { get; set; }
    public List<string> Deletes { get; } = [];
    public ImmutableArray<string> Argv { get; private set; } = [];
    public bool BlockExecution { get; set; }
    public TaskCompletionSource<ExecResult>? ExecutionResult { get; set; }
    public CancellationToken ExecutionToken { get; private set; }
    public bool Disposed { get; private set; }
    public Exception? CreateContainerFailure { get; set; }
    public List<SandboxEgressLease> EgressLeases { get; } = [];
    public TaskCompletionSource Executing { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public void Start() => Registered = true;
    public SessionState ObserveState() => SessionState.Running;
    public void Terminate() => Terminated?.Invoke();
    public void Dispose() => Disposed = true;
    public Task<string> CreateContainerAsync(SandboxConfig config, CancellationToken token) =>
        CreateContainerFailure is { } failure ? Task.FromException<string>(failure) : Task.FromResult(ContainerId);
    public Task<string> CreateContainerAsync(
        SandboxConfig config,
        SandboxEgressLease egress,
        CancellationToken token)
    {
        EgressLeases.Add(egress);
        return CreateContainerFailure is { } failure
            ? Task.FromException<string>(failure)
            : Task.FromResult(ContainerId);
    }
    public Task AttachEgressAsync(
        string exactContainerId,
        SandboxEgressLease egress,
        CancellationToken token) =>
        throw new NotSupportedException();
    public async Task<ExecResult> ExecuteAsync(string exactContainerId, ImmutableArray<string> command, SandboxLimits limits, CancellationToken token)
    {
        Assert.Equal(ContainerId, exactContainerId);
        Argv = command;
        ExecutionToken = token;
        Executing.TrySetResult();
        if (ExecutionResult is { } result) return await result.Task; // Intentionally ignores cancellation until drained.
        if (BlockExecution) await Task.Delay(Timeout.InfiniteTimeSpan, token);
        return new(0, "", "", false);
    }
    public Task KillAsync(string exactContainerId, CancellationToken token)
    {
        Kills.Add(exactContainerId);
        return KillFailure is { } failure ? Task.FromException(failure) : Task.CompletedTask;
    }
    public Task DestroyAsync(string exactContainerId, CancellationToken token) { Deletes.Add(exactContainerId); return Task.CompletedTask; }
}

internal static class SandboxTestEgress
{
    public static SandboxEgressLease NewLease(NetworkPolicy policy) =>
        new(policy, new EgressServices(
            new FailingResolver(),
            new FailingConnector(),
            new FailingLocalAddresses(),
            TimeProvider.System));

    private sealed class FailingResolver : IEgressResolver
    {
        public Task<IReadOnlyList<IPAddress>> ResolveAsync(
            string host,
            CancellationToken token) =>
            throw new NotSupportedException();
    }

    private sealed class FailingConnector : IEgressConnector
    {
        public Task<Stream> ConnectAsync(
            IPEndPoint endpoint,
            CancellationToken token) =>
            throw new NotSupportedException();
    }

    private sealed class FailingLocalAddresses : ILocalAddressSource
    {
        public IReadOnlyCollection<IPAddress> GetLocalAddresses() =>
            throw new NotSupportedException();
    }
}

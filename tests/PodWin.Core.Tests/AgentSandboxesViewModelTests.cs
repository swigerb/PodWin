using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using PodWin.App.AgentSandboxes;
using PodWin.Core;
using PodWin.Core.Contracts;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class AgentSandboxesViewModelTests
{
    private static readonly string[] actionUids =
        ["AgentSandboxesEnable", "AgentSandboxesDisable", "AgentSandboxesRefresh", "AgentSandboxesRetainedRefresh"];
    [Fact]
    public async Task SavedPreferenceAndNavigationNeverEnableListenerAndSavePreservesAppearanceAndPlacement()
    {
        await using var h = new SandboxUiHarness();
        var placement = new WindowPlacement(1, 10, 20, 800, 600, false, new("primary", 0, 0, 1920, 1080, 1, true));
        h.Store.Settings = new(Appearance.Light, placement, new(true, new NetworkPolicy(["example.com"]), new SandboxLimits(), 4, 4096));
        h.View.Activate();
        await h.View.RefreshAsync(CancellationToken.None);
        Assert.False(h.Session.IsEnabled);
        Assert.Equal(0, h.Controller.Enables);
        Assert.Equal(0, h.Dialogs.EnablePrompts);
        await h.View.SetMcpEnabledAsync(true, CancellationToken.None);
        Assert.Equal(1, h.Controller.Enables);
        Assert.Equal(1, h.Dialogs.EnablePrompts);
        Assert.Equal(Appearance.Light, h.Store.Settings.Appearance);
        Assert.Same(placement, h.Store.Settings.Placement);
        Assert.True(h.Store.Settings.AgentSandboxes!.Enabled);
        Assert.Equal(4u, h.Controller.Defaults!().CpuCount);
        await h.View.SetMcpEnabledAsync(false, CancellationToken.None);
        Assert.False(h.Session.IsEnabled);
        Assert.False(h.Store.Settings.AgentSandboxes.Enabled);
        Assert.Equal("", h.View.ClientConfiguration);
    }

    [Fact]
    public async Task SaveFailureIsVisibleAndDoesNotConvertPreferenceIntoAuthority()
    {
        await using var h = new SandboxUiHarness();
        h.Store.FailSave = true;
        await h.View.SetMcpEnabledAsync(true, CancellationToken.None);
        Assert.True(h.View.IsMcpEnabled); // Explicit launch action succeeded; only persistence failed.
        Assert.Contains("could not be saved", h.View.LastAction, StringComparison.Ordinal);
        Assert.Null(h.Store.Settings.AgentSandboxes);
        Assert.DoesNotContain("private data", h.View.LastAction, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ConsentPendingKeepsEnableVisibleButDisabledAndDoesNotStartListener()
    {
        await using var h = new SandboxUiHarness();
        h.Dialogs.PendingEnable = new(TaskCreationOptions.RunContinuationsAsynchronously);

        var enable = h.View.SetMcpEnabledAsync(true, CancellationToken.None);
        while (h.Dialogs.EnablePrompts == 0)
            await Task.Delay(1);

        Assert.True(h.View.IsEnableActionVisible);
        Assert.False(h.View.IsDisableActionVisible);
        Assert.False(h.View.EnableCommand.CanExecute(null));
        Assert.Equal("Enabling…", h.View.EnableActionText);
        Assert.Equal("MCP off", h.View.McpBadgeText);
        Assert.False(h.Controller.IsEnabled);
        Assert.Equal(0, h.Controller.Enables);

        h.Dialogs.PendingEnable.SetResult(false);
        await enable;

        Assert.True(h.View.IsEnableActionVisible);
        Assert.False(h.View.IsDisableActionVisible);
        Assert.True(h.View.EnableCommand.CanExecute(null));
        Assert.Equal("Enable MCP for this launch", h.View.EnableActionText);
        Assert.False(h.Controller.IsEnabled);
        Assert.Equal(0, h.Controller.Enables);
    }

    [Fact]
    public async Task ListenerStartFailureReturnsToAnActionableEnableState()
    {
        await using var h = new SandboxUiHarness();
        var controller = new FailingEnableController();
        using var view = BuildMcpView(h, controller);

        await view.SetMcpEnabledAsync(true, CancellationToken.None);

        Assert.True(view.IsEnableActionVisible);
        Assert.False(view.IsDisableActionVisible);
        Assert.True(view.EnableCommand.CanExecute(null));
        Assert.False(controller.IsEnabled);
        Assert.Equal(1, controller.EnableCalls);
        Assert.Contains("0x", view.LastAction, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CanceledOrUnprovenancedKillCannotDispatchAndRowConsentDoesNotLeak(bool enabled)
    {
        await using var h = new SandboxUiHarness();
        await h.View.SetMcpEnabledAsync(true, CancellationToken.None);
        var instance = await h.Manager.CreateAsync(h.Config, CancellationToken.None);
        if (!enabled) await h.Controller.DisableAsync(CancellationToken.None);
        await Assert.ThrowsAsync<SandboxConsentRequiredException>(() => h.Manager.KillAsync(instance.Id, CancellationToken.None));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            h.Consent.KillFromUserActionAsync(h.Manager, instance.Id, new CancellationToken(true)));
        Assert.Empty(h.Scopes.Owner.Kills);
        await h.View.KillAsync(instance.Id, CancellationToken.None);
        Assert.Equal([instance.ContainerId], h.Scopes.Owner.Kills);
        await Assert.ThrowsAsync<SandboxConsentRequiredException>(() => h.Manager.KillAsync(instance.Id, CancellationToken.None));
        Assert.Empty(h.Scopes.Owner.Deletes);
    }

    [Fact]
    public async Task StoppingRowCannotBeKilledAgain()
    {
        await using var h = new SandboxUiHarness();
        var id = Guid.NewGuid();
        h.View.Items.Add(new(
            SampleInstance(id, state: SandboxState.Stopping), null, null, h.View));

        await h.View.KillAsync(id, CancellationToken.None);

        Assert.Empty(h.Scopes.Owner.Kills);
        Assert.Equal("This sandbox is already stopping. Wait for its state to update.", h.View.LastAction);
        Assert.False(h.View.HasLastActionError);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RowKillAuthoritySurvivesListenerChangesButIsExactSingleUseAndCannotEscape(bool enabled)
    {
        await using var h = new SandboxUiHarness();
        await h.View.SetMcpEnabledAsync(true, CancellationToken.None);
        var instance = await h.Manager.CreateAsync(h.Config, CancellationToken.None);
        var prompts = h.Dialogs.Operations.Count;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? escaped = null;
        var bridge = new NotificationManager
        {
            KillAction = async (id, token) =>
            {
                escaped = Task.Run(async () =>
                {
                    await release.Task;
                    await Assert.ThrowsAsync<SandboxConsentRequiredException>(() => h.Manager.KillAsync(id, CancellationToken.None));
                }, CancellationToken.None);
                await Task.Yield();
                h.Session.SetEnabled(enabled);
                await Assert.ThrowsAsync<SandboxConsentRequiredException>(() =>
                    h.Consent.AuthorizeAsync(SandboxOperation.Kill, h.Config, Guid.NewGuid(), [], token));
                await h.Manager.KillAsync(id, token);
                await Assert.ThrowsAsync<SandboxConsentRequiredException>(() => h.Manager.KillAsync(id, token));
            }
        };
        try { await h.Consent.KillFromUserActionAsync(bridge, instance.Id, CancellationToken.None); }
        finally { release.TrySetResult(); }
        await escaped!.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal([instance.ContainerId], h.Scopes.Owner.Kills);
        Assert.Equal(prompts, h.Dialogs.Operations.Count);
        Assert.Empty(h.Scopes.Owner.Deletes);
    }

    [Fact]
    public async Task CanceledInFlightRowAuthorityCannotBeReusedWithAnUncanceledToken()
    {
        await using var h = new SandboxUiHarness();
        await h.View.SetMcpEnabledAsync(true, CancellationToken.None);
        var instance = await h.Manager.CreateAsync(h.Config, CancellationToken.None);
        using var cancel = new CancellationTokenSource();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? escaped = null;
        var bridge = new NotificationManager
        {
            KillAction = async (id, token) =>
            {
                escaped = Task.Run(async () =>
                {
                    await release.Task;
                    await Assert.ThrowsAsync<SandboxConsentRequiredException>(() => h.Manager.KillAsync(id, CancellationToken.None));
                }, CancellationToken.None);
                await Task.Yield();
                await cancel.CancelAsync();
                await h.Manager.KillAsync(id, CancellationToken.None);
            }
        };
        try
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                h.Consent.KillFromUserActionAsync(bridge, instance.Id, cancel.Token));
        }
        finally { release.TrySetResult(); }
        await escaped!.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Empty(h.Scopes.Owner.Kills);
        Assert.Empty(h.Scopes.Owner.Deletes);
    }

    [Theory]
    [InlineData(SandboxOperation.Create)]
    [InlineData(SandboxOperation.Execute)]
    [InlineData(SandboxOperation.Destroy)]
    [InlineData(SandboxOperation.Reclaim)]
    public async Task NonKillConsentRequiresAnEnabledUnchangedListener(SandboxOperation operation)
    {
        await using var h = new SandboxUiHarness();
        var id = Guid.NewGuid();
        await Assert.ThrowsAsync<SandboxConsentRequiredException>(() =>
            h.Consent.AuthorizeAsync(operation, h.Config, id, [], CancellationToken.None));
        Assert.Empty(h.Dialogs.Operations);
        h.Session.SetEnabled(true);
        h.Dialogs.BeforeReturn = () => { h.Session.SetEnabled(false); h.Session.SetEnabled(true); };
        await Assert.ThrowsAsync<SandboxConsentRequiredException>(() =>
            h.Consent.AuthorizeAsync(operation, h.Config, id, [], CancellationToken.None));
        Assert.Equal(operation, Assert.Single(h.Dialogs.Operations).Operation);
        Assert.Equal(0, h.Scopes.Created);
    }

    [Fact]
    public async Task EmptyStateRequiresASuccessfulSnapshotAndIsRemovedOnFailureOrNewRows()
    {
        var manager = new NotificationManager { Empty = true };
        using var vm = Create(manager, new ImmediateSandboxDispatcher());
        var changes = new List<bool>();
        var visibilityChanges = new List<string?>();
        vm.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(vm.IsEmpty)) changes.Add(vm.IsEmpty);
            if (args.PropertyName == nameof(vm.IsEmptyStateVisible))
                visibilityChanges.Add(args.PropertyName);
        };
        Assert.False(vm.IsEmpty);
        await vm.RefreshAsync(CancellationToken.None);
        Assert.True(vm.IsEmpty);
        manager.Fail = true;
        await vm.RefreshAsync(CancellationToken.None);
        Assert.False(vm.IsEmpty);
        Assert.True(vm.IsStale);
        manager.Fail = false;
        await vm.RefreshAsync(CancellationToken.None);
        Assert.True(vm.IsEmpty);
        manager.Empty = false;
        await vm.RefreshAsync(CancellationToken.None);
        Assert.False(vm.IsEmpty);
        Assert.Single(vm.Items);
        Assert.Equal([true, false, true, false], changes);
        Assert.Equal(4, visibilityChanges.Count);
        Assert.False(vm.IsEmptyStateVisible);
    }

    [Fact]
    public async Task FailedRefreshRetainsRowsAndMarksSnapshotStale()
    {
        var manager = new NotificationManager();
        var dispatcher = new ImmediateSandboxDispatcher();
        using var vm = Create(manager, dispatcher);
        await vm.RefreshAsync(CancellationToken.None);
        var row = Assert.Single(vm.Items);
        manager.Fail = true;
        await vm.RefreshAsync(CancellationToken.None);
        Assert.Same(row, Assert.Single(vm.Items));
        Assert.True(vm.IsStale);
        Assert.False(vm.IsEmpty);
        Assert.Contains("last known", vm.Notice, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", vm.Notice, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NoticeIsHiddenForEmptyStateAndShownForFailureOrStaleSnapshot()
    {
        var manager = new NotificationManager { Empty = true };
        using var vm = Create(manager, new ImmediateSandboxDispatcher());
        await vm.RefreshAsync(CancellationToken.None);
        Assert.True(vm.IsEmpty);
        Assert.False(vm.IsNoticeVisible);
        Assert.False(vm.IsNoticeCaptionVisible);
        Assert.False(vm.IsStaleNoticeVisible);

        manager.Fail = true;
        await vm.RefreshAsync(CancellationToken.None);
        Assert.False(vm.IsEmpty);
        Assert.True(vm.IsStale);
        Assert.True(vm.IsNoticeVisible);
        Assert.False(vm.IsNoticeCaptionVisible);
        Assert.True(vm.IsStaleNoticeVisible);

        manager.Fail = false;
        manager.Empty = false;
        await vm.RefreshAsync(CancellationToken.None);
        Assert.False(vm.IsStale);
        Assert.True(vm.IsNoticeVisible);
        Assert.True(vm.IsNoticeCaptionVisible);
        Assert.False(vm.IsStaleNoticeVisible);
    }

    [Fact]
    public async Task ChangedFloodIsBoundedToOneQueuedRefreshAndOneLatestSnapshotThenUnsubscribes()
    {
        var manager = new NotificationManager();
        var dispatcher = new QueuedDispatcher();
        using var vm = Create(manager, dispatcher);
        vm.Activate();
        for (var index = 0; index < 10000; index++) manager.Notify();
        Assert.Single(dispatcher.Actions);
        var blocked = new TaskCompletionSource<ImmutableArray<SandboxInstance>>(TaskCreationOptions.RunContinuationsAsynchronously);
        manager.Block = blocked;
        dispatcher.RunOne(); // One asynchronous cached read in flight.
        for (var index = 0; index < 10000; index++) manager.Notify();
        Assert.Empty(dispatcher.Actions);
        Assert.Equal(1, manager.Reads);
        blocked.SetResult([manager.Instance with { TokensUsed = 41 }]);
        await dispatcher.RunUntilAsync(() => manager.Reads == 2 && vm.Items.Count == 1);
        await dispatcher.RunUntilAsync(() => dispatcher.Actions.IsEmpty);
        Assert.Equal(1, manager.MaxConcurrent);
        Assert.Equal(2, manager.Reads);
        vm.Deactivate();
        var reads = manager.Reads;
        manager.Notify();
        Assert.Empty(dispatcher.Actions);
        Assert.Equal(reads, manager.Reads);
        Assert.Equal(0, manager.Subscribers);
    }

    [Fact]
    public async Task LateUncooperativeReadCannotReplaceSnapshotAfterDeactivationOrDisposal()
    {
        var blocked = new TaskCompletionSource<ImmutableArray<SandboxInstance>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var manager = new NotificationManager { Block = blocked };
        var dispatcher = new QueuedDispatcher();
        var vm = Create(manager, dispatcher);
        vm.Activate();
        dispatcher.RunOne();
        vm.Deactivate();
        vm.Dispose();
        blocked.SetResult([manager.Instance]);
        await Task.Delay(30);
        while (!dispatcher.Actions.IsEmpty) dispatcher.RunOne();
        Assert.Empty(vm.Items);
        Assert.Equal(0, manager.Subscribers);
        Assert.Throws<ObjectDisposedException>(vm.Activate);
    }

    [Fact]
    public async Task CanceledConfirmationNeverAllocatesOrDispatches()
    {
        await using var h = new SandboxUiHarness();
        await h.View.SetMcpEnabledAsync(true, CancellationToken.None);
        using var cancel = new CancellationTokenSource();
        h.Dialogs.BeforeReturn = cancel.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => h.Manager.CreateAsync(h.Config, cancel.Token));
        Assert.Equal(0, h.Scopes.Created);
    }

    [Fact]
    public async Task McpStateDrivesTitleActionsAndClientConfiguration()
    {
        await using var h = new SandboxUiHarness();
        h.View.Activate();
        // Precondition: settings are loaded and the saved preference is off; the no-op disable only loads and saves that state.
        await h.View.SetMcpEnabledAsync(false, CancellationToken.None);
        Assert.True(h.Store.Settings.AgentSandboxes is null or { Enabled: false });
        Assert.False(h.Session.IsEnabled);
        Assert.Equal(0, h.Dialogs.EnablePrompts);
        Assert.Equal(AgentMcpState.Disabled, h.View.McpState);
        Assert.Equal("MCP is off", h.View.McpStateTitle);
        Assert.False(h.View.HasClientConfiguration);
        Assert.True(h.View.EnableCommand.CanExecute(null));
        Assert.False(h.View.DisableCommand.CanExecute(null));

        await h.View.SetMcpEnabledAsync(true, CancellationToken.None);
        Assert.Equal(AgentMcpState.Serving, h.View.McpState);
        Assert.Equal("MCP is on for this launch", h.View.McpStateTitle);
        Assert.Equal(h.Controller.ClientConfiguration, h.View.ClientConfiguration);
        Assert.True(h.View.HasClientConfiguration);
        Assert.False(h.View.EnableCommand.CanExecute(null));
        Assert.True(h.View.DisableCommand.CanExecute(null));

        await h.View.DisableCommand.ExecuteAsync(null);
        Assert.False(h.Session.IsEnabled);
        Assert.Equal(AgentMcpState.Disabled, h.View.McpState);
        Assert.Equal("MCP is off", h.View.McpStateTitle);
        Assert.False(h.View.HasClientConfiguration);
    }

    [Fact]
    public async Task SavedOnPreferenceWithoutEndpointCanOnlyClearThePreference()
    {
        await using var h = new SandboxUiHarness();
        h.Store.Settings = new(Appearance.Dark, null, new(true, new NetworkPolicy(["example.com"]), new SandboxLimits(), 4, 4096));
        h.View.Activate();
        await h.View.RefreshAsync(CancellationToken.None);
        Assert.True(h.Store.Settings.AgentSandboxes!.Enabled);
        Assert.False(h.Session.IsEnabled);
        Assert.Equal(AgentMcpState.Disabled, h.View.McpState);
        Assert.True(h.View.DisableCommand.CanExecute(null));

        await h.View.DisableCommand.ExecuteAsync(null);
        Assert.False(h.Store.Settings.AgentSandboxes!.Enabled);
        Assert.Equal(4u, h.Store.Settings.AgentSandboxes.CpuCount);
        Assert.Equal(4096u, h.Store.Settings.AgentSandboxes.MemorySizeInMB);
        Assert.Equal(0, h.Controller.Enables);
        Assert.Equal(0, h.Dialogs.EnablePrompts);
        Assert.False(h.Session.IsEnabled);
        Assert.Equal(AgentMcpState.Disabled, h.View.McpState);
        Assert.False(h.View.DisableCommand.CanExecute(null));
    }

    [Fact]
    public async Task EnableStaysVisibleAndDisabledUntilTheListenerIsActive()
    {
        var gate = new PhaseGate("load");
        var store = new GatedSettingsStore(gate)
        {
            Settings = new(Appearance.Dark, null, new(false, new NetworkPolicy([]), new SandboxLimits(), 3, 3072)),
        };
        var controller = new GatedController(gate);
        var strings = LocalizationTests.English;
        var settings = new SettingsViewModel(store, strings);
        using var vm = new AgentSandboxesViewModel(null!, null!, controller, new SandboxTestDialogs(),
            new ImmediateSandboxDispatcher(), settings, strings, PodWinChannelCapabilities.Direct);
        var visibilityChanges = new List<string?>();
        vm.PropertyChanged += (_, e) => visibilityChanges.Add(e.PropertyName);

        void AssertExactlyOneAction(bool enableVisible, string badgeKey)
        {
            Assert.NotEqual(vm.IsEnableActionVisible, vm.IsDisableActionVisible);
            Assert.Equal(enableVisible, vm.IsEnableActionVisible);
            Assert.Equal(!enableVisible, vm.IsDisableActionVisible);
            Assert.Equal(strings.GetString(badgeKey), vm.McpBadgeText);
        }

        AssertExactlyOneAction(enableVisible: true, "AgentSandboxesMcpBadgeOff");

        var enable = vm.EnableCommand.ExecuteAsync(null);
        await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Contains(nameof(vm.IsEnableActionVisible), visibilityChanges);
        Assert.False(controller.IsEnabled);
        AssertExactlyOneAction(enableVisible: true, "AgentSandboxesMcpBadgeOff");
        Assert.Equal(strings.GetString("AgentSandboxesEnabling"), vm.EnableActionText);
        Assert.False(vm.EnableCommand.CanExecute(null));
        Assert.False(vm.IsDisableActionVisible);

        gate.Release.SetResult();
        await enable.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(controller.IsEnabled);
        AssertExactlyOneAction(enableVisible: false, "AgentSandboxesMcpBadgeOn");

        visibilityChanges.Clear();
        await vm.DisableCommand.ExecuteAsync(null);
        Assert.False(controller.IsEnabled);
        Assert.Contains(nameof(vm.IsDisableActionVisible), visibilityChanges);
        AssertExactlyOneAction(enableVisible: true, "AgentSandboxesMcpBadgeOff");
    }

    [Theory]
    [InlineData("load")]
    [InlineData("start")]
    [InlineData("save")]
    public async Task DisableCancelingPendingEnableLeavesListenerAndPreferenceOff(string phase)
    {
        var gate = new PhaseGate(phase);
        var store = new GatedSettingsStore(gate)
        {
            Settings = new(Appearance.Dark, null, new(true, new NetworkPolicy([]), new SandboxLimits(), 3, 3072)),
        };
        var controller = new GatedController(gate);
        var dialogs = new SandboxTestDialogs();
        var strings = LocalizationTests.English;
        var settings = new SettingsViewModel(store, strings);
        using var vm = new AgentSandboxesViewModel(null!, null!, controller, dialogs, new ImmediateSandboxDispatcher(),
            settings, strings, PodWinChannelCapabilities.Direct);

        var enable = vm.EnableCommand.ExecuteAsync(null);
        await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        var enableChanges = 0;
        var disableChanges = 0;
        vm.EnableCommand.CanExecuteChanged += (_, _) => enableChanges++;
        vm.DisableCommand.CanExecuteChanged += (_, _) => disableChanges++;
        var disable = vm.DisableCommand.ExecuteAsync(null);
        gate.Release.SetResult();

        await enable.WaitAsync(TimeSpan.FromSeconds(5));
        await disable.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(controller.IsEnabled);
        Assert.False(store.Settings.AgentSandboxes!.Enabled);
        var reloaded = new SettingsViewModel(store, strings);
        await reloaded.LoadAsync(CancellationToken.None);
        Assert.False(reloaded.CurrentAgentSandboxes.Enabled);
        Assert.False(settings.CurrentAgentSandboxes.Enabled);
        Assert.Equal(Appearance.Dark, store.Settings.Appearance);
        Assert.Equal(3u, store.Settings.AgentSandboxes.CpuCount);
        Assert.Equal(3072u, store.Settings.AgentSandboxes.MemorySizeInMB);
        Assert.Equal(strings.GetString("AgentSandboxesPreferenceSaved"), vm.LastAction);
        Assert.NotEqual(strings.GetString("AgentSandboxesListenerCanceled"), vm.LastAction);
        Assert.DoesNotMatch(HResultPattern(strings.GetString("AgentSandboxesListenerFailed")), vm.LastAction);
        Assert.True(vm.EnableCommand.CanExecute(null));
        Assert.False(vm.DisableCommand.CanExecute(null));
        Assert.True(enableChanges > 0);
        Assert.True(disableChanges > 0);
        if (phase == "load")
        {
            Assert.Equal(0, dialogs.EnablePrompts);
            Assert.Equal(0, controller.Enables);
        }
    }

    [Fact]
    public async Task NewestDisableWinsOverTwoPendingEnables()
    {
        var gate = new PhaseGate("save");
        var store = new GatedSettingsStore(gate)
        {
            SaveUninterruptibly = true,
            Settings = new(Appearance.Dark, null, new(true, new NetworkPolicy([]), new SandboxLimits(), 3, 3072)),
        };
        var controller = new GatedController(gate);
        var dialogs = new SandboxTestDialogs();
        var strings = LocalizationTests.English;
        var settings = new SettingsViewModel(store, strings);
        using var vm = new AgentSandboxesViewModel(null!, null!, controller, dialogs, new ImmediateSandboxDispatcher(),
            settings, strings, PodWinChannelCapabilities.Direct);

        var enable1 = vm.EnableCommand.ExecuteAsync(null);
        await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var enable2 = vm.SetMcpEnabledAsync(true, CancellationToken.None);
        var disable3 = vm.DisableCommand.ExecuteAsync(null);
        gate.Release.SetResult();

        await enable1.WaitAsync(TimeSpan.FromSeconds(5));
        await enable2.WaitAsync(TimeSpan.FromSeconds(5));
        await disable3.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(store.Settings.AgentSandboxes!.Enabled);
        Assert.Equal(Appearance.Dark, store.Settings.Appearance);
        Assert.Equal(3u, store.Settings.AgentSandboxes.CpuCount);
        Assert.Equal(3072u, store.Settings.AgentSandboxes.MemorySizeInMB);
        Assert.False(controller.IsEnabled);
        var reloaded = new SettingsViewModel(store, strings);
        await reloaded.LoadAsync(CancellationToken.None);
        Assert.False(reloaded.CurrentAgentSandboxes.Enabled);
        Assert.False(settings.CurrentAgentSandboxes.Enabled);
        Assert.Equal(strings.GetString("AgentSandboxesPreferenceSaved"), vm.LastAction);
        Assert.True(vm.EnableCommand.CanExecute(null));
        Assert.False(vm.DisableCommand.CanExecute(null));
    }

    [Fact]
    public void SandboxXamlUsesThemeResourcesAccessibleActionsAndNoGlobalKillBusyGate()
    {
        var assembly = typeof(AgentSandboxesViewModelTests).Assembly;
        using var stream = assembly.GetManifestResourceStream("PodWin.UiSource.AgentSandboxesPage.xaml");
        var page = XDocument.Load(stream!);
        var kill = Assert.Single(page.Descendants(), element => (string?)element.Attribute("Command") == "{x:Bind KillCommand}");
        Assert.Equal("{x:Bind presentation:AgentSandboxItemViewModel.KillAutomationId(Id)}", (string?)kill.Attribute("AutomationProperties.AutomationId"));
        Assert.Equal("{x:Bind KillName}", (string?)kill.Attribute("AutomationProperties.Name"));
        Assert.Equal("{x:Bind local:AgentSandboxesPage.CanKillSandbox(IsKillOff, KillCommand.IsRunning), Mode=OneWay}",
            (string?)kill.Attribute("IsEnabled"));
        var remove = Assert.Single(page.Descendants(), element =>
            (string?)element.Attribute("Command") == "{x:Bind RemoveCommand}");
        Assert.Equal("{x:Bind RemoveName}", (string?)remove.Attribute("AutomationProperties.Name"));
        Assert.Equal(
            "{x:Bind presentation:RetainedSandboxStorageItemViewModel.RemoveAutomationId(Id)}",
            (string?)remove.Attribute("AutomationProperties.AutomationId"));
        Assert.Equal("{StaticResource PodWinCriticalButtonStyle}", (string?)remove.Attribute("Style"));
        Assert.DoesNotContain(page.Descendants().Attributes(), a => a.Name.LocalName is "Foreground" or "Background" &&
            !a.Value.StartsWith("{ThemeResource", StringComparison.Ordinal));
        var resources = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Localization", "Resources.resw"))
            .Root!.Elements("data").ToDictionary(e => (string)e.Attribute("name")!, e => (string)e.Element("value")!);
        Assert.Equal("Agent Sandboxes", resources["CommandPaletteAgentSandboxes"]);
        var keys = actionUids
            .Select(uid => resources[$"{uid}.AccessKey"]).ToArray();
        using var shellStream = assembly.GetManifestResourceStream("PodWin.UiSource.MainWindow.xaml");
        var shell = XDocument.Load(shellStream!);
        var shellKeys = shell.Descendants().Attributes("AccessKey").Select(a => a.Value).Append("S");
        Assert.Empty(keys.Intersect(shellKeys, StringComparer.OrdinalIgnoreCase));
        Assert.Equal(keys.Length, keys.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public async Task NoticesRowTextAndKillNameComeFromLocalizedResources()
    {
        var pseudo = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Localization", "Resources.resw"))
            .Root!.Elements("data").ToDictionary(e => (string)e.Attribute("name")!,
                e => LocalizationTests.PseudoLocalize((string)e.Element("value")!));
        var manager = new NotificationManager();
        var dialogs = new SandboxTestDialogs { Accept = false };
        using var vm = Create(manager, new ImmediateSandboxDispatcher(), new ResourceStrings(key => pseudo[key]), dialogs,
            new FixedZoneTimeProvider(deadlineZone));
        Assert.Equal(pseudo["AgentSandboxesNoSnapshot"], vm.Notice);
        Assert.Equal(pseudo["AgentSandboxesListenerDisabled"], vm.HostStatus);

        await vm.RefreshAsync(CancellationToken.None);
        Assert.Equal(pseudo["AgentSandboxesCached"], vm.Notice);
        var row = Assert.Single(vm.Items);
        var instance = manager.Instance;
        Assert.StartsWith(ExpectedDeadline(pseudo["AgentSandboxCaptionDeadline"], instance.ExpiresAt, vm.Now), row.Caption,
            StringComparison.Ordinal);
        Assert.Equal(pseudo["AgentSandboxTokensUnavailable"], row.Tokens);
        Assert.Equal(pseudo["AgentSandboxActivityUnavailable"], row.Busy);
        Assert.Equal(pseudo["AgentSandboxPolicyUnavailable"], row.Policy);
        Assert.Equal(string.Format(CultureInfo.CurrentCulture, pseudo["AgentSandboxKillName"], instance.Id), row.KillName);

        await vm.KillAsync(instance.Id, new CancellationToken(true));
        Assert.Equal(pseudo["AgentSandboxesStopCanceled"], vm.LastAction);
        manager.Fail = true;
        await vm.KillAsync(instance.Id, CancellationToken.None);
        Assert.Equal(pseudo["AgentSandboxesStopFailed"], vm.LastAction);
        Assert.Equal(pseudo["AgentSandboxesStopFailedTitle"], vm.LastActionTitle);
        Assert.Matches(HResultPattern(pseudo["AgentSandboxesStopFailedDetail"]), vm.LastActionErrorDetail);
        Assert.True(vm.HasLastActionError);
        Assert.Equal(string.Format(CultureInfo.CurrentCulture, pseudo["AgentSandboxesRefreshFailed"], new IOException().HResult),
            vm.Notice);

        await vm.SetMcpEnabledAsync(true, CancellationToken.None);
        Assert.Equal(pseudo["AgentSandboxesListenerNotAuthorized"], vm.LastAction);
        dialogs.Accept = true;
        await vm.SetMcpEnabledAsync(true, CancellationToken.None);
        Assert.Equal(pseudo["AgentSandboxesPreferenceSaved"], vm.LastAction);
    }

    [Theory]
    [InlineData(-1, "Expired")]
    [InlineData(0, "Expired")]
    [InlineData(30, "1 min left")]
    [InlineData(59 * 60, "59 min left")]
    [InlineData(59 * 60 + 59, "1 h 00 min left")]
    [InlineData(60 * 60, "1 h 00 min left")]
    [InlineData(2 * 3600 + 5 * 60, "2 h 05 min left")]
    public void FormatRemainingRoundsUpAndSwitchesToHoursAtSixtyMinutes(int seconds, string expected) =>
        Assert.Equal(expected, AgentSandboxItemViewModel.FormatRemaining(LocalizationTests.English, TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void CaptionStartsWithTheLocalDeadlineEvenWhenNoOtherFactsAreKnown()
    {
        using var vm = Create(new NotificationManager(), new ImmediateSandboxDispatcher(),
            clock: new FixedZoneTimeProvider(deadlineZone));
        var instance = SampleInstance(Guid.NewGuid());
        var row = new AgentSandboxItemViewModel(instance, null, null, vm);

        Assert.True(row.HasCaption);
        Assert.Equal(ExpectedDeadline(LocalizationTests.English.GetString("AgentSandboxCaptionDeadline"),
            instance.ExpiresAt, vm.Now) + " \u00B7 Output usage and limit unavailable", row.Caption);
    }

    [Fact]
    public void CaptionOmitsUnknownExecutionAndPolicyFacts()
    {
        using var vm = Create(new NotificationManager(), new ImmediateSandboxDispatcher(),
            clock: new FixedZoneTimeProvider(deadlineZone));
        var instance = SampleInstance(Guid.NewGuid(), tokens: 41);
        var row = new AgentSandboxItemViewModel(instance, null, null, vm);

        Assert.True(row.HasCaption);
        var deadline = ExpectedDeadline(LocalizationTests.English.GetString("AgentSandboxCaptionDeadline"),
            instance.ExpiresAt, vm.Now);
        Assert.Equal(deadline + " \u00B7 Output usage and limit unavailable \u00B7 41 tokens used", row.Caption);
    }

    [Theory]
    [InlineData(786432L, 4194304, "Output 768 KB of 4 MB used")]
    [InlineData(1572864L, 1048576, "Output 1.5 MB of 1 MB used")]
    [InlineData(0L, null, "Output 0 bytes used; limit unavailable")]
    [InlineData(33554432L, null, "Output 32 MB used; limit unavailable")]
    [InlineData(null, 4194304, "Output usage unavailable; limit 4 MB")]
    public void OutputCaptionFormatsZeroUnknownAndOverLimit(long? used, int? limit, string expected) =>
        Assert.Equal(expected, AgentSandboxItemViewModel.FormatOutput(LocalizationTests.English, used, limit));

    [Fact]
    public void OutputCaptionFormatsUnknownLimit()
    {
        Assert.Equal("Output usage and limit unavailable",
            AgentSandboxItemViewModel.FormatOutput(LocalizationTests.English, null, null));
    }

    [Theory]
    [InlineData(0L, "0 bytes")]
    [InlineData(1L, "1 byte")]
    [InlineData(512L, "512 bytes")]
    [InlineData(1023L, "1023 bytes")]
    [InlineData(1024L, "1 KB")]
    [InlineData(1536L, "1.5 KB")]
    [InlineData(1048576L, "1 MB")]
    [InlineData(1572864L, "1.5 MB")]
    [InlineData(1099511627776L, "1 TB")]
    [InlineData(long.MaxValue, "8 EB")]
    public void BinarySizeFormatterUses1024UnitsAndAtMostOneDecimal(long bytes, string expected) =>
        Assert.Equal(expected, BinarySizeFormatter.Format(bytes, CultureInfo.InvariantCulture));

    [Fact]
    public void BinarySizeFormatterUsesTheRequestedCulture()
    {
        Assert.Equal("1,5 KB",
            BinarySizeFormatter.Format(1536, CultureInfo.GetCultureInfo("de-DE")));
        Assert.Throws<ArgumentOutOfRangeException>(() => BinarySizeFormatter.Format(-1, CultureInfo.InvariantCulture));
    }

    [Fact]
    public void BinarySizeFormatterRejectsOverflowingRuntimeText()
    {
        const string value = "100000000000000000 PB";

        Assert.False(BinarySizeFormatter.TryParse(value, out var bytes));
        Assert.Equal(0, bytes);
        Assert.Equal(value, BinarySizeFormatter.Format(value, CultureInfo.InvariantCulture));
    }

    [Fact]
    public void ActivityChangeRefreshesOutputUsageInTheExistingRow()
    {
        var manager = new OutputActivityManager();
        using var vm = Create(manager, new ImmediateSandboxDispatcher());
        vm.Activate();
        var row = Assert.Single(vm.Items);
        Assert.Contains("Output 0 bytes of 1 MB used", row.Caption, StringComparison.Ordinal);
        Assert.Equal(1, manager.Reads);

        manager.UsedBytes = 1572864;
        manager.Notify();

        Assert.Same(row, Assert.Single(vm.Items));
        Assert.Equal(2, manager.Reads);
        Assert.Contains("Output 1.5 MB of 1 MB used", row.Caption, StringComparison.Ordinal);
    }

    [Fact]
    public void CaptionListsExecutionPolicyAndTokensInOrder()
    {
        using var vm = Create(new NotificationManager(), new ImmediateSandboxDispatcher(),
            clock: new FixedZoneTimeProvider(deadlineZone));
        var config = new SandboxConfig("alpine:3.20", new NetworkPolicy(["example.com"]), new SandboxLimits());
        var instance = SampleInstance(Guid.NewGuid(), tokens: 1234);
        var row = new AgentSandboxItemViewModel(instance, true, config, vm);

        var deadline = ExpectedDeadline(LocalizationTests.English.GetString("AgentSandboxCaptionDeadline"),
            instance.ExpiresAt, vm.Now);
        Assert.Equal(deadline +
            " \u00B7 Command executing \u00B7 Allowlist: example.com (requested; enforcement not qualified)" +
            " \u00B7 Output usage unavailable; limit 4 MB \u00B7 1,234 tokens used",
            row.Caption);
        Assert.DoesNotContain("[", row.Caption, StringComparison.Ordinal);
        Assert.DoesNotContain("\"", row.Caption, StringComparison.Ordinal);
        Assert.Equal("1,234", row.Tokens);
    }

    [Fact]
    public void CaptionShowsDenyAllAsWordsAndKeepsTheHonestyQualifier()
    {
        using var vm = Create(new NotificationManager(), new ImmediateSandboxDispatcher(),
            clock: new FixedZoneTimeProvider(deadlineZone));
        var config = new SandboxConfig("alpine:3.20", new NetworkPolicy([]), new SandboxLimits());
        var row = new AgentSandboxItemViewModel(SampleInstance(Guid.NewGuid()), null, config, vm);

        Assert.Contains("Allowlist: none (deny all) (requested; enforcement not qualified)",
            row.Caption, StringComparison.Ordinal);
        Assert.DoesNotContain("[", row.Caption, StringComparison.Ordinal);
        Assert.DoesNotContain("]", row.Caption, StringComparison.Ordinal);
        Assert.DoesNotContain("\"", row.Caption, StringComparison.Ordinal);
        Assert.Contains("requested; enforcement not qualified", row.CaptionToolTip, StringComparison.Ordinal);
    }

    [Fact]
    public void AllowlistEscapesInvisibleTextAndKeepsTheFullListInTheTooltip()
    {
        string[] hosts =
        [
            "one.example",
            "two\u000a.example",
            "three\u202e.example",
            "four.example"
        ];

        var summary = AgentSandboxItemViewModel.FormatAllowlist(LocalizationTests.English, hosts);
        var full = AgentSandboxItemViewModel.FormatAllowlist(LocalizationTests.English, hosts, truncate: false);

        Assert.Equal(
            @"Allowlist: one.example, two\u000a.example, three\u202e.example, +1 more",
            summary);
        Assert.Equal(
            @"Allowlist: one.example, two\u000a.example, three\u202e.example, four.example",
            full);
        Assert.DoesNotContain('\n', summary);
        Assert.DoesNotContain('\u202e', summary);
        Assert.Contains("four.example", full, StringComparison.Ordinal);
    }

    [Fact]
    public void CaptionTruncatesTheAllowlistButItsTooltipKeepsEveryHost()
    {
        using var vm = Create(new NotificationManager(), new ImmediateSandboxDispatcher());
        string[] hosts = ["one.example", "two.example", "three.example", "four.example"];
        var config = new SandboxConfig("alpine:3.20", new NetworkPolicy(hosts), new SandboxLimits());
        var row = new AgentSandboxItemViewModel(SampleInstance(Guid.NewGuid()), null, config, vm);

        Assert.Contains("one.example, two.example, three.example, +1 more", row.Caption,
            StringComparison.Ordinal);
        Assert.DoesNotContain("+1 more", row.CaptionToolTip, StringComparison.Ordinal);
        Assert.Contains("one.example, two.example, three.example, four.example", row.CaptionToolTip,
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(SandboxState.Running, ContainerStateTone.Running, false)]
    [InlineData(SandboxState.Stopping, ContainerStateTone.Attention, true)]
    [InlineData(SandboxState.Stopped, ContainerStateTone.Neutral, true)]
    [InlineData(SandboxState.Destroyed, ContainerStateTone.Neutral, false)]
    public void SandboxStateSelectsTheSemanticToneAndWhetherKillSwitchIsOff(
        SandboxState state, ContainerStateTone tone, bool killOff)
    {
        using var vm = Create(new NotificationManager(), new ImmediateSandboxDispatcher());
        var row = new AgentSandboxItemViewModel(
            SampleInstance(Guid.NewGuid(), state: state), null, null, vm);

        Assert.Equal(tone, row.StateTone);
        Assert.Equal(tone == ContainerStateTone.Running, row.IsRunningState);
        Assert.Equal(tone == ContainerStateTone.Attention, row.IsAttentionState);
        Assert.Equal(tone == ContainerStateTone.Neutral, row.IsNeutralState);
        Assert.Equal(string.Format(CultureInfo.CurrentCulture, LocalizationTests.English.GetString(
            killOff ? "AgentSandboxKillRetryHelp" : "AgentSandboxKillHelp"),
            LocalizationTests.English.GetString("AgentSandboxKillTag")), row.KillHelp);
        Assert.Equal(killOff, row.IsKillOff);
        // Only a stop that is still under way says Stopping… on the button.
        Assert.Equal(state == SandboxState.Stopping, row.IsStopPending);
    }

    [Theory]
    [InlineData(6, false, false)]
    [InlineData(5, true, false)]
    [InlineData(0, true, true)]
    [InlineData(-1, true, true)]
    public void TtlUrgencyStartsAtFiveMinutesAndIncludesExpired(int remainingMinutes, bool urgent, bool expired)
    {
        var now = new DateTimeOffset(2030, 1, 2, 12, 0, 0, TimeSpan.Zero);
        using var vm = Create(new NotificationManager(), new ImmediateSandboxDispatcher(),
            clock: new ManualTimeProvider(now));
        var row = new AgentSandboxItemViewModel(
            SampleInstance(Guid.NewGuid(), expiresAt: now.AddMinutes(remainingMinutes)), null, null, vm);

        Assert.Equal(urgent, row.IsTtlUrgent);
        Assert.Equal(!urgent, row.IsTtlNeutral);
        Assert.Equal(expired, row.IsExpired);
    }

    [Fact]
    public void DeadlineUsesShortTimeTodayAndGeneralDateOnAnotherDay()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("deadline-zone", TimeSpan.FromHours(-5), "Deadline", "Deadline");
        var now = new DateTimeOffset(2030, 6, 10, 17, 0, 0, TimeSpan.Zero);
        var today = new DateTimeOffset(2030, 6, 10, 21, 38, 0, TimeSpan.Zero);
        var tomorrow = new DateTimeOffset(2030, 6, 11, 15, 5, 0, TimeSpan.Zero);

        var todayLocal = TimeZoneInfo.ConvertTime(today, zone);
        var tomorrowLocal = TimeZoneInfo.ConvertTime(tomorrow, zone);
        Assert.Equal("TTL ends " + todayLocal.ToString("t", CultureInfo.CurrentCulture),
            AgentSandboxItemViewModel.FormatDeadline(LocalizationTests.English, today, now, zone));
        Assert.Equal("TTL ends " + tomorrowLocal.ToString("g", CultureInfo.CurrentCulture),
            AgentSandboxItemViewModel.FormatDeadline(LocalizationTests.English, tomorrow, now, zone));
    }

    [Fact]
    public void ShortIdIsEightHexWhileKillAndCopyIdUseTheFullCompactGuid()
    {
        var id = new Guid("12345678-0000-0000-0000-000000000001");
        using var vm = Create(new NotificationManager(), new ImmediateSandboxDispatcher());
        var row = new AgentSandboxItemViewModel(SampleInstance(id), null, null, vm);

        Assert.Equal("12345678", row.ShortIdText);
        Assert.Matches("^[0-9a-f]{8}$", row.ShortIdText);
        Assert.Equal("AgentSandboxKill_" + id.ToString("N"), AgentSandboxItemViewModel.KillAutomationId(id));
        Assert.Equal("AgentSandboxCopyId_" + id.ToString("N"), AgentSandboxItemViewModel.CopyIdAutomationId(id));
        Assert.Equal("AgentSandboxCopyContainerId_" + id.ToString("N"),
            AgentSandboxItemViewModel.CopyContainerIdAutomationId(id));
        Assert.Matches("^AgentSandboxKill_[0-9a-f]{32}$", AgentSandboxItemViewModel.KillAutomationId(id));
        Assert.Matches("^AgentSandboxCopyId_[0-9a-f]{32}$", AgentSandboxItemViewModel.CopyIdAutomationId(id));
        Assert.Matches("^AgentSandboxCopyContainerId_[0-9a-f]{32}$",
            AgentSandboxItemViewModel.CopyContainerIdAutomationId(id));
    }

    [Fact]
    public void GuidsSharingAnEightHexPrefixKeepDistinctKillAndCopyIdAutomationIds()
    {
        var first = new Guid("12345678-0000-0000-0000-000000000001");
        var second = new Guid("12345678-0000-0000-0000-000000000002");

        Assert.Equal(AgentSandboxItemViewModel.ShortId(first), AgentSandboxItemViewModel.ShortId(second));
        Assert.NotEqual(AgentSandboxItemViewModel.KillAutomationId(first), AgentSandboxItemViewModel.KillAutomationId(second));
        Assert.NotEqual(AgentSandboxItemViewModel.CopyIdAutomationId(first), AgentSandboxItemViewModel.CopyIdAutomationId(second));
        Assert.NotEqual(AgentSandboxItemViewModel.CopyContainerIdAutomationId(first),
            AgentSandboxItemViewModel.CopyContainerIdAutomationId(second));
    }

    [Fact]
    public void ContainerCopyNameIncludesTheFullIdAndVisibilityTracksPresence()
    {
        using var vm = Create(new NotificationManager(), new ImmediateSandboxDispatcher());
        var fullId = new string('a', 64);
        var populated = new AgentSandboxItemViewModel(
            SampleInstance(Guid.NewGuid(), containerId: fullId), null, null, vm);
        var empty = new AgentSandboxItemViewModel(
            SampleInstance(Guid.NewGuid(), containerId: ""), null, null, vm);

        Assert.True(populated.HasContainerId);
        Assert.Equal(string.Format(CultureInfo.CurrentCulture,
            LocalizationTests.English.GetString("AgentSandboxCopyContainerIdName"), fullId),
            populated.CopyContainerIdName);
        Assert.False(empty.HasContainerId);
    }

    [Fact]
    public void ContainerCopyReportsPrivateClipboardOutcomeWithoutRuntimeWork()
    {
        var manager = new NotificationManager();
        using var vm = Create(manager, new ImmediateSandboxDispatcher());

        vm.ReportContainerIdCopied(true);
        Assert.Equal(LocalizationTests.English.GetString("AgentSandboxesContainerIdCopied"), vm.LastAction);
        vm.ReportContainerIdCopied(false);
        Assert.Equal(LocalizationTests.English.GetString("AgentSandboxesIdCopyFailed"), vm.LastAction);
        Assert.Equal(0, manager.Reads);
    }

    // The bar says its severity, title and message when it opens, and nothing when an open bar shows a new result. So a
    // result that replaces an open one is said through OpenResultChanged, also when it says the same as before, and the
    // first result is left to the bar.
    [Fact]
    public void EveryResultThatReplacesAnOpenOneIsSaidAndTheFirstIsLeftToTheBar()
    {
        using var vm = Create(new NotificationManager(), new ImmediateSandboxDispatcher());
        var said = new List<string>();
        vm.OpenResultChanged += (_, _) => said.Add(vm.LastAction);

        vm.ReportIdCopied(true);
        Assert.Empty(said);

        vm.ReportIdCopied(true);
        vm.ReportContainerIdCopied(true);
        vm.ReportIdCopied(false);

        var strings = LocalizationTests.English;
        Assert.Equal(
            [strings.GetString("AgentSandboxesIdCopied"), strings.GetString("AgentSandboxesContainerIdCopied"),
                strings.GetString("AgentSandboxesIdCopyFailed")],
            said);
    }

    // Closing the bar between two results would make WinUI say that it was dismissed.
    [Fact]
    public void TheBarStaysOpenFromOneResultToTheNext()
    {
        using var vm = Create(new NotificationManager(), new ImmediateSandboxDispatcher());
        var open = new List<bool>();
        vm.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(vm.HasLastAction))
                open.Add(vm.HasLastAction);
        };

        vm.ReportIdCopied(true);
        vm.ReportContainerIdCopied(true);
        vm.ReportIdCopied(false);

        Assert.NotEmpty(open);
        Assert.All(open, isOpen => Assert.True(isOpen));
    }

    // A create failure shows over whatever result is open, and the bar opens with its title and severity in place.
    [Fact]
    public async Task ACreateFailureThatReplacesAnOpenResultIsSaidAndTheBarOpensWithItsTitleAndSeverityInPlace()
    {
        var manager = new NotificationManager { Empty = true };
        var dispatcher = new QueuedDispatcher();
        var session = new AgentSandboxSession();
        using var vm = Create(manager, dispatcher, session: session);
        vm.Activate();
        await dispatcher.RunUntilAsync(() => manager.Reads == 1 && dispatcher.Actions.IsEmpty);
        var atOpening = new List<(string Title, bool IsError)>();
        vm.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(vm.HasLastAction) && atOpening.Count == 0)
                atOpening.Add((vm.LastActionTitle, vm.HasLastActionError));
        };
        var said = new List<string>();
        vm.OpenResultChanged += (_, _) => said.Add(vm.LastAction);

        session.ReportCreateFailure();
        dispatcher.RunOne();

        var strings = LocalizationTests.English;
        Assert.Equal([(strings.GetString("AgentSandboxesActionTitle"), true)], atOpening);
        Assert.Empty(said);

        vm.ReportIdCopied(true);
        Assert.Single(said);
        session.ReportCreateFailure();
        dispatcher.RunOne();

        Assert.Equal([strings.GetString("AgentSandboxesIdCopied"), strings.GetString("AgentSandboxesCreateFailed")], said);
        Assert.True(vm.HasLastActionError);
    }

    [Fact]
    public void ContainerShortIdTruncatesOnlyContainerIdsLongerThanTwelve()
    {
        using var vm = Create(new NotificationManager(), new ImmediateSandboxDispatcher());
        var id = Guid.NewGuid();
        var longContainer = new AgentSandboxItemViewModel(SampleInstance(id, containerId: "0123456789abcdef0123"), null, null, vm);
        var shortContainer = new AgentSandboxItemViewModel(SampleInstance(id, containerId: "cached-only"), null, null, vm);

        Assert.Equal("0123456789ab", longContainer.ContainerShortId);
        Assert.Equal("cached-only", shortContainer.ContainerShortId);
    }

    [Fact]
    public async Task TtlTickUpdatesRowsOnlyThroughTheDispatcher()
    {
        var manager = new NotificationManager();
        var dispatcher = new QueuedDispatcher();
        var clock = new ManualTimeProvider(manager.Instance.ExpiresAt.AddMinutes(-30));
        using var vm = Create(manager, dispatcher, clock: clock);
        vm.Activate();
        await dispatcher.RunUntilAsync(() => vm.Items.Count == 1 && dispatcher.Actions.IsEmpty);
        var row = Assert.Single(vm.Items);
        var timer = Assert.Single(clock.Timers);
        Assert.Equal("30 min left", row.TtlText);

        clock.Advance(TimeSpan.FromMinutes(10));
        timer.Tick();
        Assert.Equal("30 min left", row.TtlText);
        dispatcher.RunOne();
        Assert.Equal("20 min left", row.TtlText);
        Assert.False(row.IsExpired);
        Assert.False(row.IsTtlUrgent);

        clock.Advance(TimeSpan.FromMinutes(15));
        timer.Tick();
        dispatcher.RunOne();
        Assert.Equal("5 min left", row.TtlText);
        Assert.True(row.IsTtlUrgent);

        clock.Advance(TimeSpan.FromMinutes(10));
        timer.Tick();
        dispatcher.RunOne();
        Assert.Equal("Expired", row.TtlText);
        Assert.True(row.IsExpired);
        Assert.True(row.IsTtlUrgent);
    }

    [Fact]
    public async Task DeactivateDisposesTheTtlTimerSoLaterAdvancesDoNotChangeText()
    {
        var manager = new NotificationManager();
        var dispatcher = new QueuedDispatcher();
        var clock = new ManualTimeProvider(manager.Instance.ExpiresAt.AddMinutes(-30));
        using var vm = Create(manager, dispatcher, clock: clock);
        vm.Activate();
        await dispatcher.RunUntilAsync(() => vm.Items.Count == 1 && dispatcher.Actions.IsEmpty);
        var row = Assert.Single(vm.Items);
        var timer = Assert.Single(clock.Timers);

        vm.Deactivate();
        Assert.True(timer.IsDisposed);
        clock.Advance(TimeSpan.FromMinutes(10));
        timer.Tick();

        Assert.Empty(dispatcher.Actions);
        Assert.Equal("30 min left", row.TtlText);
    }

    [Fact]
    public async Task ReactivationRefreshesAStaleTtlImmediately()
    {
        var manager = new NotificationManager();
        var dispatcher = new QueuedDispatcher();
        var clock = new ManualTimeProvider(manager.Instance.ExpiresAt.AddMinutes(-30));
        using var vm = Create(manager, dispatcher, clock: clock);
        vm.Activate();
        await dispatcher.RunUntilAsync(() => vm.Items.Count == 1 && dispatcher.Actions.IsEmpty);
        var row = Assert.Single(vm.Items);
        vm.Deactivate();

        clock.Advance(TimeSpan.FromMinutes(45));
        vm.Activate();

        Assert.True(row.IsExpired);
        Assert.Equal("Expired", row.TtlText);
        Assert.Equal(2, clock.Timers.Count);
    }

    [Fact]
    public void AgentCreateFailureUsesASeparateMonotonicRevision()
    {
        var session = new AgentSandboxSession();
        var notifications = 0;
        session.CreateFailureChanged += (_, _) => notifications++;
        session.SetEnabled(true);

        session.ReportCreateFailure();
        session.ReportCreateFailure();

        Assert.Equal(1, session.Revision);
        Assert.Equal(2, session.CreateFailureRevision);
        Assert.Equal(2, notifications);
        Assert.Contains("Interlocked.Increment(ref createFailureRevision)",
            SourceTree.Read(@"src\PodWin.Presentation\AgentSandboxConsent.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ThrowingAgentCreateFailureSubscriberDoesNotSuppressLaterSignals()
    {
        var manager = new NotificationManager { Empty = true };
        var dispatcher = new QueuedDispatcher();
        var session = new AgentSandboxSession();
        var laterSubscribers = 0;
        session.CreateFailureChanged += (_, _) => throw new InvalidOperationException("synthetic subscriber failure");
        session.CreateFailureChanged += (_, _) => laterSubscribers++;
        using var vm = Create(manager, dispatcher, session: session);
        vm.Activate();
        await dispatcher.RunUntilAsync(() => manager.Reads == 1 && dispatcher.Actions.IsEmpty);

        Assert.Throws<InvalidOperationException>(session.ReportCreateFailure);

        Assert.Equal(1, laterSubscribers);
        Assert.Single(dispatcher.Actions);
        dispatcher.RunOne();
        Assert.Equal(
            LocalizationTests.English.GetString("AgentSandboxesCreateFailed"),
            vm.LastAction);
        var reporter = SourceTree.Read(@"src\PodWin.App\AppServices.Sandboxes.cs");
        var diagnostic = reporter.IndexOf(
            "diagnostics.Record(DiagnosticEvent.AgentSandboxCreateFailed, errorCode);",
            StringComparison.Ordinal);
        var signal = reporter.IndexOf("session.ReportCreateFailure(cause);", StringComparison.Ordinal);
        Assert.True(diagnostic >= 0);
        Assert.True(diagnostic < signal);
    }

    [Fact]
    public async Task OutOfOrderCreateFailureMarkNeverMovesRevisionBackwards()
    {
        var manager = new NotificationManager();
        var dispatcher = new QueuedDispatcher();
        var session = new AgentSandboxSession();
        using var vm = Create(manager, dispatcher, session: session);
        vm.Activate();
        await dispatcher.RunUntilAsync(() => manager.Reads == 1 && dispatcher.Actions.IsEmpty);
        var field = typeof(AgentSandboxesViewModel).GetField(
            "lastProjectedCreateFailureRevision",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        field.SetValue(vm, 2L);
        var project = typeof(AgentSandboxesViewModel).GetMethod(
            "ProjectCreateFailure",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;

        // Simulate an older mark-seen completing after the newer revision against a non-empty snapshot.
        project.Invoke(vm, null);

        manager.Empty = true;
        manager.Notify();
        await dispatcher.RunUntilAsync(() =>
            manager.Reads == 2 && vm.Items.Count == 0 && dispatcher.Actions.IsEmpty);
        session.ReportCreateFailure();
        await dispatcher.RunUntilAsync(() => dispatcher.Actions.IsEmpty);

        Assert.Empty(vm.LastAction);
        Assert.False(vm.HasLastActionError);
    }

    [Fact]
    public async Task AgentCreateFailureIsQueuedAndAnnouncedOnceOnlyForAnEmptyCurrentView()
    {
        var manager = new NotificationManager { Empty = true };
        var dispatcher = new QueuedDispatcher();
        var session = new AgentSandboxSession();
        using var vm = Create(manager, dispatcher, session: session);
        vm.Activate();
        await dispatcher.RunUntilAsync(() => manager.Reads == 1 && dispatcher.Actions.IsEmpty);
        var announcements = 0;
        vm.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(vm.LastAction))
                announcements++;
        };

        session.ReportCreateFailure();

        Assert.Equal("", vm.LastAction);
        Assert.Single(dispatcher.Actions);
        dispatcher.RunOne();
        Assert.Equal(LocalizationTests.English.GetString("AgentSandboxesCreateFailed"), vm.LastAction);
        Assert.Equal(LocalizationTests.English.GetString("AgentSandboxesActionTitle"), vm.LastActionTitle);
        Assert.Equal(LocalizationTests.English.GetString("AgentSandboxesCreateFailedDetail"),
            vm.LastActionErrorDetail);
        Assert.True(vm.HasLastActionError);
        Assert.Equal(1, announcements);

        vm.ReportIdCopied(true);
        Assert.False(vm.HasLastActionError);
        vm.Deactivate();
        vm.Activate();
        await dispatcher.RunUntilAsync(() => manager.Reads == 2 && dispatcher.Actions.IsEmpty);
        Assert.False(vm.HasLastActionError);
        Assert.Equal(LocalizationTests.English.GetString("AgentSandboxesIdCopied"), vm.LastAction);
    }

    [Fact]
    public async Task NewerNonEmptySnapshotClearsAVisibleAgentCreateFailure()
    {
        var manager = new NotificationManager { Empty = true };
        var dispatcher = new QueuedDispatcher();
        var session = new AgentSandboxSession();
        using var vm = Create(manager, dispatcher, session: session);
        vm.Activate();
        await dispatcher.RunUntilAsync(() => manager.Reads == 1 && dispatcher.Actions.IsEmpty);

        session.ReportCreateFailure();
        await dispatcher.RunUntilAsync(() => vm.HasLastActionError && dispatcher.Actions.IsEmpty);
        Assert.Equal(
            LocalizationTests.English.GetString("AgentSandboxesCreateFailed"),
            vm.LastAction);

        manager.Empty = false;
        manager.Notify();
        await dispatcher.RunUntilAsync(() =>
            manager.Reads == 2 && vm.Items.Count == 1 && dispatcher.Actions.IsEmpty);

        Assert.Empty(vm.LastAction);
        Assert.Empty(vm.LastActionTitle);
        Assert.Empty(vm.LastActionErrorDetail);
        Assert.False(vm.HasLastActionError);
        Assert.Single(vm.Items);
    }

    [Fact]
    public async Task ActivationRefreshSuppressesCreateFailureAgainstTheStaleEmptySnapshot()
    {
        var manager = new NotificationManager { Empty = true };
        var dispatcher = new QueuedDispatcher();
        var session = new AgentSandboxSession();
        using var vm = Create(manager, dispatcher, session: session);
        vm.Activate();
        await dispatcher.RunUntilAsync(() => manager.Reads == 1 && dispatcher.Actions.IsEmpty);
        vm.Deactivate();

        manager.Empty = false;
        var lastActions = new List<string>();
        vm.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(vm.LastAction))
                lastActions.Add(vm.LastAction);
        };

        vm.Activate();
        session.ReportCreateFailure();
        await dispatcher.RunUntilAsync(() =>
            manager.Reads == 2 && vm.Items.Count == 1 && dispatcher.Actions.IsEmpty);

        Assert.DoesNotContain(
            LocalizationTests.English.GetString("AgentSandboxesCreateFailed"),
            lastActions);
        Assert.Empty(vm.LastAction);
        Assert.Single(vm.Items);
    }

    [Fact]
    public async Task DeactivationUnsubscribesAndLateActivationWaitsForAReplacementSnapshot()
    {
        var manager = new NotificationManager { Empty = true };
        var dispatcher = new QueuedDispatcher();
        var session = new AgentSandboxSession();
        using var vm = Create(manager, dispatcher, session: session);
        vm.Activate();
        await dispatcher.RunUntilAsync(() => manager.Reads == 1 && dispatcher.Actions.IsEmpty);
        vm.Deactivate();

        session.ReportCreateFailure();
        Assert.Empty(dispatcher.Actions);
        var block = new TaskCompletionSource<ImmutableArray<SandboxInstance>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var refreshStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        manager.Block = block;
        manager.ListStarted = () => refreshStarted.TrySetResult();
        vm.Activate();
        await dispatcher.RunUntilAsync(() => refreshStarted.Task.IsCompleted);
        session.ReportCreateFailure();
        Assert.Single(dispatcher.Actions);
        dispatcher.RunOne();
        Assert.Empty(vm.LastAction);

        block.SetResult([manager.Instance]);
        await dispatcher.RunUntilAsync(() => manager.Reads == 2 && dispatcher.Actions.IsEmpty);
        Assert.Empty(vm.LastAction);
        Assert.False(vm.HasLastActionError);

        session.ReportCreateFailure();
        Assert.Single(dispatcher.Actions);
    }

    [Fact]
    public async Task LateActivationAnnouncesAnUnrepresentedCreateFailureAfterRefresh()
    {
        var manager = new NotificationManager { Empty = true };
        var dispatcher = new QueuedDispatcher();
        var session = new AgentSandboxSession();
        using var vm = Create(manager, dispatcher, session: session);
        session.ReportCreateFailure();

        vm.Activate();
        await dispatcher.RunUntilAsync(() => manager.Reads == 1 && dispatcher.Actions.IsEmpty);

        Assert.Equal(LocalizationTests.English.GetString("AgentSandboxesCreateFailed"), vm.LastAction);
        Assert.Equal(LocalizationTests.English.GetString("AgentSandboxesCreateFailedDetail"),
            vm.LastActionErrorDetail);
    }

    [Theory]
    [InlineData(WslcSdkFailure.PodWinUpdateNeeded, "WslcFailurePodWinUpdateNeeded")]
    [InlineData(WslcSdkFailure.WslUpdateNeeded, "WslcFailureWslUpdateNeeded")]
    [InlineData(WslcSdkFailure.ContainersBlockedByPolicy, "WslcFailureContainersBlocked")]
    [InlineData(WslcSdkFailure.RegistryBlockedByPolicy, "WslcFailureRegistryBlocked")]
    public async Task AgentCreateFailureNamesTheCauseTheUserCanFixBeforeTheStandingDetail(
        WslcSdkFailure cause, string reasonKey)
    {
        var strings = LocalizationTests.English;
        var manager = new NotificationManager { Empty = true };
        var dispatcher = new QueuedDispatcher();
        var session = new AgentSandboxSession();
        using var vm = Create(manager, dispatcher, session: session);
        vm.Activate();
        await dispatcher.RunUntilAsync(() => manager.Reads == 1 && dispatcher.Actions.IsEmpty);

        session.ReportCreateFailure(cause);
        dispatcher.RunOne();

        Assert.Equal(strings.GetString("AgentSandboxesCreateFailed"), vm.LastAction);
        Assert.Equal(
            strings.GetString(reasonKey) + " " + strings.GetString("AgentSandboxesCreateFailedDetail"),
            vm.LastActionErrorDetail);
        Assert.True(vm.HasLastActionError);

        // The next failure replaces the cause; one without a cause shows only the standing detail.
        session.ReportCreateFailure();
        dispatcher.RunOne();
        Assert.Equal(strings.GetString("AgentSandboxesCreateFailedDetail"), vm.LastActionErrorDetail);
    }

    [Fact]
    public void AgentCreateFailureCauseIsRecordedBeforeSubscribersAreNotified()
    {
        var session = new AgentSandboxSession();
        WslcSdkFailure seen = WslcSdkFailure.None;
        session.CreateFailureChanged += (_, _) => seen = session.CreateFailureCause;

        session.ReportCreateFailure(WslcSdkFailure.RegistryBlockedByPolicy);
        Assert.Equal(WslcSdkFailure.RegistryBlockedByPolicy, seen);

        session.ReportCreateFailure();
        Assert.Equal(WslcSdkFailure.None, seen);
        Assert.Equal(2, session.CreateFailureRevision);
    }

    [Fact]
    public void UserGuideSaysThatAFailedAgentCreateNamesACauseTheUserCanFix()
    {
        var guide = Regex.Replace(SourceTree.Read(@"docs\user-guide.rst"), @"\s+", " ");

        Assert.Contains(
            "When an agent's request to create a sandbox fails, PodWin adds nothing to the list and says so. " +
            "If you or your administrator can fix the cause, the page names it first:",
            guide, StringComparison.Ordinal);
    }

    [Fact]
    public void AgentCreateFailureCopyAndLocaleContractsAreExact()
    {
        var expected = new Dictionary<string, (string Message, string Detail)>
        {
            ["en-US"] = (
                "PodWin could not finish creating the sandbox.",
                "PodWin did not add an active sandbox to the Agent Sandboxes list."),
            ["de-DE"] = (
                "PodWin konnte die Erstellung der Sandbox nicht abschließen.",
                "PodWin hat der Liste Agent-Sandboxes keine aktive Sandbox hinzugefügt."),
            ["es-ES"] = (
                "PodWin no pudo terminar de crear el espacio aislado.",
                "PodWin no agregó ningún espacio aislado activo a la lista Espacios aislados de agentes."),
            ["fr-FR"] = (
                "PodWin n'a pas pu terminer la création du bac à sable.",
                "PodWin n'a ajouté aucun bac à sable actif à la liste Bacs à sable d'agent."),
            ["ja-JP"] = (
                "PodWin はサンドボックスの作成を完了できませんでした。",
                "PodWin はエージェント サンドボックスの一覧にアクティブなサンドボックスを追加しませんでした。")
        };

        var keySets = new List<HashSet<string>>(expected.Count);
        foreach (var (locale, copy) in expected)
        {
            var path = Path.Combine(SourceTree.Root(), "src", "PodWin.App", "Strings", locale, "Resources.resw");
            var values = XDocument.Load(path).Root!.Elements("data")
                .ToDictionary(element => (string)element.Attribute("name")!,
                    element => (string)element.Element("value")!);
            keySets.Add(values.Keys.ToHashSet(StringComparer.Ordinal));
            Assert.Equal(copy.Message, values["AgentSandboxesCreateFailed"]);
            Assert.Equal(copy.Detail, values["AgentSandboxesCreateFailedDetail"]);
        }

        Assert.All(keySets, keys => Assert.True(keySets[0].SetEquals(keys), "All locale key sets must match."));
    }

    private static SandboxInstance SampleInstance(Guid id, string containerId = "cached-only", long? tokens = null,
        SandboxState state = SandboxState.Running, DateTimeOffset? expiresAt = null)
    {
        var now = DateTimeOffset.UtcNow;
        return new(id, containerId, state, now, expiresAt ?? now.AddMinutes(30), tokens);
    }

    // A fixed non-UTC zone, so a dropped or ambient-zone conversion fails even on a machine whose local zone is UTC.
    private static readonly TimeZoneInfo deadlineZone =
        TimeZoneInfo.CreateCustomTimeZone("podwin-test-plus-0530", new TimeSpan(5, 30, 0), "+05:30", "+05:30");

    private static string ExpectedDeadline(string format, DateTimeOffset expiresAt, DateTimeOffset now)
    {
        var deadline = TimeZoneInfo.ConvertTime(expiresAt, deadlineZone);
        var current = TimeZoneInfo.ConvertTime(now, deadlineZone);
        return string.Format(CultureInfo.CurrentCulture, format,
            deadline.ToString(deadline.Date == current.Date ? "t" : "g", CultureInfo.CurrentCulture));
    }

    private static string HResultPattern(string format) =>
        "^" + Regex.Escape(format).Replace(Regex.Escape("{0:X8}"), "[0-9A-F]{8}", StringComparison.Ordinal) + "$";

    private static AgentSandboxesViewModel Create(ISandboxManager manager, IAgentSandboxDispatcher dispatcher,
        IUiStrings? strings = null, SandboxTestDialogs? dialogs = null, TimeProvider? clock = null,
        AgentSandboxSession? session = null)
    {
        session ??= new AgentSandboxSession();
        dialogs ??= new SandboxTestDialogs();
        return new(manager, new(session, dialogs, dispatcher), new SandboxTestController(session),
            dialogs, dispatcher, new(new SandboxTestSettings(), strings ?? LocalizationTests.English), strings ?? LocalizationTests.English,
            PodWinChannelCapabilities.Direct, clock);
    }

    [Fact]
    public void EmptyStateNeverExposesAConnectAction()
    {
        var gate = new PhaseGate("load");
        var store = new GatedSettingsStore(gate)
        {
            Settings = new(Appearance.Dark, null, new(false, new NetworkPolicy([]), new SandboxLimits(), 3, 3072)),
        };
        var strings = LocalizationTests.English;
        var settings = new SettingsViewModel(store, strings);
        using var vm = new AgentSandboxesViewModel(null!, null!, new GatedController(gate), new SandboxTestDialogs(),
            new ImmediateSandboxDispatcher(), settings, strings, PodWinChannelCapabilities.Direct);
        var changes = new List<string?>();
        vm.PropertyChanged += (_, e) => changes.Add(e.PropertyName);

        Assert.False(vm.IsSessionConnected);
        Assert.Equal(EmptyStateActionKind.None, vm.EmptyStateAction);

        vm.RuntimeAvailability = RuntimeAvailability.PrerequisitesBlocked;
        Assert.Equal(EmptyStateActionKind.Unavailable, vm.EmptyStateAction);
        Assert.Equal("Can't look for sessions yet", vm.EmptyStateTitle);
        Assert.Equal("PodWin can't look for WSLc sessions until the prerequisites above are met.",
            vm.EmptyStateSubtitle);
        Assert.True(vm.IsEnableActionVisible);
        vm.RuntimeAvailability = RuntimeAvailability.Available;

        vm.RuntimeAvailability = RuntimeAvailability.UnavailableOnThisPc;
        Assert.False(vm.IsEnableActionVisible);
        Assert.False(vm.IsDisableActionVisible);
        Assert.Equal("Container features aren't available on this PC", vm.EmptyStateTitle);
        Assert.Empty(vm.McpSetupGuideLinkText);
        Assert.Equal("MCP unavailable", vm.McpBadgeText);
        Assert.False(vm.IsStatusInfoVisible);
        Assert.False(vm.IsEmptyStateVisible);
        vm.RuntimeAvailability = RuntimeAvailability.Available;

        vm.IsSessionConnected = true;

        vm.IsSessionConnected = false;
        var properties = vm.GetType().GetProperties();
        Assert.DoesNotContain(properties, property => property.Name == "IsConnectActionVisible");
        Assert.DoesNotContain(properties, property => property.Name == "EmptyStateActionText");
        Assert.DoesNotContain(properties, property => property.Name == "ConnectActionText");
        Assert.DoesNotContain(properties, property => property.Name == "IsEmptyStateActionVisible");
    }

    private sealed class PhaseGate(string phase)
    {
        private int blocked;
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        // Blocks only the first arrival at the named phase so later calls (such as the disable's) run freely.
        public async Task BlockAsync(string at)
        {
            if (at == phase && Interlocked.Exchange(ref blocked, 1) == 0)
            {
                Entered.SetResult();
                await Release.Task;
            }
        }
    }

    private sealed class GatedSettingsStore(PhaseGate gate) : ISettingsStore
    {
        public AppSettings Settings { get; set; } = new(Appearance.Dark);
        // Models an in-flight write that cannot be aborted: a save blocked at the gate completes even if canceled.
        public bool SaveUninterruptibly { get; init; }
        public async Task<SettingsLoadResult> LoadAsync(CancellationToken token)
        {
            await gate.BlockAsync("load");
            token.ThrowIfCancellationRequested();
            return new(Settings);
        }
        public async Task SaveAsync(AppSettings settings, CancellationToken token)
        {
            if (settings.AgentSandboxes!.Enabled)
            {
                await gate.BlockAsync("save");
                if (!SaveUninterruptibly)
                    token.ThrowIfCancellationRequested();
            }
            else
                token.ThrowIfCancellationRequested();
            Settings = settings;
        }
    }

    private const string servingConfiguration = "{\n  \"command\": \"podwin-mcp\",\n  \"args\": [\"--stdio\"]\n}";

    [Theory]
    [InlineData(AgentMcpState.Disabled, false)]
    [InlineData(AgentMcpState.Serving, false)]
    [InlineData(AgentMcpState.Unavailable, true)]
    public async Task StatusInfoBarOpensOnlyWhenTheListenerIsUnavailable(AgentMcpState state, bool expected)
    {
        await using var h = new SandboxUiHarness();
        using var view = BuildMcpView(h, new FixedMcpController { State = state, ClientConfiguration = servingConfiguration });
        view.Activate();

        Assert.Equal(state, view.McpState);
        Assert.Equal(expected, view.IsStatusInfoVisible);
    }

    [Theory]
    [InlineData(AgentMcpState.Unavailable, "AgentSandboxesMcpBadgeUnavailable")]
    [InlineData(AgentMcpState.Disabled, "AgentSandboxesMcpBadgeOff")]
    [InlineData(AgentMcpState.Serving, "AgentSandboxesMcpBadgeOn")]
    public async Task McpBadgeAlwaysFollowsTheListenerState(AgentMcpState state, string resourceKey)
    {
        await using var h = new SandboxUiHarness();
        using var view = BuildMcpView(h, new FixedMcpController { State = state });
        view.Activate();

        Assert.Equal(state, view.McpState);
        Assert.Equal(LocalizationTests.English.GetString(resourceKey), view.McpBadgeText);
    }

    [Theory]
    [InlineData(AgentMcpState.Unavailable, "AgentSandboxesEmptySubtitle")]
    [InlineData(AgentMcpState.Disabled, "AgentSandboxesEmptySubtitleDisabled")]
    [InlineData(AgentMcpState.Serving, "AgentSandboxesEmptySubtitleServing")]
    public async Task EmptyStateSubtitleFollowsTheMcpState(AgentMcpState state, string resourceKey)
    {
        await using var h = new SandboxUiHarness();
        using var view = BuildMcpView(h, new FixedMcpController
        {
            State = state,
            ClientConfiguration = servingConfiguration
        });
        view.Activate();

        Assert.Equal(LocalizationTests.English.GetString(resourceKey), view.EmptyStateSubtitle);
        Assert.Equal(LocalizationTests.English.GetString("AgentSandboxesMcpSetupGuideLink"),
            view.McpSetupGuideLinkText);
    }

    [Fact]
    public async Task ServingEndpointPreviewDefaultsToTheExactCopiedJson()
    {
        await using var h = new SandboxUiHarness();
        using var view = BuildMcpView(h, new FixedMcpController { State = AgentMcpState.Serving, ClientConfiguration = servingConfiguration });
        view.Activate();

        var json = McpClientConfigurations.Build(McpClientFormat.Json, "podwin-mcp", ["--stdio"]);
        Assert.True(view.HasMcpEndpointPreview);
        Assert.Equal(McpClientFormat.Json, view.PreviewFormat);
        Assert.Equal(json, view.McpEndpointPreview);
        Assert.Equal(servingConfiguration, view.ClientConfiguration);
    }

    [Theory]
    [InlineData(AgentMcpState.Disabled, "{\"command\":\"podwin-mcp\"}")]
    [InlineData(AgentMcpState.Serving, "{not json")]
    [InlineData(AgentMcpState.Serving, "{\"args\":[\"--stdio\"]}")]
    public async Task EndpointPreviewIsHiddenWhenOffOrNotParseable(AgentMcpState state, string configuration)
    {
        await using var h = new SandboxUiHarness();
        using var view = BuildMcpView(h, new FixedMcpController { State = state, ClientConfiguration = configuration });
        view.Activate();

        Assert.False(view.HasMcpEndpointPreview);
        Assert.Equal("", view.McpEndpointPreview);
    }

    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public void ClientConfigurationSerializesPathsWithoutLosingSpacesOrBackslashes()
    {
        const string appExecutable = "C:\\Program Files\\PodWin\\PodWin \"Preview\".exe";
        var configuration = AgentMcpController.BuildClientConfiguration(
            RuntimeChannel.Direct, @"podwin\test pipe", appExecutable);

        using var document = JsonDocument.Parse(configuration);
        Assert.Equal("PodWin.McpServer.exe", document.RootElement.GetProperty("command").GetString());
        Assert.Equal(
            ["--pipe", @"podwin\test pipe", "--app-executable", appExecutable],
            document.RootElement.GetProperty("args").EnumerateArray().Select(argument => argument.GetString()));
        Assert.Contains(@"C:\\Program Files", configuration, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", configuration, StringComparison.OrdinalIgnoreCase);
    }

    private static AgentSandboxesViewModel BuildMcpView(SandboxUiHarness h, IAgentMcpController controller) =>
        new(h.Manager, h.Consent, controller, h.Dialogs, h.Dispatcher, new(h.Store, LocalizationTests.English),
            LocalizationTests.English, PodWinChannelCapabilities.Direct);

    private sealed class FixedMcpController : IAgentMcpController
    {
        public event EventHandler? Changed;
        public AgentMcpState State { get; init; } = AgentMcpState.Disabled;
        public string ClientConfiguration { get; init; } = "";
        public bool IsEnabled => State == AgentMcpState.Serving;
        public string Status => State.ToString();
        public Task EnableAsync(Func<AgentSandboxSettings> defaults, CancellationToken token) => Task.CompletedTask;
        public Task DisableAsync(CancellationToken token)
        {
            Changed?.Invoke(this, EventArgs.Empty);
            return Task.CompletedTask;
        }
    }

    private sealed class GatedController(PhaseGate gate) : IAgentMcpController
    {
        public event EventHandler? Changed;
        public int Enables { get; private set; }
        public bool IsEnabled { get; private set; }
        public string Status => State.ToString();
        public string ClientConfiguration => "";
        public AgentMcpState State => IsEnabled ? AgentMcpState.Serving : AgentMcpState.Disabled;
        public async Task EnableAsync(Func<AgentSandboxSettings> defaults, CancellationToken token)
        {
            await gate.BlockAsync("start");
            token.ThrowIfCancellationRequested();
            Enables++;
            IsEnabled = true;
            Changed?.Invoke(this, EventArgs.Empty);
        }
        public Task DisableAsync(CancellationToken token)
        {
            IsEnabled = false;
            Changed?.Invoke(this, EventArgs.Empty);
            return Task.CompletedTask;
        }
    }

    private sealed class FailingEnableController : IAgentMcpController
    {
        public event EventHandler? Changed;
        public int EnableCalls { get; private set; }
        public bool IsEnabled => false;
        public string Status => "Disabled";
        public string ClientConfiguration => "";
        public AgentMcpState State => AgentMcpState.Disabled;
        public Task EnableAsync(Func<AgentSandboxSettings> defaults, CancellationToken token)
        {
            EnableCalls++;
            return Task.FromException(new IOException("synthetic listener failure"));
        }
        public Task DisableAsync(CancellationToken token)
        {
            Changed?.Invoke(this, EventArgs.Empty);
            return Task.CompletedTask;
        }
    }

    private sealed class FixedZoneTimeProvider(TimeZoneInfo zone) : TimeProvider
    {
        public override TimeZoneInfo LocalTimeZone => zone;
    }

    private sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset now = start;
        public List<ManualTimer> Timers { get; } = [];
        public void Advance(TimeSpan by) => now += by;
        public override DateTimeOffset GetUtcNow() => now;
        public override System.Threading.ITimer CreateTimer(System.Threading.TimerCallback callback, object? state,
            TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ManualTimer(callback, state);
            Timers.Add(timer);
            return timer;
        }
    }

    private sealed class ManualTimer(System.Threading.TimerCallback callback, object? state) : System.Threading.ITimer
    {
        public bool IsDisposed { get; private set; }
        public void Tick()
        {
            if (!IsDisposed) callback(state);
        }
        public bool Change(TimeSpan dueTime, TimeSpan period) => !IsDisposed;
        public void Dispose() => IsDisposed = true;
        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class QueuedDispatcher : IAgentSandboxDispatcher
    {
        public System.Collections.Concurrent.ConcurrentQueue<Action> Actions { get; } = new();
        public bool TryEnqueue(Action action) { Actions.Enqueue(action); return true; }
        public void RunOne() { Assert.True(Actions.TryDequeue(out var action)); action(); }
        public async Task RunUntilAsync(Func<bool> done)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            do
            {
                if (Actions.TryDequeue(out var action)) action();
                await Task.Delay(1, timeout.Token);
            } while (!done());
        }
    }

    private sealed class NotificationManager : ISandboxManager
    {
        private EventHandler? changed;
        private int concurrent;
        public int Subscribers { get; private set; }
        public event EventHandler? Changed
        {
            add { changed += value; Subscribers++; }
            remove { changed -= value; Subscribers--; }
        }
        public SandboxInstance Instance { get; } = new(Guid.NewGuid(), "cached-only", SandboxState.Running,
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddMinutes(30), null);
        public bool Fail { get; set; }
        public bool Empty { get; set; }
        public int Reads { get; private set; }
        public int MaxConcurrent { get; private set; }
        public TaskCompletionSource<ImmutableArray<SandboxInstance>>? Block { get; set; }
        public Action? ListStarted { get; set; }
        public void Notify() => changed?.Invoke(this, EventArgs.Empty);
        public async Task<ImmutableArray<SandboxInstance>> ListAsync(CancellationToken token)
        {
            Reads++;
            ListStarted?.Invoke();
            MaxConcurrent = Math.Max(MaxConcurrent, ++concurrent);
            try
            {
                if (Fail) throw new IOException("secret");
                if (Block is { } block)
                {
                    Block = null;
                    return await block.Task;
                }
                return Empty ? [] : [Instance];
            }
            finally { concurrent--; }
        }
        public Task<SandboxInstance> CreateAsync(SandboxConfig config, CancellationToken token) => throw new NotSupportedException();
        public Task<ExecResult> ExecuteAsync(Guid id, ImmutableArray<string> command, CancellationToken token) => throw new NotSupportedException();
        public Func<Guid, CancellationToken, Task>? KillAction { get; init; }
        public Task KillAsync(Guid id, CancellationToken token) => KillAction?.Invoke(id, token) ?? throw new NotSupportedException();
        public Task DestroyAsync(Guid id, CancellationToken token) => throw new NotSupportedException();
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class OutputActivityManager : ISandboxManager, ISandboxActivitySource
    {
        private static readonly Guid id = Guid.NewGuid();
        private readonly SandboxInstance instance =
            new(id, "cached-output", SandboxState.Running, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddMinutes(30), null);
        private readonly SandboxConfig config =
            new("alpine:3.20", new NetworkPolicy([]), new SandboxLimits(cumulativeOutputBudgetBytes: 1048576));
        private EventHandler? changed;
        public long UsedBytes { get; set; }
        public int Reads { get; private set; }
        public event EventHandler? Changed
        {
            add => changed += value;
            remove => changed -= value;
        }
        public void Notify() => changed?.Invoke(this, EventArgs.Empty);
        public bool IsExecuting(Guid requestedId) => false;
        public SandboxConfig? GetConfiguration(Guid requestedId) => requestedId == id ? config : null;
        public long? GetOutputBytesUsed(Guid requestedId) => requestedId == id ? UsedBytes : null;
        public Task<ImmutableArray<SandboxInstance>> ListAsync(CancellationToken token)
        {
            Reads++;
            return Task.FromResult<ImmutableArray<SandboxInstance>>([instance]);
        }
        public Task<SandboxInstance> CreateAsync(SandboxConfig config, CancellationToken token) => throw new NotSupportedException();
        public Task<ExecResult> ExecuteAsync(Guid id, ImmutableArray<string> command, CancellationToken token) =>
            throw new NotSupportedException();
        public Task KillAsync(Guid id, CancellationToken token) => throw new NotSupportedException();
        public Task DestroyAsync(Guid id, CancellationToken token) => throw new NotSupportedException();
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

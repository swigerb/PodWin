using PodWin.App;
using PodWin.App.AgentSandboxes;
using PodWin.Core;
using PodWin.Core.Contracts;
using PodWin.McpServer;
using System.Reflection;
using System.Text.Json;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class StoreReadinessTests
{
    [Fact]
    public void CtrlShortcutsKeepEveryVisiblePageReachable()
    {
        var capabilities = PodWinChannelCapabilities.Direct;
        var visible = Enum.GetValues<NavigationDestination>()
            .Where(capabilities.IsNavigationAvailable)
            .ToArray();

        foreach (var expectedDestination in visible)
        {
            var service = new NavigationService();
            using var navigation = new NavigationViewModel(service, capabilities);
            var number = NavigationShortcutMap.NumberFor(expectedDestination);
            Assert.NotNull(number);
            Assert.True(NavigationShortcutMap.TryGetDestination(number.Value, out var mappedDestination));
            Assert.True(NavigationShortcuts.TryNavigate(
                navigation, number.Value, capabilities.IsNavigationAvailable));
            Assert.Equal(mappedDestination, navigation.Current);
            Assert.Equal(expectedDestination, mappedDestination);
        }

        Assert.False(NavigationShortcutMap.TryGetDestination(7, out _));
        Assert.False(NavigationShortcutMap.TryGetDestination(8, out _));
        using var unassigned = new NavigationViewModel(new NavigationService(), capabilities);
        Assert.False(NavigationShortcuts.TryNavigate(
            unassigned, 7, capabilities.IsNavigationAvailable));
        Assert.False(NavigationShortcuts.TryNavigate(
            unassigned, 8, capabilities.IsNavigationAvailable));
        Assert.Equal(NavigationDestination.Containers, unassigned.Current);
    }

    [Fact]
    public void ComposeCapabilityHidesTheDestinationEverywhere()
    {
        foreach (var capabilities in new[] { PodWinChannelCapabilities.Direct, PodWinChannelCapabilities.Store })
        {
            Assert.False(capabilities.ShowsComposePage);
            Assert.False(capabilities.IsNavigationAvailable(NavigationDestination.Compose));

            var palette = new CommandPaletteViewModel(LocalizationTests.English, capabilities);
            Assert.Equal(9, palette.Results.Count);
            var pages = palette.Results.Where(result =>
                result.Kind == CommandPaletteResultKind.Navigation).ToArray();
            Assert.Equal(7, pages.Length);
            Assert.DoesNotContain(pages, result =>
                result.Destination == NavigationDestination.Compose);
            var actions = palette.Results.Where(result =>
                result.Kind == CommandPaletteResultKind.Action).ToArray();
            Assert.Equal(2, actions.Length);
            Assert.All(actions, action => Assert.Null(action.Destination));

            using var navigation = new NavigationViewModel(new NavigationService(), capabilities);
            navigation.NavigateCommand.Execute(NavigationDestination.Compose);
            Assert.Equal(NavigationDestination.Containers, navigation.Current);
            Assert.Null(NavigationShortcutMap.NumberFor(NavigationDestination.Compose));
            Assert.False(NavigationShortcuts.TryNavigate(
                navigation, 7, capabilities.IsNavigationAvailable));
        }

        var shell = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml");
        var window = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs");
        var startup = HarnessSource.ReadSource();
        var capture = SourceTree.Read(@"tools\Capture-SyntheticScreenshots.ps1");
        Assert.Contains("x:Name=\"ComposeNavigationItem\"", shell, StringComparison.Ordinal);
        Assert.Contains(
            "if (!channelCapabilities.ShowsComposePage)\n            ComposeNavigationItem.Visibility = Visibility.Collapsed;",
            window.ReplaceLineEndings("\n"),
            StringComparison.Ordinal);
        Assert.DoesNotContain("Compose = 'ComposePageReady'", startup, StringComparison.Ordinal);
        Assert.DoesNotContain("Compose = 'ComposePageReady'", capture, StringComparison.Ordinal);
        Assert.Contains("$rows.Count -eq 9", startup, StringComparison.Ordinal);
        Assert.Contains("Send-Chord @($control) ([uint16] 0x35)", startup, StringComparison.Ordinal);
        Assert.Contains("NavigateCompose must be absent", startup, StringComparison.Ordinal);
    }

    [Fact]
    public void LegacyOwnedSessionNamesAreTheReconnectFallbackOfEachChannel()
    {
        Assert.Equal("PodWin", PodWinChannelCapabilities.Direct.LegacyOwnedSessionName);
        Assert.Equal("PodWinStore", PodWinChannelCapabilities.Store.LegacyOwnedSessionName);
        Assert.NotEqual(
            PodWinChannelCapabilities.Direct.LegacyOwnedSessionName,
            PodWinChannelCapabilities.Store.LegacyOwnedSessionName);
        var composition = SourceTree.Read(@"src\PodWin.App\AppServices.Sessions.cs");
        Assert.Contains("new OwnedSessionRequestDefaults(", composition, StringComparison.Ordinal);
        Assert.Contains(
            "provider.GetRequiredService<PodWinChannelCapabilities>().LegacyOwnedSessionRequest",
            composition, StringComparison.Ordinal);
    }

    [Fact]
    public void StoreAndDirectCapabilityMembersMatchExceptTheLegacyOwnedSession()
    {
        var direct = PodWinChannelCapabilities.Direct;
        var store = PodWinChannelCapabilities.Store;
        var exception = new[]
        {
            nameof(PodWinChannelCapabilities.Channel),
            nameof(PodWinChannelCapabilities.LegacyOwnedSessionName),
            nameof(PodWinChannelCapabilities.LegacyOwnedSessionRequest)
        };

        foreach (var property in typeof(PodWinChannelCapabilities)
                     .GetProperties(BindingFlags.Instance | BindingFlags.Public)
                     .Where(property => !exception.Contains(property.Name, StringComparer.Ordinal)))
            Assert.Equal(property.GetValue(direct), property.GetValue(store));

        Assert.Equal(RuntimeChannel.Direct, direct.Channel);
        Assert.Equal(RuntimeChannel.Store, store.Channel);
        Assert.Equal("PodWin", direct.LegacyOwnedSessionName);
        Assert.Equal("PodWinStore", store.LegacyOwnedSessionName);
    }

    [Fact]
    public void StoreExposesOnlyTheApplicableOwnedSessionControl()
    {
        Assert.True(PodWinChannelCapabilities.Store.SupportsOwnedSessions);
        var input = new SessionStatusInput(
            null, false, ContainerInventoryState.Unknown, null, false, SessionState.Unknown,
            SessionStatusOperation.None, false, false, false, false, true, true,
            PodWinChannelCapabilities.Store.SupportsOwnedSessions);
        var state = SessionFlyoutState.Calculate(input, LocalizationTests.English);

        Assert.True(state.Actions.IsVisible(SessionFlyoutAction.Create));
        Assert.False(state.Actions.IsVisible(SessionFlyoutAction.Reconnect));
        var retained = SessionFlyoutState.Calculate(
            input with { RetainedSession = RetainedSessionProbeResult.Reusable },
            LocalizationTests.English);
        Assert.False(retained.Actions.IsVisible(SessionFlyoutAction.Create));
        Assert.True(retained.Actions.IsVisible(SessionFlyoutAction.Reconnect));
        var source = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs");
        Assert.Contains(
            "channelCapabilities.SupportsOwnedSessions && flowIdle",
            source,
            StringComparison.Ordinal);
        Assert.DoesNotContain("launchable = false;", source, StringComparison.Ordinal);
        Assert.Contains(
            "viewModel.Environment is not null,\n            channelCapabilities.SupportsOwnedSessions,\n            sessionFlyout.RetainedSessionState,\n            HasPendingSessionSwitch,\n            sessionFlyout.IsRetainedSessionProbeInFlight,\n            sessionFlyout.RetainedSessionProbeExhausted,\n            sessionFlow.SetupHold,\n            sessionFlow.SetupHoldHeldByPodWin,\n            sessionFlow.IsStartBlocked,\n            sessionFlow.IsSessionDiskUnknown);",
            source.ReplaceLineEndings("\n"),
            StringComparison.Ordinal);

        var owned = input with { HasOwnedTarget = true, OwnedState = SessionState.Running };
        var ownedState = SessionFlyoutState.Calculate(owned, LocalizationTests.English);
        Assert.True(ownedState.Actions.IsVisible(SessionFlyoutAction.CheckState));
        Assert.True(ownedState.Actions.IsVisible(SessionFlyoutAction.Terminate));
        Assert.Contains("args.Cancel = close.RequestCloseFromWindow();",
            SourceTree.Read(@"src\PodWin.App\MainWindow.Lifecycle.cs"), StringComparison.Ordinal);
        var coordinator = SourceTree.Read(@"src\PodWin.App\WindowCloseCoordinator.cs");
        Assert.Contains(
            "confirmedTarget, CancellationToken.None, confirmedUnknownRequest",
            coordinator,
            StringComparison.Ordinal);
    }

    [Fact]
    public void StoreImagePullUsesTheConfirmedRunningOwner()
    {
        Assert.True(PodWinChannelCapabilities.Store.SupportsImagePull);
        Assert.True(PodWinChannelCapabilities.Store.ShowsImagePull);
        var source = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs");
        Assert.Contains("if (!channelCapabilities.SupportsImagePull)", source, StringComparison.Ordinal);
        Assert.Contains(
            "viewModel.Images.Pull.IsOwnerRunning = channelCapabilities.SupportsImagePull",
            source,
            StringComparison.Ordinal);
        Assert.Contains(
            "ownedSession.Lifecycle is { State: SessionState.Running } owner",
            source,
            StringComparison.Ordinal);
        Assert.DoesNotContain("#if !PODWIN_DIRECT", source, StringComparison.Ordinal);
        Assert.Contains(
            "ImagePullOpenVisibility(ShowsImagePull, ViewModel.EmptyStateAction)",
            SourceTree.Read(@"src\PodWin.App\ImagesPage.xaml"),
            StringComparison.Ordinal);
    }

    [Fact]
    public void ProductionChannelsKeepLocalImageTagDisabled()
    {
        Assert.False(PodWinChannelCapabilities.Direct.SupportsImageTag);
        Assert.False(PodWinChannelCapabilities.Direct.ShowsImageTag);
        Assert.False(PodWinChannelCapabilities.Store.SupportsImageTag);
        Assert.False(PodWinChannelCapabilities.Store.ShowsImageTag);
        var services = SourceTree.Read(@"src\PodWin.App\AppServices.cs");
        Assert.Contains("#if PODWIN_UI_SMOKE", services, StringComparison.Ordinal);
        Assert.Contains("private static bool SupportsImageTag", services, StringComparison.Ordinal);
        Assert.Contains("DistributionChannel, SupportsImageTag", services, StringComparison.Ordinal);
        var port = SourceTree.Read(@"src\PodWin.Core\WslcImageMutationPort.cs");
        // A port that has no owner of the SDK route sends no tag, and says so: the table is the one switch.
        Assert.Contains("ImageTagNotSentReasons.NoOwner", port, StringComparison.Ordinal);
    }

    [Fact]
    public void ProductionChannelsExposeLocalContainerRun()
    {
        Assert.True(PodWinChannelCapabilities.Direct.SupportsContainerRun);
        Assert.True(PodWinChannelCapabilities.Direct.ShowsContainerRun);
        Assert.True(PodWinChannelCapabilities.Store.SupportsContainerRun);
        Assert.True(PodWinChannelCapabilities.Store.ShowsContainerRun);
        var services = SourceTree.Read(@"src\PodWin.App\AppServices.cs");
        var flag = services[services.IndexOf("private static bool SupportsContainerRun", StringComparison.Ordinal)..];
        flag = flag[..flag.IndexOf("internal static string WslcExecutable", StringComparison.Ordinal)];
        Assert.Matches(@"=>\s*true;\s*", flag);
        Assert.Contains("DistributionChannel, SupportsImageTag, SupportsContainerRun", services, StringComparison.Ordinal);
        Assert.Contains("OrdinaryRunRelease.Production",
            SourceTree.Read(@"src\PodWin.App\SdkSessionOwnerFactory.cs"), StringComparison.Ordinal);
        Assert.Equal(OrdinaryRunQualification.Qualified, OrdinaryRunRelease.Production);
    }

    [Fact]
    public void StoreNetworkReadsRemainAvailableWithoutSessionMutations()
    {
        var context = new RuntimeCapabilityContext(
            "3.0.5", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Store);
        Assert.True(RuntimeCapabilities.Evaluate(context, RuntimeOperation.NetworkInventory).IsAvailable);
        Assert.True(RuntimeCapabilities.Evaluate(context, RuntimeOperation.NetworkInspect).IsAvailable);
    }

    [Fact]
    public void RuntimeDependenciesUseTheInjectedChannelCapabilitiesWithoutDirectDefaults()
    {
        var services = SourceTree.Read(@"src\PodWin.App\AppServices.Sandboxes.cs");
        var appServices = SourceTree.Read(@"src\PodWin.App\AppServices.cs");
        var host = SourceTree.Read(@"src\PodWin.App\AgentSandboxes\AgentMcpHost.cs");
        var sessionFactory = SourceTree.Read(@"src\PodWin.App\SdkSessionOwnerFactory.cs");
        var sandboxFactory = SourceTree.Read(@"src\PodWin.App\AgentSandboxes\SdkSandboxOwner.cs");
        Assert.Contains(
            "new SdkSandboxOwnerFactory(\n            provider.GetRequiredService<PodWinChannelCapabilities>(),\n" +
            "            provider.GetRequiredService<SandboxPrivileges>())",
            services.ReplaceLineEndings("\n"),
            StringComparison.Ordinal);
        Assert.Contains(
            "new AgentMcpHost(\n            provider.GetRequiredService<ISandboxManager>(),\n" +
            "            provider.GetRequiredService<PodWinChannelCapabilities>())",
            services.ReplaceLineEndings("\n"),
            StringComparison.Ordinal);
        Assert.Contains(
            "new SandboxOwnerScopeFactory(\n            storagePaths.SandboxDirectory,",
            services.ReplaceLineEndings("\n"),
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "new SandboxOwnerScopeFactory(\n            storagePaths.SessionDirectory,",
            services.ReplaceLineEndings("\n"),
            StringComparison.Ordinal);
        Assert.Contains(
            "provider.GetRequiredService<IUiStrings>(),\n" +
            "            provider.GetRequiredService<PodWinChannelCapabilities>())",
            services.ReplaceLineEndings("\n"),
            StringComparison.Ordinal);
        Assert.Contains(
            "new SdkSessionOwnerFactory(\n            provider.GetRequiredService<PodWinChannelCapabilities>(),",
            appServices.ReplaceLineEndings("\n"),
            StringComparison.Ordinal);
        Assert.DoesNotContain("PodWinChannelCapabilities.Direct", services, StringComparison.Ordinal);
        Assert.DoesNotContain("PodWinChannelCapabilities.Direct", host, StringComparison.Ordinal);
        Assert.Contains("channelCapabilities.Channel", sessionFactory, StringComparison.Ordinal);
        Assert.Contains("channelCapabilities.Channel", sandboxFactory, StringComparison.Ordinal);
        Assert.DoesNotContain("RuntimeChannel.Direct", sessionFactory, StringComparison.Ordinal);
        Assert.DoesNotContain("RuntimeChannel.Direct", sandboxFactory, StringComparison.Ordinal);
        Assert.DoesNotContain("sessionDirectory", sandboxFactory, StringComparison.Ordinal);
    }

    [Fact]
    public void StoreRegistersCapabilitiesForTheSelectedStoreChannel()
    {
        var storeServices = StoreStartupContractTests.ChannelView(
            SourceTree.Read(@"src\PodWin.App\AppServices.cs"), "PODWIN_STORE");

        Assert.Contains(
            "services.AddSingleton(new PodWinChannelCapabilities(DistributionChannel, SupportsImageTag, SupportsContainerRun, SupportsImageLoad, SupportsOpenShell));",
            storeServices,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "services.AddSingleton(PodWinChannelCapabilities.Direct);",
            storeServices,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "new PodWinChannelCapabilities(RuntimeChannel.Direct)",
            storeServices,
            StringComparison.Ordinal);
    }

    [Fact]
    public void SdkSessionOwnerGatesBeforeReadingTheNativeRuntimeVersion()
    {
        var sessionFactory = SourceTree.Read(@"src\PodWin.App\SdkSessionOwnerFactory.cs")
            .ReplaceLineEndings("\n");
        var preActivation = sessionFactory.IndexOf(
            "RuntimeCapabilities.EvaluateBeforeRuntimeRead(", StringComparison.Ordinal);
        var nativeRead = sessionFactory.IndexOf("WslcService.GetVersion()", StringComparison.Ordinal);
        var postActivation = sessionFactory.IndexOf(
            "RuntimeCapabilities.Evaluate(", StringComparison.Ordinal);

        Assert.True(preActivation >= 0);
        Assert.True(nativeRead >= 0);
        Assert.True(postActivation >= 0);
        Assert.True(preActivation < nativeRead);
        Assert.True(nativeRead < postActivation);
        Assert.Contains(
            "context with { InstalledRuntimeVersion = installedRuntimeVersion }",
            sessionFactory,
            StringComparison.Ordinal);
        Assert.Contains("new(\n            null, null, WslcSdk.PackageVersion,", sessionFactory, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"CapabilityContext\s*\(\s*""", sessionFactory);
        Assert.DoesNotMatch(@"InstalledRuntimeVersion\s*=\s*""\d", sessionFactory);
    }

    [Fact]
    public void SdkSandboxOwnerGatesBeforeReadingTheNativeRuntimeOrAllocatingStorage()
    {
        Assert.True(PodWinChannelCapabilities.Store.SupportsAgentSandboxes);
        var sandboxFactory = SourceTree.Read(@"src\PodWin.App\AgentSandboxes\SdkSandboxOwner.cs")
            .ReplaceLineEndings("\n");
        var preActivation = sandboxFactory.IndexOf(
            "RuntimeCapabilities.EvaluateSandboxBeforeRuntimeRead", StringComparison.Ordinal);
        var nativeRead = sandboxFactory.IndexOf("WslcService.GetVersion()", StringComparison.Ordinal);
        var postActivation = sandboxFactory.IndexOf(
            "RuntimeCapabilities.EvaluateSandbox,", StringComparison.Ordinal);
        var scopePreflight = sandboxFactory.IndexOf("ownerFactory.Preflight();", StringComparison.Ordinal);
        var storageAllocation = sandboxFactory.IndexOf(
            "new PrivateSessionStorage(\n            rootPath,",
            StringComparison.Ordinal);

        Assert.True(preActivation >= 0);
        Assert.True(nativeRead >= 0);
        Assert.True(postActivation >= 0);
        Assert.True(preActivation < nativeRead);
        Assert.True(nativeRead < postActivation);
        Assert.True(scopePreflight >= 0);
        Assert.True(storageAllocation >= 0);
        Assert.True(scopePreflight < storageAllocation);
        Assert.True(
            sandboxFactory.IndexOf("if (!channelCapabilities.SupportsAgentSandboxes)", StringComparison.Ordinal) <
            preActivation);
        Assert.Contains(
            "context with { InstalledRuntimeVersion = installedRuntimeVersion }",
            sandboxFactory,
            StringComparison.Ordinal);
        Assert.Contains("new(\n            null, null, WslcSdk.PackageVersion,", sandboxFactory, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"RequireCapabilities\s*\(\s*""\d", sandboxFactory);
        Assert.DoesNotMatch(@"InstalledRuntimeVersion\s*=\s*""\d", sandboxFactory);
        Assert.Contains(
            "var rootPath = Path.Combine(sandboxDirectory, sandboxId.ToString(\"N\"));",
            sandboxFactory,
            StringComparison.Ordinal);
        Assert.DoesNotContain("unavailable in the Microsoft Store build", sandboxFactory,
            StringComparison.Ordinal);
    }

    [Fact]
    public void StoreAgentSandboxPageExposesTheSameEnabledMcpControls()
    {
        Assert.True(PodWinChannelCapabilities.Store.SupportsAgentSandboxes);
        Assert.True(PodWinChannelCapabilities.Store.SupportsMcp);
        Assert.True(PodWinChannelCapabilities.Store.ShowsAgentSandboxSettings);

        var controller = new StoreController();
        using var viewModel = new AgentSandboxesViewModel(
            null!, null!, controller, null!, null!, null!, LocalizationTests.English,
            PodWinChannelCapabilities.Store);
        Assert.Equal(AgentMcpState.Disabled, viewModel.McpState);
        Assert.False(viewModel.IsStatusInfoVisible);
        Assert.True(viewModel.IsEnableActionVisible);
        Assert.False(viewModel.IsDisableActionVisible);
        Assert.Equal(
            LocalizationTests.English.GetString("AgentSandboxesMcpBadgeOff"),
            viewModel.McpBadgeText);
        Assert.Equal(6, NavigationShortcutMap.NumberFor(NavigationDestination.AgentSandboxes));
        Assert.True(NavigationShortcutMap.TryGetDestination(6, out var destination));
        Assert.Equal(NavigationDestination.AgentSandboxes, destination);
        Assert.Contains(
            "if (!pages.ChannelCapabilities.ShowsAgentSandboxSettings)",
            SourceTree.Read(@"src\PodWin.App\SettingsPage.xaml.cs"),
            StringComparison.Ordinal);
    }

    [Fact]
    public void SettingsPageConsultsTheCapabilityBeforeShowingSandboxSettings()
    {
        var source = SourceTree.Read(@"src\PodWin.App\SettingsPage.xaml.cs").ReplaceLineEndings("\n");

        Assert.Contains(
            "if (!pages.ChannelCapabilities.ShowsAgentSandboxSettings)\n" +
            "            SettingsSandboxDetails.Visibility = Visibility.Collapsed;",
            source,
            StringComparison.Ordinal);
    }

    [Fact]
    public void SessionConsentAndStorageErrorsAreWiredToChannelResources()
    {
        var sessions = SourceTree.Read(@"src\PodWin.App\AppServices.Sessions.cs");
        var services = SourceTree.Read(@"src\PodWin.App\AppServices.cs");
        var sandboxConsent = SourceTree.Read(
            @"src\PodWin.App\AgentSandboxes\WinUiSandboxConsent.cs");
        var sandboxServices = SourceTree.Read(
            @"src\PodWin.App\AppServices.Sandboxes.cs");

        // One contiguous registration: dropping or nulling any argument must fail, and another
        // registration's LocalDiagnostics argument must not satisfy it.
        Assert.Contains(
            "newSessionLaunchFlowViewModel(" +
            "provider.GetRequiredService<ISessionLaunchFlowActions>()," +
            "provider.GetRequiredService<IUiStrings>()," +
            "provider.GetRequiredService<PodWinChannelCapabilities>()," +
            "provider.GetService<LocalDiagnostics>()," +
            "provider.GetRequiredService<ISessionOwnerFactory>().IsCreateQualifiedOnHost," +
            "provider.GetService<OpenShellList>()," +
            "provider.GetService<StorageOperationGate>()))",
            string.Concat(sessions.Where(character => !char.IsWhiteSpace(character))),
            StringComparison.Ordinal);
        Assert.Contains(
            "storagePaths.GetStorageUnavailableMessage(strings)",
            services,
            StringComparison.Ordinal);
        Assert.Contains(
            "storagePaths.GetPrivateStorageUnavailableMessage(strings, path)",
            services,
            StringComparison.Ordinal);
        Assert.Contains(
            "provider.GetRequiredService<PodWinChannelCapabilities>())",
            sandboxServices,
            StringComparison.Ordinal);
        Assert.Contains(
            "argv, channelCapabilities.Channel",
            sandboxConsent,
            StringComparison.Ordinal);
    }

    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public async Task StoreMcpControllerEnablesAndUsesTheStoreAliasConfiguration()
    {
        if (!OperatingSystem.IsWindows())
            return;
        var manager = new McpFakeManager();
        await using var host = new AgentMcpHost(manager,
            () => NamedPipeMcpTransport.IssueEndpoint() with
            {
                AppExecutable = Path.Combine(Path.GetTempPath(), "PodWin.exe")
            },
            PodWinChannelCapabilities.Store);
        var session = new AgentSandboxSession();
        using var controller = new AgentMcpController(
            host, session, LocalizationTests.English, PodWinChannelCapabilities.Store,
            new LocalDiagnostics(null));
        var defaultsRead = false;

        await controller.EnableAsync(() =>
        {
            defaultsRead = true;
            return new AgentSandboxSettings(
                false, new NetworkPolicy([]), new SandboxLimits(), 1, 1024);
        }, CancellationToken.None);

        Assert.False(defaultsRead);
        Assert.True(controller.IsEnabled);
        Assert.Equal(AgentMcpState.Serving, controller.State);
        Assert.True(session.IsEnabled);
        Assert.NotNull(host.Endpoint);
        Assert.Equal(0, manager.Dispatches);
        using var configuration = JsonDocument.Parse(controller.ClientConfiguration);
        Assert.Equal(McpClientLaunch.CommandFor(RuntimeChannel.Store),
            configuration.RootElement.GetProperty("command").GetString());
    }

    private sealed class StoreController : IAgentMcpController
    {
        public event EventHandler? Changed;
        public int EnableCalls { get; private set; }
        public bool IsEnabled => false;
        public string Status => LocalizationTests.English.GetString("AgentSandboxesListenerDisabled");
        public string ClientConfiguration => "";
        public AgentMcpState State => AgentMcpState.Disabled;
        public Task EnableAsync(Func<AgentSandboxSettings> defaults, CancellationToken token)
        {
            EnableCalls++;
            Changed?.Invoke(this, EventArgs.Empty);
            return Task.CompletedTask;
        }
        public Task DisableAsync(CancellationToken token) => Task.CompletedTask;
    }
}

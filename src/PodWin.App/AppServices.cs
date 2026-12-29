using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Windows.ApplicationModel.Resources;
using PodWin.Core;
using PodWin.Core.Catalog;
using PodWin.Core.Egress;
using PodWin.Presentation;
using PodWin.Presentation.Logging;

namespace PodWin.App;

internal static partial class AppServices
{
    private static bool SupportsImageTag =>
#if PODWIN_UI_SMOKE
        true;
#else
        ImageTagQualification.IsHostQualified(
            HostArchitecture.Current(), Environment.OSVersion.Version.Build, WslcSdk.PackageVersion);
#endif
    private static bool SupportsContainerRun => true;
    private static bool SupportsImageLoad =>
#if PODWIN_UI_SMOKE
        true;
#else
        ImageLoadQualification.IsHostQualified(DistributionChannel, HostArchitecture.Current(),
            Environment.OSVersion.Version.Build, WslcSdk.PackageVersion);
#endif
    // Open shell needs the host qualification of ShellQualification. The interface-test build shows it with a fake launcher.
    private static bool SupportsOpenShell =>
#if PODWIN_UI_SMOKE
        true;
#else
        PodWin.Core.Shells.ShellQualification.IsHostQualified(DistributionChannel, HostArchitecture.Current());
#endif
    internal static string WslcExecutable { get; } =
#if PODWIN_UI_SMOKE
        "Test-only in-memory runtime";
#else
        Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WSL", "wslc.exe");
#endif

    internal static RuntimeChannel DistributionChannel =>
#if PODWIN_DIRECT
        RuntimeChannel.Direct;
#else
        RuntimeChannel.Store;
#endif

    internal static ChannelStoragePaths ResolveStoragePaths()
    {
#if PODWIN_UI_SMOKE
        return new("", "", "", "", "");
#else
        var channel = DistributionChannel;
        var hasPackageIdentity = HasPackageIdentity();
        if ((channel == RuntimeChannel.Store) != hasPackageIdentity)
            throw new InvalidOperationException("The build channel does not match the process package identity.");
        var packageLocalFolderPath = channel == RuntimeChannel.Store
            ? Windows.Storage.ApplicationData.Current.LocalFolder.Path
            : null;
        return ChannelStoragePaths.Create(channel, hasPackageIdentity,
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            packageLocalFolderPath,
            channel == RuntimeChannel.Store
                ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
                : null);
#endif
    }

    internal static ServiceProvider Create(LocalDiagnostics diagnostics, ChannelStoragePaths storagePaths)
    {
        var services = new ServiceCollection();
        services.AddLogging(logging =>
        {
            diagnostics.Log?.AddTo(logging);
            logging.AddProvider(diagnostics);
        });
        services.AddSingleton(diagnostics.Log?.Operations ?? OperationLog.None);
        services.AddSingleton(diagnostics);
        services.AddSingleton(new PodWinChannelCapabilities(DistributionChannel, SupportsImageTag, SupportsContainerRun, SupportsImageLoad, SupportsOpenShell));
        services.AddSingleton<OpenShellList>();
#if PODWIN_UI_SMOKE
        services.AddSingleton<ICommandRunner>(NativeSmokePolicy.WrapRunner(NativeSmokeRuntime.Instance));
        services.AddSingleton<IContainerShellLauncher>(NativeSmokeRuntime.Instance.CreateShellLauncher());
        services.AddSingleton<ISessionStorage>(NativeSmokeRuntime.Instance);
        services.AddSingleton<ISessionOwnerFactory>(NativeSmokeRuntime.Instance);
        services.AddSingleton<ISettingsStore>(NativeSmokeRuntime.Instance);
        services.AddSingleton<IPrivateStorageRepairer>(NativeSmokeRuntime.Instance);
        services.AddSingleton<IRuntimePrerequisites>(NativeSmokeRuntime.Instance);
        services.AddSingleton(NativeSmokeRuntime.CreateImageArchivePicker());
        services.AddSingleton(NativeSmokeRuntime.Instance.CreateImageLoadStaging());
        // The Run form reads its folders, ports and presets from fakes, so the smoke run never touches the PC.
        services.AddSingleton(NativeSmokeRuntime.Instance.RunFolderChecker);
        services.AddSingleton(NativeSmokeRuntime.Instance.RunPortReader);
        services.AddSingleton(NativeSmokeRuntime.CreateRunPresetStore());
        services.AddSingleton<ISdkPrerequisiteProbe, NativeSmokeSdkPrerequisiteProbe>();
        services.AddSingleton<Func<int?>>(() => NativeSmokeSdkPrerequisiteProbe.QualifiedWindowsBuild);
        services.AddSingleton(provider => new NativeRuntimeObserver(
            provider.GetRequiredService<ISdkPrerequisiteProbe>(),
            provider.GetRequiredService<PodWinChannelCapabilities>(),
            new NativeRuntimeHostFacts(NativeSmokeSdkPrerequisiteProbe.QualifiedWindowsBuild,
                NativeSmokeSdkPrerequisiteProbe.QualifiedArchitecture,
                NativeSmokeSdkPrerequisiteProbe.SdkPackageVersion),
            TimeProvider.System, TimeSpan.FromSeconds(15)));
#else
        // Resolve the package cache only for a confirmed load, never during startup or discovery.
        if (SupportsImageLoad)
            services.AddSingleton<IImageLoadStaging>(_ => new StoreImageLoadStaging(
                () => Windows.Storage.ApplicationData.Current.LocalCacheFolder.Path));
        services.AddSingleton<ICommandRunner>(provider => new LoggedCommandRunner(
            new CommandRunner(WslcExecutable, TimeSpan.FromSeconds(30)), provider.GetRequiredService<OperationLog>()));
        services.AddSingleton<IContainerShellLauncher>(provider => new ContainerShells.WindowsContainerShellLauncher(
            new ShellLaunchDiagnostics(provider.GetRequiredService<LocalDiagnostics>())));
        services.AddSingleton<ISdkPrerequisiteProbe, SdkPrerequisiteProbe>();
        services.AddSingleton<Func<int?>>(() => Environment.OSVersion.Version.Build);
        services.AddSingleton(provider => new NativeRuntimeObserver(
            provider.GetRequiredService<ISdkPrerequisiteProbe>(),
            provider.GetRequiredService<PodWinChannelCapabilities>(),
            new NativeRuntimeHostFacts(Environment.OSVersion.Version.Build, HostArchitecture.Current(),
                WslcSdk.PackageVersion),
            TimeProvider.System, TimeSpan.FromSeconds(15)));
        services.AddSingleton<IRuntimePrerequisites>(provider => new RuntimePrerequisites(ReadRuntimeContext,
            new CommandRunner(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "wsl.exe"),
                TimeSpan.FromSeconds(30), outputEncoding: new UnicodeEncoding(false, true, true)),
            provider.GetRequiredService<ISdkPrerequisiteProbe>(), HostArchitecture.Current,
            // Every WSL update replaces this file. System32\wsl.exe belongs to Windows and stays the same.
            () => WslProgramStamp.Read(Path.Combine(Path.GetDirectoryName(WslcExecutable)!, "wsl.exe"))));
        services.AddSingleton<ISessionStorage>(provider =>
        {
            var strings = provider.GetRequiredService<IUiStrings>();
            return new PrivateSessionStorage(
                storagePaths.SessionDirectory,
                storagePaths.PrivateStoreDirectory is { } privateStoreDirectory
                    ? [privateStoreDirectory]
                    : [],
                storagePaths.GetStorageUnavailableMessage(strings),
                path => storagePaths.GetPrivateStorageUnavailableMessage(strings, path),
                strings.GetString("SessionStorageRetainedSessionExists"));
        });
        services.AddSingleton<IPrivateStorageRepairer>(_ => new PrivateStorageRepairer(
            new[] { storagePaths.PrivateStoreDirectory, storagePaths.SessionDirectory,
                storagePaths.SandboxDirectory }
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .Select(path => path!)));
        services.AddSingleton<IRunFolderChecker>(_ => new WindowsRunFolderChecker(storagePaths.OwnFolders()));
        services.AddSingleton<IHostPortReader, WindowsHostPortReader>();
        services.AddSingleton<IRunPresetStore>(_ => new JsonRunPresetStore(
            storagePaths.SettingsDirectory, new WindowsHiddenValueProtector()));
        services.AddSingleton<IRunEnvironmentFileStore>(_ => new PrivateRunEnvironmentFiles(storagePaths.RunFilesDirectory));
        services.AddSingleton<ISessionOwnerFactory>(provider => new SdkSessionOwnerFactory(
            provider.GetRequiredService<PodWinChannelCapabilities>(),
            provider.GetRequiredService<IRunFolderChecker>(),
            provider.GetRequiredService<IHostPortReader>(),
            provider.GetRequiredService<ICommandRunner>(),
            provider.GetRequiredService<IRunEnvironmentFileStore>(),
            provider.GetRequiredService<OperationLog>()));
        services.AddSingleton<ISettingsStore>(_ =>
        {
            var store = new JsonSettingsStore(storagePaths.SettingsDirectory);
            return storagePaths.LegacySettingsDirectory is { } legacy
                ? new MigratingSettingsStore(store,
                    ct => LegacySettingsMigration.RunAsync(legacy, storagePaths.SettingsDirectory, ct),
                    result => diagnostics.Record(result.Outcome == SettingsMigrationOutcome.Failed
                        ? DiagnosticEvent.SettingsMigrationFailed : DiagnosticEvent.SettingsMigrationSkipped,
                        result.HResult))
                : store;
        });
#endif
        services.AddSessionServices();
        services.AddPolicyServices();
        services.AddImagePickerServices(storagePaths);
        services.AddSingleton<RunPresetCatalog>();
        services.AddSingleton(provider => new RunFormServices
        {
            Ports = provider.GetRequiredService<IHostPortReader>(),
            Folders = provider.GetRequiredService<IRunFolderChecker>(),
            Presets = provider.GetRequiredService<RunPresetCatalog>(),
#if PODWIN_UI_SMOKE
            LoadStarters = async token => NativeSmokeRuntime.WithShellStarter(
                (await SafeStartersCatalogLoader.LoadFileAsync(SafeStartersCatalogPath, token)).Catalog),
            FolderPicker = NativeSmokeRuntime.Instance.RunFolderPicker
#else
            LoadStarters = async token => (await SafeStartersCatalogLoader.LoadFileAsync(SafeStartersCatalogPath, token)).Catalog
#endif
        });
        services.AddSingleton(provider => new OwnedRuntimeTelemetry(
            provider.GetRequiredService<OwnedSessionService>(), WslcExecutable,
            provider.GetRequiredService<IRuntimePrerequisites>()));
#if !PODWIN_UI_SMOKE
        services.AddSandboxServices(storagePaths);
#else
        services.AddSingleton<AgentSandboxSession>();
        // The version of the fake runtime, never the one of the host, so that a review reads the same on every PC.
        services.AddSingleton(_ => new SandboxPrivileges(static () => NativeSmokeRuntime.Instance.IsListing
            ? NativeSmokeRuntime.ListingWslcVersion : NativeSmokeSdkPrerequisiteProbe.RuntimeVersion));
        services.AddSingleton<NativeSmokeSandboxServices>(provider => new NativeSmokeSandboxServices(
            provider.GetRequiredService<AgentSandboxSession>(),
            () => provider.GetRequiredService<AgentSandboxConsent>()));
        services.AddSingleton<Core.Contracts.ISandboxManager>(p => p.GetRequiredService<NativeSmokeSandboxServices>());
        services.ForwardSandboxUserOperations();
        services.AddSingleton<IAgentMcpController>(p => p.GetRequiredService<NativeSmokeSandboxServices>());
        services.AddSingleton<IAgentSandboxDispatcher>(p => p.GetRequiredService<NativeSmokeSandboxServices>());
        services.AddSingleton<IRetainedSandboxStore>(p => p.GetRequiredService<NativeSmokeSandboxServices>());
        // The operation-consent scenario asks for each synthetic request in the layout that the request names, so that the
        // journey sees both the 1.6.0 layout that ships while the switch is off and the destinations layout.
        services.AddSingleton(new SandboxDestinationsAvailability(static () =>
            SandboxEgressFeature.IsEnabled || NativeSmokeRuntime.Instance.AgentOperationDestinations));
        services.AddSingleton<ISessionStorageMeter>(p => p.GetRequiredService<NativeSmokeSandboxServices>());
        // The interface-test build counts as proven. Its compactor and its disks are fakes that open nothing.
        services.AddSingleton(DiskCompactionAvailability.On);
        // The listing pictures show the app as the tables of qualified PCs leave it: the features that ship off are off, and
        // the last registration of each is the one that the app gets. Every journey keeps the registrations above.
        if (NativeSmokeRuntime.Instance.IsListing)
        {
            services.AddSingleton(new PodWinChannelCapabilities(
                DistributionChannel,
                ImageTagQualification.IsHostQualified(
                    NativeSmokeSdkPrerequisiteProbe.QualifiedArchitecture,
                    NativeSmokeSdkPrerequisiteProbe.QualifiedWindowsBuild, WslcSdk.PackageVersion),
                SupportsContainerRun,
                ImageLoadQualification.IsHostQualified(
                    DistributionChannel, NativeSmokeSdkPrerequisiteProbe.QualifiedArchitecture,
                    NativeSmokeSdkPrerequisiteProbe.QualifiedWindowsBuild, WslcSdk.PackageVersion),
                PodWin.Core.Shells.ShellQualification.IsHostQualified(
                    DistributionChannel, NativeSmokeSdkPrerequisiteProbe.QualifiedArchitecture)));
            services.AddSingleton(DiskCompactionAvailability.Evaluate(
                DistributionChannel, NativeSmokeSdkPrerequisiteProbe.QualifiedArchitecture,
                NativeSmokeSdkPrerequisiteProbe.QualifiedWindowsBuild, WslcSdk.PackageVersion));
        }
        services.AddSingleton<IVirtualDiskCompactor>(p => p.GetRequiredService<NativeSmokeSandboxServices>());
        services.AddSingleton<IDiskCompactionSource>(p => p.GetRequiredService<NativeSmokeSandboxServices>());
        services.AddSingleton(provider => new AgentSandboxes.WinUiSandboxConsent(
            () => provider.GetRequiredService<Core.Contracts.ISandboxManager>(),
            provider.GetRequiredService<IUiStrings>(),
            provider.GetRequiredService<PodWinChannelCapabilities>())
        {
            DestinationsAvailable = provider.GetRequiredService<SandboxDestinationsAvailability>(),
            Privileges = provider.GetRequiredService<SandboxPrivileges>()
        });
        services.AddSingleton<IAgentSandboxDialogs>(provider =>
            provider.GetRequiredService<AgentSandboxes.WinUiSandboxConsent>());
        services.ForwardHumanSandboxTrialConfirmation<AgentSandboxes.WinUiSandboxConsent>();
        services.AddTransient<HumanSandboxTrialViewModel>();
        services.AddHumanSandboxTrialFactory();
        // Explicit fake for the smoke composition; never host-derived.
        services.AddSingleton<IHumanSandboxTrialAvailability>(NativeSmokeHumanSandboxTrialAvailability.FakeQualified);
        services.AddSingleton<AgentSandboxConsent>();
        services.AddSingleton<RetainedSandboxStorageService>();
        services.AddSingleton<RetainedSandboxStorageViewModel>();
        if (SandboxEgressFeature.IsEnabled)
        {
            services.AddSingleton<SandboxDestinationsViewModel>();
        }
        if (!SandboxEgressFeature.IsEnabled && NativeSmokeRuntime.Instance.IsSandboxDestinations)
        {
            services.AddSingleton<SandboxDestinationsViewModel>();
        }
        services.AddSingleton<AgentSandboxesViewModel>();
#endif
        services.AddSingleton<StorageOperationGate>();
        // PodWin holds the session while it has one, or while an attempt to open it holds the storage until PodWin closes.
        services.AddSingleton(provider => new DiskCompactionService(
            provider.GetRequiredService<DiskCompactionAvailability>(),
            provider.GetRequiredService<RetainedSandboxStorageService>(),
            provider.GetRequiredService<IDiskCompactionSource>(),
            provider.GetRequiredService<IVirtualDiskCompactor>(),
            provider.GetRequiredService<WslcClient>(),
            provider.GetRequiredService<IRuntimePrerequisites>(),
            () =>
            {
                var owned = provider.GetRequiredService<OwnedSessionService>();
                return owned.Lifecycle is not null || owned.HoldsUnfinishedAttempt;
            }));
        services.AddSingleton<StorageInsightsService>();
        services.AddSingleton<StorageInsightsViewModel>();
        services.AddSingleton<INetworkReader, OwnedNetworkReader>();
        services.AddSingleton<ConnectionDialogsHost>();
        services.AddSingleton(provider => new ConnectionService(provider.GetRequiredService<WslcClient>(),
            provider.GetRequiredService<ConnectionDialogsHost>(), provider.GetRequiredService<IRuntimePrerequisites>()));
        services.AddSingleton<IUiStrings>(_ => new ResourceStrings(new ResourceLoader().GetString));
#if PODWIN_DIRECT
#if PODWIN_UI_SMOKE
        services.AddSingleton<DirectStartup.IDirectStartupCommandProvider, DirectStartup.NativeSmokeStartup>();
        services.AddSingleton<DirectStartup.IDirectStartupStore, DirectStartup.NativeSmokeStartup>();
        services.AddSingleton<DirectStartup.IWindowsStartupApprovalReader, DirectStartup.NativeSmokeStartup>();
#else
        services.AddSingleton<DirectStartup.IDirectStartupCommandProvider, DirectStartup.DirectStartupCommandLocator>();
        services.AddSingleton<DirectStartup.IDirectStartupStore, DirectStartup.WindowsDirectStartupStore>();
        services.AddSingleton<DirectStartup.IWindowsStartupApprovalReader, DirectStartup.WindowsStartupApprovalReader>();
#endif
        services.AddSingleton<DirectStartup.DirectStartupRegistration>();
        services.AddSingleton<DirectStartup.DirectStartupRegistrationFacade>();
#endif
        services.AddSingleton<IPortLinkLauncher, PublishedPortLinkLauncher>();
        services.AddTransient<PublishedPortLinksViewModel>();
        services.AddSingleton<Func<PublishedPortLinksViewModel>>(provider =>
            () => provider.GetRequiredService<PublishedPortLinksViewModel>());
        services.AddSingleton<CommandPaletteViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<MainViewModel>();
        services.AddSingleton<FirstRunSetupViewModel>();
        services.AddSingleton<INavigationService, NavigationService>();
        services.AddSingleton<NavigationViewModel>();
        services.AddSingleton<PodWin.App.Shell.SessionFlyoutPresenterFactory>();
        services.AddSingleton<MainWindow>();
        return services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true,
            ValidateScopes = true
        });
    }

#if !PODWIN_UI_SMOKE
    internal static RuntimeCapabilityContext ReadRuntimeContext() => new(
        FileVersionInfo.GetVersionInfo(WslcExecutable).FileVersion, null, WslcSdk.PackageVersion,
        Environment.OSVersion.Version.Build,
        HostArchitecture.Current(),
        DistributionChannel);
#endif

    private static bool HasPackageIdentity()
    {
        uint length = 0;
        var result = GetCurrentPackageFullName(ref length, IntPtr.Zero);
        return PackageIdentityResult.HasPackageIdentity(result, length);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GetCurrentPackageFullName(ref uint packageFullNameLength, IntPtr packageFullName);
}

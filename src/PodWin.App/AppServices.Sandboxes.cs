using Microsoft.Extensions.DependencyInjection;
using PodWin.Core;
using PodWin.Core.Contracts;
using PodWin.Core.Egress;
using PodWin.Presentation;
using PodWin.App.AgentSandboxes;

namespace PodWin.App;

internal static partial class AppServices
{
#if !PODWIN_UI_SMOKE
    // Registers the sandbox lifecycle graph with fresh UI consent. The graph
    // uses the SDK owner for deny-all sandboxes and still requires fresh UI consent.
    // Nothing here starts, discovers,
    // or touches a WSLc session.
    // destinations is the one answer to "are approved destinations available?" for the dialogs, the reading of an agent request
    // and the check of the hosts that the person allows. It is the switch unless a caller says otherwise.
    internal static IServiceCollection AddSandboxServices(
        this IServiceCollection services, ChannelStoragePaths storagePaths,
        SandboxDestinationsAvailability? destinations = null)
    {
        destinations ??= new SandboxDestinationsAvailability(static () => SandboxEgressFeature.IsEnabled);
        services.AddSingleton(destinations);
        // The sandbox scope must use the SDK sandbox owner factory, not the regular session
        // owner factory, so AcquireSandboxOwnerLease succeeds after a normal native session
        // starts. The sandbox factory checks capability before allocation.
        services.AddSingleton(provider => new SdkSandboxOwnerFactory(
            provider.GetRequiredService<PodWinChannelCapabilities>(),
            provider.GetRequiredService<SandboxPrivileges>()));
        // The version that a review names is the one that was read for the current discovery. Nothing here reads the runtime.
        services.AddSingleton(provider => new SandboxPrivileges(() =>
        {
            var main = provider.GetRequiredService<MainViewModel>();
            return main.NativeRuntime.VersionFor(main.Environment, DistributionChannel);
        }));
        services.AddSingleton<ISandboxOwnerScopeFactory>(provider => new SandboxOwnerScopeFactory(
            storagePaths.SandboxDirectory,
            storagePaths.PrivateStoreDirectory,
            storagePaths.GetStorageUnavailableMessage(provider.GetRequiredService<IUiStrings>()),
            path => storagePaths.GetPrivateStorageUnavailableMessage(
                provider.GetRequiredService<IUiStrings>(), path),
            provider.GetRequiredService<SdkSandboxOwnerFactory>(),
            provider.GetRequiredService<WslcClient>()));
        services.AddSingleton<AgentSandboxSession>();
        services.AddSingleton<IAgentSandboxDispatcher, WinUiSandboxDispatcher>();
        services.AddSingleton(provider => new WinUiSandboxConsent(() => provider.GetRequiredService<ISandboxManager>(),
            provider.GetRequiredService<IUiStrings>(),
            provider.GetRequiredService<PodWinChannelCapabilities>())
        {
            DestinationsAvailable = provider.GetRequiredService<SandboxDestinationsAvailability>(),
            Privileges = provider.GetRequiredService<SandboxPrivileges>()
        });
        services.AddSingleton<IAgentSandboxDialogs>(provider => provider.GetRequiredService<WinUiSandboxConsent>());
        services.AddSingleton(provider => new AgentSandboxConsent(
            provider.GetRequiredService<AgentSandboxSession>(),
            provider.GetRequiredService<IAgentSandboxDialogs>(),
            provider.GetRequiredService<IAgentSandboxDispatcher>(),
            // The hosts that the person allows at the moment of the question. Without destinations there is nothing to compare.
            () => provider.GetRequiredService<SandboxDestinationsAvailability>().IsAvailable
                ? provider.GetRequiredService<SettingsViewModel>().CurrentAgentSandboxes.InForce
                : null));
        services.AddSingleton<ISandboxAuthorizer>(provider => provider.GetRequiredService<AgentSandboxConsent>());
        services.AddSandboxNetworkPolicyEnforcer(
            static policy => new SandboxEgressLease(policy, new EgressServices(
                new SystemEgressResolver(),
                new SocketEgressConnector(),
                new SystemLocalAddressSource(),
                TimeProvider.System)));
        services.AddSingleton<ISandboxTokenMeter, AbsentSandboxTokenMeter>();
        services.AddSingleton<ISandboxReclaimer, VhdxReclaimer>();
        services.AddSingleton<SandboxRuntimeServices>();
        services.AddSingleton<ISandboxManager>(provider => new WslcSandboxManager(
            provider.GetRequiredService<ISandboxOwnerScopeFactory>(),
            provider.GetRequiredService<SandboxRuntimeServices>(),
            TimeProvider.System, new SandboxFailureReporter(
                provider.GetRequiredService<LocalDiagnostics>(),
                provider.GetRequiredService<AgentSandboxSession>())));
        services.ForwardSandboxUserOperations();
        services.ForwardHumanSandboxTrialConfirmation<WinUiSandboxConsent>();
        services.AddTransient<HumanSandboxTrialViewModel>();
        services.AddHumanSandboxTrialFactory();
        services.AddHumanSandboxTrialAvailability(
            WslcSdk.PackageVersion, Environment.OSVersion.Version.Build, HostArchitecture.Current(), DistributionChannel);
        services.AddSingleton(provider => new AgentMcpHost(
            provider.GetRequiredService<ISandboxManager>(),
            provider.GetRequiredService<PodWinChannelCapabilities>()));
        services.AddSingleton<IAgentMcpController>(provider => new AgentMcpController(
            provider.GetRequiredService<AgentMcpHost>(),
            provider.GetRequiredService<AgentSandboxSession>(),
            provider.GetRequiredService<IUiStrings>(),
            provider.GetRequiredService<PodWinChannelCapabilities>(),
            provider.GetRequiredService<LocalDiagnostics>(),
            provider.GetRequiredService<SandboxDestinationsAvailability>()));
        services.AddSingleton<IRetainedSandboxStore>(_ => new PrivateSessionStorage.RetainedSandboxStore(
            storagePaths.SandboxDirectory, storagePaths.SessionDirectory,
            storagePaths.PrivateStoreDirectory is { } privateStore
                ? [privateStore, storagePaths.SandboxDirectory]
                : [storagePaths.SandboxDirectory]));
        services.AddSingleton<IRetainedSandboxStorageReporter, RetainedSandboxStorageDiagnostics>();
        services.AddSingleton<RetainedSandboxStorageService>();
        services.AddSingleton<RetainedSandboxStorageViewModel>();
        // The Storage card reads the session folder with attribute-only opens: it never opens the disk itself.
        services.AddSingleton<ISessionStorageMeter>(_ => new SessionFolderSizeReader(
            storagePaths.SessionDirectory,
            storagePaths.PrivateStoreDirectory is { } privateStoreRoot ? [privateStoreRoot] : []));
        // Compacting a disk is off until it has been proven on a real PC: DiskCompactionQualification has no row yet, so the
        // card says why and offers nothing. The adapters are registered anyway, and nothing opens a disk without a review.
        services.AddSingleton(_ => DiskCompactionAvailability.Evaluate(
            DistributionChannel, HostArchitecture.Current(), Environment.OSVersion.Version.Build, WslcSdk.PackageVersion));
        services.AddSingleton<IVirtualDiskCompactor, VirtualDiskCompactor>();
        services.AddSingleton<IDiskCompactionSource>(provider => new DiskCompactionSource(
            provider.GetRequiredService<ISessionStorage>(), storagePaths.SessionDirectory, storagePaths.SandboxDirectory));
        if (destinations.IsAvailable)
        {
            services.AddSingleton<SandboxDestinationsViewModel>();
        }
        services.AddSingleton<AgentSandboxesViewModel>();
        services.AddSingleton(provider => new AppServiceLifetime(
            (IAsyncDisposable)provider, provider.GetRequiredService<SessionShutdownCoordinator>(), async token =>
            {
                token.ThrowIfCancellationRequested();
                await provider.GetRequiredService<AgentMcpHost>().DisposeAsync().ConfigureAwait(false);
                await provider.GetRequiredService<ISandboxManager>().DisposeAsync().ConfigureAwait(false);
            }, diagnostics: provider.GetService<LocalDiagnostics>()));
        return services;
    }

    private sealed class SandboxFailureReporter(
        LocalDiagnostics diagnostics, AgentSandboxSession session) : ISandboxFailureReporter
    {
        public void Report(SandboxFailureOperation operation, int errorCode)
        {
            if (operation == SandboxFailureOperation.AgentCreate)
            {
                ReportAgentCreate(errorCode, WslcSdkFailure.None);
                return;
            }
            var diagnostic = operation switch
            {
                SandboxFailureOperation.Notification => DiagnosticEvent.SandboxNotificationFailed,
                SandboxFailureOperation.Expiry => DiagnosticEvent.SandboxExpiryFailed,
                SandboxFailureOperation.Execution => DiagnosticEvent.SandboxExecutionFailed,
                _ => throw new ArgumentOutOfRangeException(nameof(operation))
            };
            diagnostics.Record(diagnostic, errorCode);
        }

        public void ReportAgentCreate(int errorCode, WslcSdkFailure cause)
        {
            diagnostics.Record(DiagnosticEvent.AgentSandboxCreateFailed, errorCode);
            session.ReportCreateFailure(cause);
        }
    }
#endif
}

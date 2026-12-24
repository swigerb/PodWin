using Microsoft.Extensions.DependencyInjection;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.App;

internal static partial class AppServices
{
    // Registers the session lifecycle graph. Nothing here starts, discovers, or touches a WSLc session; the
    // ICommandRunner, ISessionStorage, ISessionOwnerFactory and IUiStrings edges stay with the caller.
    internal static IServiceCollection AddSessionServices(this IServiceCollection services)
    {
        services.AddSingleton<WslcClient>();
        services.AddSingleton<ExternalSessionDiscovery>();
        services.AddSingleton<OwnedSessionService>();
        services.AddSingleton<SessionShutdownCoordinator>();
        services.AddSingleton(provider => new AppServiceLifetime(
            (IAsyncDisposable)provider, provider.GetRequiredService<SessionShutdownCoordinator>(),
            diagnostics: provider.GetService<LocalDiagnostics>()));
        services.AddSingleton<SessionLaunchCoordinator>();
        services.AddSingleton<SessionObservationFlow>();
        services.AddSingleton<ISessionLifecycleActions, OwnedSessionLifecycleActions>();
        services.AddSingleton<SessionLifecycleViewModel>();
        services.AddSingleton(provider => new OwnedSessionRequestDefaults(
            provider.GetRequiredService<PodWinChannelCapabilities>().LegacyOwnedSessionRequest));
        services.AddSingleton<ISessionLaunchFlowActions, OwnedSessionLaunchFlowActions>();
        // The storage gate tells the flow when PodWin compacts the disk of its session. The flow then refuses to start that
        // session until the compaction ends. The gate is optional, because only the app's full graph has a Storage card.
        services.AddSingleton(provider => new SessionLaunchFlowViewModel(
            provider.GetRequiredService<ISessionLaunchFlowActions>(),
            provider.GetRequiredService<IUiStrings>(),
            provider.GetRequiredService<PodWinChannelCapabilities>(),
            provider.GetService<LocalDiagnostics>(),
            provider.GetRequiredService<ISessionOwnerFactory>().IsCreateQualifiedOnHost,
            provider.GetService<OpenShellList>(),
            provider.GetService<StorageOperationGate>()));
        services.AddSingleton<SessionStatusViewModel>();
        return services;
    }
}

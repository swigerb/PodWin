using Microsoft.Extensions.DependencyInjection;
using PodWin.Presentation;
using PodWin.Core;

namespace PodWin.App;

internal static class SandboxServiceForwarding
{
    internal static IServiceCollection ForwardSandboxUserOperations(this IServiceCollection services)
    {
        services.AddSingleton<ISandboxUserOperations>(provider =>
            (ISandboxUserOperations)provider.GetRequiredService<Core.Contracts.ISandboxManager>());
        return services;
    }

    internal static IServiceCollection ForwardHumanSandboxTrialConfirmation<TConfirmation>(
        this IServiceCollection services) where TConfirmation : class, IHumanSandboxTrialConfirmation
    {
        services.AddSingleton<IHumanSandboxTrialConfirmation>(provider =>
            provider.GetRequiredService<TConfirmation>());
        return services;
    }
}

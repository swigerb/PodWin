using Microsoft.Extensions.DependencyInjection;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.App;

internal static class HumanSandboxTrialComposition
{
    internal static IServiceCollection AddHumanSandboxTrialFactory(this IServiceCollection services)
    {
        // One memory for the whole launch, so that the review offers the command that was chosen last and the trials know which
        // sandbox holds the slot.
        services.AddSingleton<HumanSandboxTrialMemory>();
        services.AddSingleton<Func<HumanSandboxTrialViewModel>>(provider => () =>
        {
            var viewModel = provider.GetRequiredService<HumanSandboxTrialViewModel>();
            viewModel.AttachConfirmation(provider.GetRequiredService<IHumanSandboxTrialConfirmation>());
            return viewModel;
        });
        return services;
    }

    internal static IServiceCollection AddHumanSandboxTrialAvailability(this IServiceCollection services,
        string sdkPackageVersion, int? windowsBuild, RuntimeArchitecture architecture, RuntimeChannel channel)
    {
        services.AddSingleton<IHumanSandboxTrialAvailability>(provider =>
        {
            var main = provider.GetRequiredService<MainViewModel>();
            return new DiscoveredHumanSandboxTrialAvailability(() => main.Environment, main.NativeRuntime,
                sdkPackageVersion, windowsBuild, architecture, channel,
                provider.GetRequiredService<PodWinChannelCapabilities>().SupportsAgentSandboxes);
        });
        return services;
    }
}

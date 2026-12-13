using Microsoft.Extensions.DependencyInjection;
using PodWin.Presentation;

namespace PodWin.App;

internal static class HumanSandboxTrialComposition
{
    internal static IServiceCollection AddHumanSandboxTrialFactory(this IServiceCollection services)
    {
        services.AddSingleton<Func<HumanSandboxTrialViewModel>>(provider => () =>
        {
            var viewModel = provider.GetRequiredService<HumanSandboxTrialViewModel>();
            viewModel.AttachConfirmation(provider.GetRequiredService<IHumanSandboxTrialConfirmation>());
            return viewModel;
        });
        return services;
    }
}

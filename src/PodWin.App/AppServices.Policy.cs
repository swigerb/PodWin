using Microsoft.Extensions.DependencyInjection;
using PodWin.Core.Policy;
using PodWin.Presentation;

namespace PodWin.App;

internal static partial class AppServices
{
    // Registers the organization's WSL policy: one read-only registry key, read when someone asks. The Environment page
    // reads it when it opens and when the person chooses Refresh, and discovery reads it when PodWin checks for sessions.
    // Nothing watches it. A read starts no VM, uses no network and changes nothing. NativeSmoke answers from a fake key.
    internal static IServiceCollection AddPolicyServices(this IServiceCollection services)
    {
#if PODWIN_UI_SMOKE
        NativeSmokePolicy.Register(services);
#else
        services.AddSingleton<IWslPolicyRegistry, WindowsPolicyRegistry>();
#endif
        services.AddSingleton(provider => new ManagedPolicy(
            () => new WslPolicyReader(provider.GetRequiredService<IWslPolicyRegistry>()).Read()));
        return services;
    }
}

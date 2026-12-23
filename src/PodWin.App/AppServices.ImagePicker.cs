using Microsoft.Extensions.DependencyInjection;
using PodWin.Core;
using PodWin.Core.Catalog;
using PodWin.Core.Policy;
using PodWin.Core.RegistryLookup;
using PodWin.Presentation;

namespace PodWin.App;

internal static partial class AppServices
{
    // The catalog is a file of the package, read when the Pull image dialog opens.
    internal static string SafeStartersCatalogPath { get; } =
        Path.Combine(AppContext.BaseDirectory, "Assets", "Catalog", "safe-starters.json");

    // Registers what the Pull image dialog reads when it opens: the Safe starters catalog, the recent and pinned lists, the
    // policy of the person's organization and the architecture of this PC. It reads two files and one registry key. It uses
    // no network and no runtime, and NativeSmoke answers all of it from memory. The registries of the live lookups are made
    // when the dialog opens: making them sends nothing, and a request starts only after the person allowed that registry and
    // chose Search or Look up. NativeSmoke has no network code at all.
    internal static IServiceCollection AddImagePickerServices(this IServiceCollection services, ChannelStoragePaths storagePaths)
    {
#if PODWIN_UI_SMOKE
        NativeSmokeImagePicker.Register(services, SafeStartersCatalogPath);
#else
        services.AddSingleton<IImageShortListsStore>(_ => new JsonImageShortListsStore(storagePaths.SettingsDirectory));
        services.AddSingleton(provider => new ImageShortListsKeeper(provider.GetRequiredService<IImageShortListsStore>()));
        services.AddSingleton(_ => new RegistryLookups());
        services.AddSingleton(provider => new ImagePickerServices(
            provider.GetRequiredService<ImageShortListsKeeper>(),
            token => SafeStartersCatalogLoader.LoadFileAsync(SafeStartersCatalogPath, token),
            () => new WslPolicyReader(new WindowsPolicyRegistry()).Read(),
            HostArchitecture.Current(),
            () =>
            {
                var lookups = provider.GetRequiredService<RegistryLookups>();
                return new ImageRegistries(lookups.Mcr, lookups.DockerHub, lookups.Quay);
            }));
#endif
        return services;
    }
}

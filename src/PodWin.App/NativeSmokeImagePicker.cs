using Microsoft.Extensions.DependencyInjection;
using PodWin.Core;
using PodWin.Core.Catalog;
using PodWin.Core.Policy;
using PodWin.Presentation;

namespace PodWin.App;

// What the Pull image dialog reads in the NativeSmoke build. The lists live in memory and are never written to disk, the
// policy comes from a fake registry, the registries of the live lookups answer from memory, and the catalog is the file of
// the package, read for real so that the shipped catalog is what the harness sees. Nothing here uses the network or the runtime.
internal static class NativeSmokeImagePicker
{
    // Selects the -ImagePicker scenario: the file of the lists starts damaged, Quay.io is blocked by policy and this PC is
    // ARM64. Without it the dialog sees what -ImagePull needs: healthy empty lists, no policy and the real architecture.
    internal const string ScenarioArgument = "--native-smoke-image-picker";

    internal static IServiceCollection Register(
        IServiceCollection services, string catalogPath, IReadOnlyCollection<string>? arguments = null)
    {
        var scenario = (arguments ?? Environment.GetCommandLineArgs()).Contains(ScenarioArgument, StringComparer.Ordinal);
        services.AddSingleton<IImageShortListsStore>(_ => new NativeSmokeImageListsStore(startDamaged: scenario));
        services.AddSingleton(provider => new ImageShortListsKeeper(provider.GetRequiredService<IImageShortListsStore>()));
        services.AddSingleton(provider => new ImagePickerServices(
            provider.GetRequiredService<ImageShortListsKeeper>(),
            token => SafeStartersCatalogLoader.LoadFileAsync(catalogPath, token),
            () => new WslPolicyReader(new NativeSmokePolicyRegistry(scenario)).Read(),
            scenario ? RuntimeArchitecture.Arm64 : HostArchitecture.Current(),
            () => NativeSmokeRegistries.Create(entry => NativeSmokeRuntime.Instance.RecordLookup(entry))));
        return services;
    }
}

// The file of the lists, in memory. A damaged file stays as it is until the person starts a new list, as the real one does.
internal sealed class NativeSmokeImageListsStore(bool startDamaged) : IImageShortListsStore
{
    private readonly Lock gate = new();
    private ImageShortLists lists = ImageShortLists.Empty;
    private bool damaged = startDamaged;

    public Task<ImageShortListsLoadResult> LoadAsync(CancellationToken cancellationToken)
    {
        lock (gate)
        {
            return Task.FromResult(damaged
                ? new ImageShortListsLoadResult(ImageShortLists.Empty, ImageShortListsLoadNotice.Damaged, CanSave: false)
                : new ImageShortListsLoadResult(lists));
        }
    }

    public Task SaveAsync(ImageShortLists value, CancellationToken cancellationToken)
    {
        lock (gate)
        {
            if (damaged)
                throw new IOException("The image lists file is not writable until a new list is started.");
            lists = value;
        }
        return Task.CompletedTask;
    }

    public Task StartNewListAsync(CancellationToken cancellationToken)
    {
        lock (gate)
        {
            damaged = false;
            lists = ImageShortLists.Empty;
        }
        return Task.CompletedTask;
    }
}

// The policy key, as a person's organization would leave it: an allowlist. Outside the scenario no key exists, so nothing is blocked.
// The smoke runtime pulls one image, which lives at example.invalid, so the list lets that host through as well.
internal sealed class NativeSmokePolicyRegistry(bool scenario) : IWslPolicyRegistry
{
    public IReadOnlyList<PolicyRegistryValue>? ReadKey(string subKey) =>
        scenario && subKey == WslPolicyReader.RegistryAllowlistKeyName
            ?
            [
                new("AllowedRegistry1", PolicyValueKind.Text, Text: "mcr.microsoft.com"),
                new("AllowedRegistry2", PolicyValueKind.Text, Text: "docker.io"),
                new("AllowedRegistry3", PolicyValueKind.Text, Text: "example.invalid")
            ]
            : null;
}

using PodWin.Core;
using PodWin.Core.Catalog;
using PodWin.Core.Policy;

namespace PodWin.Presentation;

/// <summary>
/// What the Pull image dialog reads when it opens: the Safe starters catalog, the recent and pinned lists, the policy of the
/// person's organization and the architecture of this PC. The app and the NativeSmoke build each give it their own, so the
/// dialog never knows where they come from.
/// </summary>
/// <param name="Registries">
/// Makes the registries of the live lookups when the dialog opens, or is null where there are none. Making them sends no
/// request: a request starts only when the person searches or looks up and has allowed that registry.
/// </param>
public sealed record ImagePickerServices(
    ImageShortListsKeeper Lists,
    Func<CancellationToken, Task<CatalogLoadResult>> LoadCatalog,
    Func<WslPolicySnapshot> ReadPolicy,
    RuntimeArchitecture Host,
    Func<ImageRegistries>? Registries = null);

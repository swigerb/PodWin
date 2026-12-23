using PodWin.Core;
using PodWin.Core.Catalog;
using PodWin.Core.Policy;

namespace PodWin.Presentation;

/// <summary>
/// What the Pull image dialog reads when it opens: the Safe starters catalog, the recent and pinned lists, the policy of the
/// person's organization and the architecture of this PC. The app and the NativeSmoke build each give it their own, so the
/// dialog never knows where they come from.
/// </summary>
public sealed record ImagePickerServices(
    ImageShortListsKeeper Lists,
    Func<CancellationToken, Task<CatalogLoadResult>> LoadCatalog,
    Func<WslPolicySnapshot> ReadPolicy,
    RuntimeArchitecture Host);

using PodWin.Core;
using PodWin.Core.Catalog;

namespace PodWin.Presentation;

/// <summary>
/// What the Run form reads from this PC and uses to do its work. Everything is optional: a form without a port reader doesn't
/// flag a port in use, without a folder checker no folder is shared, without a volume list no volume is, and without a catalog
/// it has no presets.
/// </summary>
public sealed record RunFormServices
{
    public static RunFormServices None { get; } = new();

    public IHostPortReader? Ports { get; init; }
    public IRunFolderChecker? Folders { get; init; }

    /// <summary>The names in the current volume list, or null when the list is not current.</summary>
    public Func<IReadOnlyList<string>?>? CurrentVolumeNames { get; init; }

    /// <summary>The names of the session's containers, running and stopped, or null when the list is not current.</summary>
    public Func<IReadOnlyCollection<string>?>? CurrentContainerNames { get; init; }

    public IRunFolderPicker? FolderPicker { get; init; }
    public RunPresetCatalog? Presets { get; init; }

    /// <summary>Reads the Safe starters catalog of the package, or gives null when it can't be used.</summary>
    public Func<CancellationToken, Task<SafeStartersCatalog?>>? LoadStarters { get; init; }
}

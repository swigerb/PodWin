namespace PodWin.Presentation;

/// <summary>Lets the person pick a Windows folder for a mount. The picker only returns a path. The form checks it.</summary>
public interface IRunFolderPicker
{
    /// <summary>The picked folder, or null when the person canceled.</summary>
    Task<string?> PickAsync(CancellationToken cancellationToken);
}

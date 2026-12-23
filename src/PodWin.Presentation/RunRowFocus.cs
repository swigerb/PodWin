namespace PodWin.Presentation;

/// <summary>
/// Where the keyboard goes when a row of the Run form is added or removed. It goes to a row's first input and never to its
/// Remove button: a screen reader would read "Remove additional port 1" after Add a port, and one more press of Space after
/// a removal would remove the next row as well.
/// </summary>
public static class RunRowFocus
{
    /// <summary>The names of the first input of each kind of row, as the data templates of the Run form name them.</summary>
    public const string PortInput = "RowHostPortBox";
    public const string EnvironmentInput = "VariableNameBox";
    public const string FolderInput = "MountFolderBox";
    public const string VolumeInput = "MountVolumeBox";

    /// <summary>The name of the first input of a row, or null for something that is not a row of the form.</summary>
    public static string? FirstInput(object? row) => row switch
    {
        RunPortRow => PortInput,
        RunEnvironmentRow => EnvironmentInput,
        RunMountRow mount => mount.IsFolder ? FolderInput : VolumeInput,
        _ => null
    };

    /// <summary>
    /// The row that takes the focus after the row at <paramref name="removedIndex"/> was removed, counting from 0 in the list
    /// as it was. <paramref name="remaining"/> is how many rows are left. The row that took the place of the removed one comes
    /// first, then the row before it when the last row was removed. Null means that no row is left, so the button that adds
    /// a row of that group takes the focus.
    /// </summary>
    public static int? RowAfterRemoval(int removedIndex, int remaining)
    {
        if (remaining <= 0 || removedIndex < 0)
            return null;
        return removedIndex < remaining ? removedIndex : remaining - 1;
    }
}

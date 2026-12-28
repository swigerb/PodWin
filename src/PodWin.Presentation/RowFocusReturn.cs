namespace PodWin.Presentation;

/// <summary>Where the focus is while a list settles after a refresh.</summary>
public enum RowFocusPlace
{
    /// <summary>In the row that had it before the refresh.</summary>
    OnRow,

    /// <summary>On the list itself or where FocusRestorer.IsParkedByWinUI finds it: WinUI put it there when a row or a dialog went.</summary>
    Parked,

    /// <summary>On anything else, so the person or a screen reader put it there.</summary>
    Elsewhere
}

public enum RowFocusStep
{
    Wait,
    Focus,
    Stop
}

/// <summary>
/// Gives the focus back to the row that had it before a refresh. A read empties the list and asks in a dialog, so the row
/// loses the focus. WinUI can also move the focus after the rows are back, when the dialog has gone. So the row is looked at
/// for a moment and not only once. Whatever the person chooses in that time ends it.
/// </summary>
public static class RowFocusReturn
{
    public const int SettleMilliseconds = 1500;

    public static RowFocusStep Next(
        bool personMovedOn, bool dialogIsOpen, bool rowIsListed, RowFocusPlace place, long elapsedMilliseconds) =>
        personMovedOn || dialogIsOpen || !rowIsListed || place == RowFocusPlace.Elsewhere ||
        elapsedMilliseconds >= SettleMilliseconds
            ? RowFocusStep.Stop
            : place == RowFocusPlace.Parked ? RowFocusStep.Focus : RowFocusStep.Wait;
}

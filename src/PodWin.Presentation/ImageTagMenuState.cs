namespace PodWin.Presentation;

/// <summary>
/// What the menu entry <b>Add local tag…</b> of an image row does. A table decides whether the entry exists for people, and the
/// connection decides whether it can finish: only the running PodWin session has an owner of the SDK route, so for any other
/// connection the entry is off, and says why, instead of an action that could not finish.
/// </summary>
/// <param name="Visible">False while no PC has a row in the table of tagging: the entry is not in the menu.</param>
/// <param name="Enabled">True when choosing the entry opens the dialog.</param>
/// <param name="Reason">Why the entry is off, for its tooltip and its help text. Null when it is on, hidden, or has no reason to give.</param>
public readonly record struct ImageTagMenuState(bool Visible, bool Enabled, string? Reason)
{
    /// <param name="tableHasRow">The PC has a row in <c>ImageTagQualification</c>.</param>
    /// <param name="identityUsable">The row of the list names one exact image.</param>
    /// <param name="unavailableReason">Why the connection has no owner of the SDK route, or null when it has one.</param>
    public static ImageTagMenuState For(bool tableHasRow, bool identityUsable, string? unavailableReason) =>
        tableHasRow
            ? new(Visible: true, Enabled: identityUsable && unavailableReason is null,
                Reason: identityUsable ? unavailableReason : null)
            : new(Visible: false, Enabled: false, Reason: null);
}

namespace PodWin.Presentation;

/// <summary>
/// Where a dialog's first focus goes when the person starts in a control other than the first one, as Pull image does: the filter
/// box, not From. A dialog gives its first focus to its first control when its content is first laid out, and its own code runs
/// a moment before or a moment after that, so it can't count on either order. The dialog asks here, before the focus has moved to
/// its first control, whether the move is its own first focus, which it hands on to the control the person starts in. The first
/// control then does not have the focus, and a screen reader does not say it first. Every other move is the person's, or an
/// assistive technology's, and stays: a key or a click, the focus that the first control takes back when its list closes, and
/// every move after the first. A dialog that opens without a control to start in hands nothing on at all, not even later.
/// </summary>
public sealed class DialogFirstFocus
{
    private bool done;

    /// <summary>
    /// The dialog has opened. When it has no control to start in, because no session runs yet and the first control is hidden, its first
    /// focus is not coming, so there is nothing to hand on. A move of the focus to the first control after the session starts, by UI
    /// Automation or a screen reader, then asks for that control and keeps it.
    /// </summary>
    public void Opened(bool hasControlToStartIn)
    {
        if (!hasControlToStartIn)
            done = true;
    }

    /// <summary>A key was pressed in the dialog, so what has the focus now is the person's choice.</summary>
    public void Settle() => done = true;

    /// <summary>
    /// Whether this move of the focus to the first control is the dialog's own first focus, to be handed on. It is, once, when nobody
    /// asked for it (<paramref name="isProgrammatic"/>) and it does not come from inside the first control itself
    /// (<paramref name="fromInsideFirstControl"/>), which takes the focus back from its own list.
    /// </summary>
    public bool TakeHandOn(bool isProgrammatic, bool fromInsideFirstControl)
    {
        if (done || !isProgrammatic || fromInsideFirstControl)
            return false;
        done = true;
        return true;
    }
}

namespace PodWin.Presentation;

/// <summary>What a view brings into view after code has moved the focus.</summary>
public enum RevealTarget
{
    /// <summary>The control that has the focus, alone.</summary>
    FocusedControl,

    /// <summary>The region around the control, which holds the state line or the note that says why.</summary>
    Region
}

/// <summary>
/// WinUI does not scroll a dialog to a focus that code sets. A person who presses Stop would hear that the focus moved and
/// find another part of the dialog on screen, with neither the focused button nor the state "Log following stopped". So the
/// view asks for it. The control that has the focus always comes into view. The region around it, which holds the state
/// line or the note that says why, comes with it when the whole region fits in the viewport. A region that is taller than
/// the viewport is aligned by its top, and that can push the control out of view again, so then the control wins.
/// </summary>
public static class FocusReveal
{
    /// <param name="regionHeight">The height of the region that holds the control and its state line or note.</param>
    /// <param name="viewportHeight">The height that the scrolled part of the dialog shows. Not a number until it is laid out.</param>
    public static RevealTarget Choose(double regionHeight, double viewportHeight) =>
        regionHeight > 0 && viewportHeight > 0 && regionHeight <= viewportHeight
            ? RevealTarget.Region
            : RevealTarget.FocusedControl;
}

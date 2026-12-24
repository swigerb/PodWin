using PodWin.Core.ContainerCopy;

namespace PodWin.Presentation;

/// <summary>The three buttons of the question about a name that is taken.</summary>
public enum ContainerCopyClashButton
{
    /// <summary>Keep both.</summary>
    Primary,

    /// <summary>Replace, when it is offered.</summary>
    Secondary,

    /// <summary>Cancel copy, and everything that closes the dialog without a button: Esc and a dialog that could not be shown.</summary>
    Close
}

/// <summary>
/// What the question about a name that is taken offers and what each way of ending it means. Keep both is the default
/// and loses nothing. Replace is offered only when the copy says that it is allowed. Everything else is Cancel, so a
/// dialog that is closed in any other way saves nothing.
/// </summary>
public static class ContainerCopyClashQuestion
{
    /// <summary>The button that Enter presses.</summary>
    public const ContainerCopyClashButton DefaultButton = ContainerCopyClashButton.Primary;

    /// <summary>True when the second button, Replace, is shown. It is never shown for a folder or a link.</summary>
    public static bool OffersReplace(ContainerCopyClash clash)
    {
        ArgumentNullException.ThrowIfNull(clash);
        return clash.CanReplace;
    }

    /// <summary>The answer for the way the dialog ended. A dialog that could not be shown is <see langword="null"/>.</summary>
    public static ContainerCopyClashChoice Answer(ContainerCopyClashButton? pressed, ContainerCopyClash clash)
    {
        ArgumentNullException.ThrowIfNull(clash);
        return pressed switch
        {
            ContainerCopyClashButton.Primary => ContainerCopyClashChoice.KeepBoth,
            ContainerCopyClashButton.Secondary when clash.CanReplace => ContainerCopyClashChoice.Replace,
            _ => ContainerCopyClashChoice.Cancel
        };
    }
}

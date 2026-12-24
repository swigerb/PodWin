namespace PodWin.Presentation;

public enum SandboxDestinationChangeKind
{
    /// <summary>The confirmation for a host that was typed has ended: the host was added, or the person said no, or it was not saved.</summary>
    HostAdded,

    /// <summary>A host was removed with its button, or the removal was not saved.</summary>
    HostRemoved,

    /// <summary>A preset, Deny All or the saved typed list was chosen, and the question about it has ended.</summary>
    PresetChosen,

    /// <summary>The notice that a preset's list changed was reviewed, and the question about it has ended.</summary>
    UpdateReviewed
}

/// <summary>
/// A change that the person asked for in Settings has ended, so the page can show where it landed. Key is the host that was
/// added or removed, or the key of the preset row that was chosen or reviewed. Committed is false when the person canceled or the
/// change was not saved: nothing is shown for it, but the page still gives the keyboard focus back, because the dialog of a
/// choice took it, and the buttons were off while the question was open and while the list was saved.
/// </summary>
/// <param name="FocusEntry">
/// After a removal, the host whose Remove button takes the keyboard focus: the host that took the place of the removed one, else
/// the one before it, and the removed host itself when nothing was removed, because its button is still there. Null when no
/// host is left, and the focus goes to the box for a new host.
/// </param>
public sealed record SandboxDestinationChange(
    SandboxDestinationChangeKind Kind, string Key, bool Committed, string? FocusEntry = null);

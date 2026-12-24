namespace PodWin.Presentation;

public enum SandboxDestinationChangeKind
{
    /// <summary>A host was added by hand and saved.</summary>
    HostAdded,

    /// <summary>A preset, Deny All or the saved typed list was chosen, and the question about it has ended.</summary>
    PresetChosen,

    /// <summary>The notice that a preset's list changed was reviewed, and the question about it has ended.</summary>
    UpdateReviewed
}

/// <summary>
/// A change that the person asked for in Settings has ended, so the page can show where it landed. Key is the host that was
/// added, or the key of the preset row that was chosen or reviewed. Committed is false when the person canceled or the change
/// was not saved: nothing is shown for it, but the page still gives the keyboard focus back, because the dialog of a choice
/// took it and the buttons were off while the question was open.
/// </summary>
public sealed record SandboxDestinationChange(SandboxDestinationChangeKind Kind, string Key, bool Committed);

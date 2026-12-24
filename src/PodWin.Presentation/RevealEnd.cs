namespace PodWin.Presentation;

/// <summary>Why the looks of a reveal ended.</summary>
public enum RevealEnd
{
    /// <summary>They have not ended: they run, or no reveal began.</summary>
    None,

    /// <summary>The message is whole in view and the layout stayed as it was for two looks in a row.</summary>
    Settled,

    /// <summary>The most looks were made, or the limit while a scroll was still needed.</summary>
    Exhausted,

    /// <summary>The view moved away from the message and the field when nothing explains it.</summary>
    ForeignScroll,

    /// <summary>The message went, or the focus left its field, or the form left the window.</summary>
    NotWanted,

    /// <summary>A person pressed a key that moves the focus or the view, clicked, or turned the wheel.</summary>
    Input,

    /// <summary>The dialog closed, or its form left the tree.</summary>
    Closed,

    /// <summary>A newer reveal began.</summary>
    Replaced
}

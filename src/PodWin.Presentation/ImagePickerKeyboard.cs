namespace PodWin.Presentation;

/// <summary>The keys that the Pull image dialog gives a meaning of its own. Every other key is left to the control that has it.</summary>
public enum ImagePickerKey
{
    Other,
    Enter,
    Space,
    Escape,
    Left,
    Up,
    Right,
    Down,
    Home,
    End
}

/// <summary>The parts of the dialog that take a key before the dialog's own buttons see it.</summary>
public enum ImagePickerKeyTarget
{
    StarterFilter,
    StarterRow,
    LiveQuery,
    RepositoryRow,
    TagRow,
    TagFilter,
    ExactTag,
    /// <summary>Any button of the dialog, in a row, in the panels or at the bottom. A key presses it, once.</summary>
    Button,
    /// <summary>Whatever else has the focus in the dialog. A key that means the same wherever the focus is belongs to it.</summary>
    Dialog
}

/// <summary>What the dialog does with a key. Anything but None takes the key, so it never reaches the dialog's default button.</summary>
public enum ImagePickerKeyAction
{
    None,
    /// <summary>The key is taken and nothing else happens.</summary>
    Swallow,
    ChooseRow,
    OpenRepository,
    Search,
    ApplyTagFilter,
    LookUpTag,
    CancelLookup,
    FocusFirstRow
}

/// <summary>
/// What a key does in the Pull image dialog, as small decisions that the window only carries out. Enter on a row or in a field
/// does the one thing that its button does, and it never starts the review: the person chooses Review pull… for that. While a
/// lookup runs, the first Escape stops it, wherever the focus is in the dialog, and the next Escape closes the dialog. A key that
/// is held down does its one thing on the first press: a repeat is taken and does nothing, so holding Enter never sends a request
/// for every repeat, and holding Escape never goes on to close the dialog that its first press left open.
/// </summary>
public static class ImagePickerKeyboard
{
    // Windows reports these virtual-key codes, and the dialog passes them on as they are.
    private const int enterCode = 0x0D;
    private const int escapeCode = 0x1B;
    private const int spaceCode = 0x20;
    private const int endCode = 0x23;
    private const int homeCode = 0x24;
    private const int leftCode = 0x25;
    private const int upCode = 0x26;
    private const int rightCode = 0x27;
    private const int downCode = 0x28;

    public static ImagePickerKey KeyOf(int virtualKeyCode) => virtualKeyCode switch
    {
        enterCode => ImagePickerKey.Enter,
        escapeCode => ImagePickerKey.Escape,
        spaceCode => ImagePickerKey.Space,
        endCode => ImagePickerKey.End,
        homeCode => ImagePickerKey.Home,
        leftCode => ImagePickerKey.Left,
        upCode => ImagePickerKey.Up,
        rightCode => ImagePickerKey.Right,
        downCode => ImagePickerKey.Down,
        _ => ImagePickerKey.Other
    };

    /// <param name="lookupRuns">A lookup is waiting for its answer.</param>
    /// <param name="hasRows">The list below the field has a row to move to.</param>
    /// <param name="isRepeat">The key was already down: the person holds it, and Windows repeats it.</param>
    /// <param name="dropDownOpen">A drop-down list is open. It takes the first Escape before anything else does.</param>
    public static ImagePickerKeyAction Decide(
        ImagePickerKeyTarget target, ImagePickerKey key, bool lookupRuns = false, bool hasRows = false,
        bool isRepeat = false, bool dropDownOpen = false)
    {
        // Escape means the same wherever the focus is. The first press stops a lookup that runs. With nothing to stop it is left to
        // the dialog, which closes. A repeat is taken: it must not close the dialog that the first press just left open.
        if (key == ImagePickerKey.Escape)
            return isRepeat ? ImagePickerKeyAction.Swallow
                : lookupRuns && !dropDownOpen ? ImagePickerKeyAction.CancelLookup
                : ImagePickerKeyAction.None;
        if (isRepeat && IsForTheFirstPressOnly(target, key))
            return ImagePickerKeyAction.Swallow;
        return (target, key) switch
        {
            // The filter chooses nothing, and Enter must not reach the dialog's default button.
            (ImagePickerKeyTarget.StarterFilter, ImagePickerKey.Enter) => ImagePickerKeyAction.Swallow,
            (ImagePickerKeyTarget.StarterFilter, ImagePickerKey.Down) when hasRows => ImagePickerKeyAction.FocusFirstRow,
            (ImagePickerKeyTarget.StarterRow, ImagePickerKey.Enter) => ImagePickerKeyAction.ChooseRow,
            (ImagePickerKeyTarget.TagRow, ImagePickerKey.Enter) => ImagePickerKeyAction.ChooseRow,
            (ImagePickerKeyTarget.RepositoryRow, ImagePickerKey.Enter) => ImagePickerKeyAction.OpenRepository,
            (ImagePickerKeyTarget.LiveQuery, ImagePickerKey.Enter) => ImagePickerKeyAction.Search,
            (ImagePickerKeyTarget.LiveQuery, ImagePickerKey.Down) when hasRows => ImagePickerKeyAction.FocusFirstRow,
            (ImagePickerKeyTarget.TagFilter, ImagePickerKey.Enter) => ImagePickerKeyAction.ApplyTagFilter,
            (ImagePickerKeyTarget.ExactTag, ImagePickerKey.Enter) => ImagePickerKeyAction.LookUpTag,
            _ => ImagePickerKeyAction.None
        };
    }

    // A key that is held down repeats, and a repeat is not another press. Enter does its one thing at the first press, so a repeat
    // is taken and does nothing: it must not send another request. Space presses a button or a row the same way. In a field it is
    // a character, and a held character is typed again, so a field keeps it. Arrow keys repeat on purpose: they walk through the
    // pills and the rows.
    private static bool IsForTheFirstPressOnly(ImagePickerKeyTarget target, ImagePickerKey key) => key switch
    {
        ImagePickerKey.Enter => true,
        ImagePickerKey.Space => target is ImagePickerKeyTarget.Button or ImagePickerKeyTarget.StarterRow
            or ImagePickerKeyTarget.RepositoryRow or ImagePickerKeyTarget.TagRow,
        _ => false
    };

    /// <summary>
    /// The pill that a key moves to in the group of category pills, or null when the key is not one for the group. The arrow keys
    /// go to the next or the previous pill, Home and End to the first and the last. The group does not wrap: at an end the key
    /// is still taken, and the pill stays.
    /// </summary>
    public static int? MovePill(ImagePickerKey key, int current, int count)
    {
        if (count <= 0 || current < 0 || current >= count)
            return null;
        int? target = key switch
        {
            ImagePickerKey.Left or ImagePickerKey.Up => current - 1,
            ImagePickerKey.Right or ImagePickerKey.Down => current + 1,
            ImagePickerKey.Home => 0,
            ImagePickerKey.End => count - 1,
            _ => null
        };
        return target is { } next ? Math.Clamp(next, 0, count - 1) : null;
    }
}

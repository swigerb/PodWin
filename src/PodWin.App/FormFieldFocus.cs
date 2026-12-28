using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace PodWin.App;

/// <summary>
/// What the link beside Review does in a form: it puts the focus in the field that needs attention and brings the field and
/// its message into view. Only the link does this, so the focus never moves while a person types.
/// </summary>
internal static class FormFieldFocus
{
    /// <summary>
    /// WinUI scrolls to the field that takes the focus, and by default it glides there. A glide from far away still runs when
    /// the reveal has shown the message, and carries it out of view again. So these fields come into view at once.
    /// </summary>
    public static void ScrollAtOnce((Control Field, TextBlock Message)[] fieldMessages)
    {
        foreach (var (field, _) in fieldMessages)
            field.BringIntoViewRequested += (_, args) => args.AnimationDesired = false;
    }

    public static void GoTo(
        ContentDialog dialog, Control link, Control field, ScrollReveal reveal, (Control Field, TextBlock Message)[] fieldMessages)
    {
        // A person who used the keyboard sees where the focus went, as after Tab.
        var state = link.FocusState == FocusState.Keyboard ? FocusState.Keyboard : FocusState.Programmatic;
        // A field in a group that has just opened has no layout yet, and can't take the focus before it has one.
        dialog.UpdateLayout();
        // The number box takes no focus itself. Its text box does.
        if (!field.Focus(state) && FocusManager.FindFirstFocusableElement(field) is Control part)
            part.Focus(state);
        reveal.Show(() => ScrollReveal.FocusedFieldMessage(dialog.XamlRoot, fieldMessages));
    }
}

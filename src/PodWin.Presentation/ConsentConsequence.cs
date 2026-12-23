namespace PodWin.Presentation;

/// <summary>The buttons of a consent dialog. WinUI names the parts of a content dialog after them.</summary>
public enum ConsentButtonRole { Primary, Secondary, Close }

/// <summary>
/// Where the one-line tag of an action shows in a consent dialog, decided without WinUI so that tests can hold it. The
/// dialog code only follows these answers: it shows the line, describes the dialog, and describes each button that it finds.
/// </summary>
public static class ConsentConsequence
{
    /// <summary>
    /// Whether the dialog shows the tag line above its fields. Create and Execute have no tag, so their dialogs keep no
    /// empty line for it.
    /// </summary>
    public static bool ShowsLine(ConsentContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        return content.Consequence.Length > 0;
    }

    /// <summary>The description of the dialog itself, so that what the action does is read with its title.</summary>
    public static string DialogDescription(ConsentContent content) => ShowsLine(content) ? content.Consequence : "";

    /// <summary>
    /// The description of one button. The tag is read with the button that takes the action, as it is read with the button
    /// of the same action on a page. Cancel never carries it, because Cancel doesn't take the action.
    /// </summary>
    public static string ButtonDescription(ConsentContent content, ConsentButtonRole role) =>
        ShowsLine(content) && role == ConsentButtonRole.Primary ? content.Consequence : "";

    /// <summary>The role of a button by the name that WinUI gives its template part. Any other button has none.</summary>
    public static ConsentButtonRole? RoleOf(string? templatePartName) => templatePartName switch
    {
        "PrimaryButton" => ConsentButtonRole.Primary,
        "SecondaryButton" => ConsentButtonRole.Secondary,
        "CloseButton" => ConsentButtonRole.Close,
        _ => null
    };
}

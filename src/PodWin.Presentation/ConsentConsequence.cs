namespace PodWin.Presentation;

/// <summary>
/// Where the one-line tag of an action shows in a consent dialog, decided without WinUI so that tests can hold it. The
/// dialog code only follows these answers: it shows the line, describes the dialog, and describes its primary button
/// whenever the button may be a new one.
/// </summary>
public static class ConsentConsequence
{
    /// <summary>The name that WinUI gives the primary button of a content dialog, a part of its template.</summary>
    public const string PrimaryButton = "PrimaryButton";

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
    /// Makes the primary button carry the tag, as the button of the same action carries it on a page. Cancel carries
    /// nothing, because it doesn't take the action. WinUI creates the buttons when it applies the template, and a button may
    /// be created late or created again, so the dialog calls this whenever the button may be a new one. It asks for the
    /// button each time, writes only when the description differs, and returns whether it wrote.
    /// </summary>
    public static bool DescribePrimaryButton<TButton>(
        ConsentContent content, Func<string, TButton?> findButton, Func<TButton, string> read, Action<TButton, string> write)
        where TButton : class
    {
        ArgumentNullException.ThrowIfNull(findButton);
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(write);
        if (!ShowsLine(content) || findButton(PrimaryButton) is not { } button ||
            string.Equals(read(button), content.Consequence, StringComparison.Ordinal))
            return false;
        write(button, content.Consequence);
        return true;
    }
}

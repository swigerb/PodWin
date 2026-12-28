using System.Globalization;

namespace PodWin.Presentation;

/// <summary>A field of the Create network, Create volume or Connect container form that the reason beside Review can lead to.</summary>
public enum FormField
{
    None,
    Name,
    Subnet,
    Gateway,
    Options,
    Size,
    Alias
}

/// <summary>One field of a form in form order: its name, what is wrong with it, and whether that is shown beside it.</summary>
public readonly record struct FormFieldState(FormField Field, string Label, string Message, bool ShownBeside);

/// <summary>
/// Why Review is off, in one short line, and the field that the line leads to. A reason is said once: when it is shown
/// beside its field, this line only names the field. A field that is still untouched shows nothing beside it, so then the
/// line is the reason itself.
/// </summary>
/// <param name="Text">The line beside Review. Empty while Review is on.</param>
/// <param name="Field">The field that the link goes to, or <see cref="FormField.None"/> for a reason about no single field.</param>
/// <param name="LinkName">The accessible name of that link, which names the field. Empty without a link.</param>
public sealed record FormReviewHint(string Text, FormField Field = FormField.None, string LinkName = "")
{
    public bool HasLink => Field != FormField.None;

    public static FormReviewHint Clear { get; } = new("");

    /// <summary>The reason about the whole form when there is one, and else the first field in form order that has one.</summary>
    public static FormReviewHint For(IUiStrings strings, string general, params ReadOnlySpan<FormFieldState> fields)
    {
        ArgumentNullException.ThrowIfNull(strings);
        if (!string.IsNullOrEmpty(general))
            return new(general);
        foreach (var field in fields)
            if (field.Message.Length > 0)
                return new(
                    field.ShownBeside
                        ? string.Format(CultureInfo.CurrentCulture, strings.GetString("FormReviewHintField"), field.Label)
                        : field.Message,
                    field.Field,
                    string.Format(CultureInfo.CurrentCulture, strings.GetString("FormReviewLinkName"), field.Label));
        return Clear;
    }
}

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PodWin.Presentation;

namespace PodWin.App;

internal static class ConsentLayout
{
    /// <param name="beforeExplanation">A control that belongs between the facts and the explanation, such as a choice.</param>
    public static FrameworkElement Build(ConsentContent content, UIElement? beforeExplanation = null) =>
        new ConsentLayoutView(content, beforeExplanation);

    /// <summary>The consent view with controls above it, below it, or both. See <see cref="ConsentPanel" />.</summary>
    public static ConsentPanel Around(
        ConsentContent content, FrameworkElement? above = null, params FrameworkElement[] below) =>
        new(content, above, below);
}

/// <summary>
/// A content dialog never scrolls its content. The consent view scrolls itself, and only when its parent gives it a height
/// that ends. A vertical StackPanel gives each child as much height as it asks for, so at large text the dialog cut off the
/// command, the limits and the explanation, and nothing could scroll to them. This grid gives each control the height that it
/// needs and the view the rest, so the view is the part that scrolls.
/// </summary>
internal sealed class ConsentPanel : Grid
{
    private readonly int viewIndex;
    private readonly int viewRow;

    public ConsentPanel(ConsentContent content, FrameworkElement? above, IReadOnlyList<FrameworkElement> below)
    {
        RowSpacing = 12;
        if (above is not null)
            Add(above, GridLength.Auto);
        viewRow = RowDefinitions.Count;
        viewIndex = Children.Count;
        Add(ConsentLayout.Build(content), new GridLength(1, GridUnitType.Star));
        foreach (var control in below)
            Add(control, GridLength.Auto);
    }

    /// <summary>The new view takes the place of the old one, in the same row and at the same place in the Tab order.</summary>
    public void Show(ConsentContent content)
    {
        var view = ConsentLayout.Build(content);
        SetRow(view, viewRow);
        Children[viewIndex] = view;
    }

    private void Add(FrameworkElement element, GridLength height)
    {
        RowDefinitions.Add(new RowDefinition { Height = height });
        SetRow(element, RowDefinitions.Count - 1);
        Children.Add(element);
    }
}

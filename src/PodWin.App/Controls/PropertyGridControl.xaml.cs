using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using PodWin.Presentation;

namespace PodWin.App.Controls;

public sealed partial class PropertyGridControl : UserControl
{
    public static readonly DependencyProperty ItemsSourceProperty = DependencyProperty.Register(
        nameof(ItemsSource),
        typeof(IReadOnlyList<PropertyRow>),
        typeof(PropertyGridControl),
        new PropertyMetadata(
            Array.Empty<PropertyRow>(),
            (d, args) => ((PropertyGridControl)d).PropertyRows.ItemsSource =
                (IReadOnlyList<PropertyRow>)args.NewValue));

    public static readonly DependencyProperty AutomationIdPrefixProperty = DependencyProperty.Register(
        nameof(AutomationIdPrefix),
        typeof(string),
        typeof(PropertyGridControl),
        new PropertyMetadata(""));

    public static readonly DependencyProperty CopyAutomationIdPrefixProperty = DependencyProperty.Register(
        nameof(CopyAutomationIdPrefix),
        typeof(string),
        typeof(PropertyGridControl),
        new PropertyMetadata(""));

    public static readonly DependencyProperty CollapseLongValuesProperty = DependencyProperty.Register(
        nameof(CollapseLongValues),
        typeof(bool),
        typeof(PropertyGridControl),
        new PropertyMetadata(false));

    public PropertyGridControl()
    {
        InitializeComponent();
    }

    public event EventHandler<PropertyRow>? CopyRequested;

    public IReadOnlyList<PropertyRow> ItemsSource
    {
        get => (IReadOnlyList<PropertyRow>)GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public string AutomationIdPrefix
    {
        get => (string)GetValue(AutomationIdPrefixProperty);
        set => SetValue(AutomationIdPrefixProperty, value);
    }

    public string CopyAutomationIdPrefix
    {
        get => (string)GetValue(CopyAutomationIdPrefixProperty);
        set => SetValue(CopyAutomationIdPrefixProperty, value);
    }

    public bool CollapseLongValues
    {
        get => (bool)GetValue(CollapseLongValuesProperty);
        set => SetValue(CollapseLongValuesProperty, value);
    }

    private void PropertyRows_ElementPrepared(
        ItemsRepeater sender,
        ItemsRepeaterElementPreparedEventArgs args)
    {
        if (args.Index < 0 || args.Index >= ItemsSource.Count ||
            args.Element is not FrameworkElement root)
            return;

        // The line goes between rows, so the last one has none and no room for it. A recycled row is prepared again with its new
        // index, so the style is set in both directions.
        root.Style = (Style)Resources[args.Index == ItemsSource.Count - 1
            ? "PropertyGridLastRowStyle"
            : "PropertyGridRowStyle"];

        var row = ItemsSource[args.Index];
        if (root.FindName("PropertyLabel") is not TextBlock label ||
            root.FindName("PropertyValue") is not TextBlock value ||
            root.FindName("PropertyCopy") is not Button copy ||
            root.FindName("LongPropertyValueExpander") is not Expander expander ||
            root.FindName("LongPropertyValuePreview") is not TextBlock preview ||
            root.FindName("LongPropertyValue") is not TextBlock longValue ||
            root.FindName("LongPropertyCopy") is not Button longCopy)
            return;

        value.Style = (Style)Resources[row.IsMonospace
            ? "PropertyGridMonospaceValueStyle"
            : "PropertyGridValueStyle"];
        ApplyGlyph(root, row);
        AutomationProperties.SetName(value, row.Value);
        AutomationProperties.SetLabeledBy(value, label);
        AutomationProperties.SetAutomationId(label, AutomationIdPrefix + "Label_" + row.Key);
        ToolTipService.SetToolTip(value, row.ValueTooltip);
        AutomationProperties.SetAutomationId(value, AutomationIdPrefix + "Value_" + row.Key);
        AutomationProperties.SetAutomationId(copy, string.IsNullOrEmpty(CopyAutomationIdPrefix)
            ? AutomationIdPrefix + "Copy_" + row.Key
            : CopyAutomationIdPrefix + row.Key);
        AutomationProperties.SetName(copy, row.CopyName ?? "");
        ToolTipService.SetToolTip(copy, row.CopyName);
        copy.Tag = row;
        var copyVisible = !string.IsNullOrWhiteSpace(row.CopyName);
        var isLongValue = CollapseLongValues && row.Value.Length > PropertyRow.LongValueThreshold;
        copy.Visibility = copyVisible && !isLongValue
            ? Visibility.Visible
            : Visibility.Collapsed;
        expander.IsExpanded = false;
        expander.Visibility = isLongValue ? Visibility.Visible : Visibility.Collapsed;
        // The value and its state icon are one cell. A long value is shown in the expander instead.
        if (value.Parent is UIElement valueCell)
            valueCell.Visibility = isLongValue ? Visibility.Collapsed : Visibility.Visible;
        preview.Text = row.Value;
        longValue.Text = row.Value;
        AutomationProperties.SetName(longValue, row.Value);
        AutomationProperties.SetLabeledBy(longValue, label);
        AutomationProperties.SetName(expander, row.Label);
        AutomationProperties.SetAutomationId(expander, AutomationIdPrefix + "Expander_" + row.Key);
        AutomationProperties.SetAutomationId(longValue, AutomationIdPrefix + "LongValue_" + row.Key);
        AutomationProperties.SetAutomationId(longCopy, string.IsNullOrEmpty(CopyAutomationIdPrefix)
            ? AutomationIdPrefix + "LongCopy_" + row.Key
            : CopyAutomationIdPrefix + "LongCopy" + row.Key);
        AutomationProperties.SetName(longCopy, row.CopyName ?? "");
        ToolTipService.SetToolTip(longCopy, row.CopyName);
        longCopy.Tag = row;
        longCopy.Visibility = copyVisible ? Visibility.Visible : Visibility.Collapsed;
    }

    // An icon and a word say the state together. The icon is text in the icon font, so it grows with the text size as the word
    // does, and it has a column of its own that only a visible icon fills, so it can't cover the word at any text size. Rows
    // without a glyph, including recycled ones, keep the plain value.
    private static void ApplyGlyph(FrameworkElement root, PropertyRow row)
    {
        if (root.FindName("PropertyGlyphSuccess") is not TextBlock success ||
            root.FindName("PropertyGlyphCaution") is not TextBlock caution ||
            root.FindName("PropertyGlyphCritical") is not TextBlock critical)
            return;
        var shown = string.IsNullOrEmpty(row.Glyph) ? null : row.GlyphTone switch
        {
            PropertyRowTone.Success => success,
            PropertyRowTone.Caution => caution,
            PropertyRowTone.Critical => critical,
            _ => null
        };
        foreach (var icon in new[] { success, caution, critical })
            icon.Visibility = ReferenceEquals(icon, shown) ? Visibility.Visible : Visibility.Collapsed;
        if (shown is not null)
            shown.Text = row.Glyph;
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: PropertyRow row })
            CopyRequested?.Invoke(this, row);
    }

}

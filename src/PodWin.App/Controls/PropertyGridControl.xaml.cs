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

        var row = ItemsSource[args.Index];
        if (root.FindName("PropertyLabel") is not TextBlock label ||
            root.FindName("PropertyValue") is not TextBlock value ||
            root.FindName("PropertyCopy") is not Button copy ||
            root.FindName(TemplateName("longPropertyValueExpander")) is not Expander expander ||
            root.FindName(TemplateName("longPropertyValuePreview")) is not TextBlock preview ||
            root.FindName(TemplateName("longPropertyValue")) is not TextBlock longValue ||
            root.FindName(TemplateName("longPropertyCopy")) is not Button longCopy)
            return;

        value.Style = (Style)Resources[row.IsMonospace
            ? "PropertyGridMonospaceValueStyle"
            : "PropertyGridValueStyle"];
        AutomationProperties.SetName(value, row.Value);
        AutomationProperties.SetLabeledBy(value, label);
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
        value.Visibility = isLongValue ? Visibility.Collapsed : Visibility.Visible;
        preview.Text = row.Value;
        longValue.Text = row.Value;
        AutomationProperties.SetName(longValue, row.Value);
        AutomationProperties.SetLabeledBy(longValue, label);
        AutomationProperties.SetName(expander, row.Label);
        AutomationProperties.SetAutomationId(expander, AutomationIdPrefix + "expander_" + row.Key);
        AutomationProperties.SetAutomationId(longValue, AutomationIdPrefix + "longValue_" + row.Key);
        AutomationProperties.SetAutomationId(longCopy, string.IsNullOrEmpty(CopyAutomationIdPrefix)
            ? AutomationIdPrefix + "Copy_" + row.Key
            : CopyAutomationIdPrefix + row.Key);
        AutomationProperties.SetName(longCopy, row.CopyName ?? "");
        ToolTipService.SetToolTip(longCopy, row.CopyName);
        longCopy.Tag = row;
        longCopy.Visibility = copyVisible ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: PropertyRow row })
            CopyRequested?.Invoke(this, row);
    }

    private static string TemplateName(string name) =>
        char.ToUpperInvariant(name[0]) + name[1..];
}

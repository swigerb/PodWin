using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace PodWin.App.Controls;

/// <summary>The chevron that opens a stacked row. UI Automation reports it as expanded or collapsed.</summary>
public sealed partial class RowDetailsToggle : Button
{
    private const string chevronDown = "\uE70D";
    private const string chevronUp = "\uE70E";
    private readonly FontIcon chevron = new()
    {
        FontFamily = new FontFamily("Segoe Fluent Icons"),
        FontSize = 16,
        Glyph = chevronDown
    };
    private bool isExpanded;

    public RowDetailsToggle()
    {
        Style = (Style)Application.Current.Resources["SubtleButtonStyle"];
        MinWidth = 32;
        MinHeight = 32;
        VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetAccessibilityView(chevron, AccessibilityView.Raw);
        Content = chevron;
        Click += (_, _) => Requested?.Invoke(!isExpanded);
    }

    internal event Action<bool>? Requested;

    internal bool IsExpanded
    {
        get => isExpanded;
        set
        {
            if (isExpanded == value)
                return;
            isExpanded = value;
            chevron.Glyph = value ? chevronUp : chevronDown;
            FrameworkElementAutomationPeer.FromElement(this)?.RaisePropertyChangedEvent(
                ExpandCollapsePatternIdentifiers.ExpandCollapseStateProperty, State(!value), State(value));
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private static ExpandCollapseState State(bool expanded) =>
        expanded ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed;

    private sealed partial class Peer(RowDetailsToggle toggle) : ButtonAutomationPeer(toggle), IExpandCollapseProvider
    {
        public ExpandCollapseState ExpandCollapseState => State(toggle.isExpanded);

        public void Expand() => toggle.Requested?.Invoke(true);

        public void Collapse() => toggle.Requested?.Invoke(false);

        protected override object GetPatternCore(PatternInterface patternInterface) =>
            patternInterface == PatternInterface.ExpandCollapse ? this : base.GetPatternCore(patternInterface);
    }
}

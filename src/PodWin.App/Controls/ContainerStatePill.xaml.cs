using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using PodWin.Presentation;

namespace PodWin.App.Controls;

public sealed partial class ContainerStatePill : UserControl
{
    public static readonly DependencyProperty StateProperty = DependencyProperty.Register(
        nameof(State),
        typeof(string),
        typeof(ContainerStatePill),
        new PropertyMetadata(""));

    public static readonly DependencyProperty ToneProperty = DependencyProperty.Register(
        nameof(Tone),
        typeof(ContainerStateTone),
        typeof(ContainerStatePill),
        new PropertyMetadata(
            ContainerStateTone.Neutral,
            (d, _) => ((ContainerStatePill)d).UpdateTone()));

    public static readonly DependencyProperty AutomationIdProperty = DependencyProperty.Register(
        nameof(AutomationId),
        typeof(string),
        typeof(ContainerStatePill),
        new PropertyMetadata(
            "",
            (d, _) => ((ContainerStatePill)d).UpdateAutomationId()));

    public ContainerStatePill()
    {
        InitializeComponent();
    }

    public string State
    {
        get => (string)GetValue(StateProperty);
        set => SetValue(StateProperty, value);
    }

    public ContainerStateTone Tone
    {
        get => (ContainerStateTone)GetValue(ToneProperty);
        set => SetValue(ToneProperty, value);
    }

    public string AutomationId
    {
        get => (string)GetValue(AutomationIdProperty);
        set => SetValue(AutomationIdProperty, value);
    }

    private void UpdateTone()
    {
        RunningPill.Visibility = Tone == ContainerStateTone.Running
            ? Visibility.Visible
            : Visibility.Collapsed;
        AttentionPill.Visibility = Tone == ContainerStateTone.Attention
            ? Visibility.Visible
            : Visibility.Collapsed;
        NeutralPill.Visibility = Tone == ContainerStateTone.Neutral
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void UpdateAutomationId()
    {
        AutomationProperties.SetAutomationId(RunningStateLabel, AutomationId);
        AutomationProperties.SetAutomationId(AttentionStateLabel, AutomationId);
        AutomationProperties.SetAutomationId(NeutralStateLabel, AutomationId);
    }
}

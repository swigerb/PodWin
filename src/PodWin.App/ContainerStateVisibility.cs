using Microsoft.UI.Xaml;
using PodWin.Core;

namespace PodWin.App;

// x:Bind cannot convert the bool tone predicates to Visibility, so the row template binds these instead.
public static class ContainerStateVisibility
{
    public static Visibility Running(string? state) => ToVisibility(ContainerRowText.IsRunningTone(state));

    public static Visibility Attention(string? state) => ToVisibility(ContainerRowText.IsAttentionTone(state));

    public static Visibility Neutral(string? state) => ToVisibility(ContainerRowText.IsNeutralTone(state));

    public static Visibility HealthChip(string? state, string? status) =>
        ToVisibility(ContainerRowText.Health(state, status) is not null);

    public static Visibility Healthy(string? state, string? status) =>
        ToVisibility(ContainerRowText.Health(state, status) == ContainerHealthState.Healthy);

    public static Visibility Unhealthy(string? state, string? status) =>
        ToVisibility(ContainerRowText.Health(state, status) == ContainerHealthState.Unhealthy);

    public static Visibility Starting(string? state, string? status) =>
        ToVisibility(ContainerRowText.Health(state, status) == ContainerHealthState.Starting);

    private static Visibility ToVisibility(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;
}

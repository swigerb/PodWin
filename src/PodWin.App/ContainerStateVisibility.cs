using Microsoft.UI.Xaml;

namespace PodWin.App;

// x:Bind cannot convert the bool tone predicates to Visibility, so the row template binds these instead.
public static class ContainerStateVisibility
{
    public static Visibility Running(string? state) => ToVisibility(ContainerRowText.IsRunningTone(state));

    public static Visibility Attention(string? state) => ToVisibility(ContainerRowText.IsAttentionTone(state));

    public static Visibility Neutral(string? state) => ToVisibility(ContainerRowText.IsNeutralTone(state));

    private static Visibility ToVisibility(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;
}

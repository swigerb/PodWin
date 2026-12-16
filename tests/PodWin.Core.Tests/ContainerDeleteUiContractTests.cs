using System.Text.RegularExpressions;

namespace PodWin.Core.Tests;

public sealed class ContainerDeleteUiContractTests
{
    [Fact]
    public void SuccessfulDeleteMovesFocusOffRemovedOpener()
    {
        var source = SourceTree.Read(@"src\PodWin.App\ContainersPage.xaml.cs")
            .ReplaceLineEndings("\n");
        var rowMutation = Method(source, "private async Task MutateAsync");
        var details = Method(source, "private async Task OpenDetailsAsync");
        var handoff = Method(source, "private void RestoreFocusAfterRemovedContainer");

        Assert.Contains(
            "await pages.MutateContainerAsync(row, action, XamlRoot);",
            rowMutation,
            StringComparison.Ordinal);
        Assert.Contains(
            "RestoreFocusAfterRemovedContainer(row, action);",
            rowMutation,
            StringComparison.Ordinal);
        Assert.Contains(
            "RestoreFocusAfterRemovedContainer(row, requestedMutation);",
            details,
            StringComparison.Ordinal);
        Assert.Contains(
            "action != ContainerMutationAction.Delete || FindItemByIdentity(row.Id) is not null",
            handoff,
            StringComparison.Ordinal);
        Assert.Contains("TryFocus(RefreshButton)", handoff, StringComparison.Ordinal);
        Assert.DoesNotContain("opener.Focus(FocusState.Programmatic);", handoff,
            StringComparison.Ordinal);
    }

    [Fact]
    public void UnavailableRefreshUsesPageLevelFallbackOrder()
    {
        var source = SourceTree.Read(@"src\PodWin.App\ContainersPage.xaml.cs")
            .ReplaceLineEndings("\n");
        var handoff = Method(source, "private void RestoreFocusAfterRemovedContainer");
        var tryFocus = Method(source, "private static bool TryFocus");

        var refresh = handoff.IndexOf("TryFocus(RefreshButton)", StringComparison.Ordinal);
        var filter = handoff.IndexOf("TryFocus(ContainerFilter)", StringComparison.Ordinal);
        var list = handoff.IndexOf("TryFocus(ContainerList)", StringComparison.Ordinal);

        Assert.True(refresh >= 0 && filter > refresh && list > filter);
        Assert.Contains("target.IsLoaded", tryFocus, StringComparison.Ordinal);
        Assert.Contains("target.IsEnabled", tryFocus, StringComparison.Ordinal);
        Assert.Contains("target.Visibility == Visibility.Visible", tryFocus, StringComparison.Ordinal);
        Assert.Contains("target.Focus(FocusState.Programmatic);", tryFocus,
            StringComparison.Ordinal);
    }

    private static string Method(string source, string signature)
    {
        var match = Regex.Match(source,
            @"(?ms)^\s{4}" + Regex.Escape(signature) + @".*?^\s{4}\}");
        Assert.True(match.Success, $"Missing method: {signature}");
        return match.Value;
    }
}

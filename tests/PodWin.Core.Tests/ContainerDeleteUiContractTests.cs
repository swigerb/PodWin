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
        var handoff = Method(source, "private bool RestoreFocusAfterRemovedContainer");

        Assert.Contains(
            "var mutationSucceeded = await pages.MutateContainerAsync(row, action, XamlRoot);",
            rowMutation,
            StringComparison.Ordinal);
        Assert.Contains(
            "if (mutationSucceeded)",
            rowMutation,
            StringComparison.Ordinal);
        Assert.Contains(
            "var mutationRan = false;",
            details,
            StringComparison.Ordinal);
        Assert.Contains(
            "var mutationSucceeded = false;",
            details,
            StringComparison.Ordinal);
        Assert.Contains(
            "mutationRan = true;",
            details,
            StringComparison.Ordinal);
        Assert.Contains(
            "mutationSucceeded = await pages.MutateContainerAsync(row, action, XamlRoot);",
            details,
            StringComparison.Ordinal);
        Assert.Contains(
            "var removed = RestoreFocusAfterRemovedContainer",
            details,
            StringComparison.Ordinal);
        Assert.Contains(
            "mutationRan && mutationSucceeded ? requestedMutation : null",
            details,
            StringComparison.Ordinal);
        Assert.Contains(
            "mutationRan && mutationSucceeded)",
            details,
            StringComparison.Ordinal);
        Assert.Contains("var removed =", details, StringComparison.Ordinal);
        Assert.Contains("!removed &&", details, StringComparison.Ordinal);
        var removedGuard = details.IndexOf("!removed &&", StringComparison.Ordinal);
        var openerRestore = details.IndexOf("opener.Focus(FocusState.Programmatic);", StringComparison.Ordinal);
        Assert.True(removedGuard >= 0 && openerRestore > removedGuard,
            "The details opener restore must be suppressed after the removed-row handoff.");
        Assert.Contains(
            "!mutationSucceeded ||",
            handoff,
            StringComparison.Ordinal);
        Assert.Contains("action != ContainerMutationAction.Delete", handoff,
            StringComparison.Ordinal);
        Assert.Contains("FindItemByIdentity(row.Id) is not null", handoff,
            StringComparison.Ordinal);
        Assert.Contains("TryFocus(RefreshButton)", handoff, StringComparison.Ordinal);
        Assert.DoesNotContain("opener.Focus(FocusState.Programmatic);", handoff,
            StringComparison.Ordinal);
    }

    [Fact]
    public void FailedUnknownOrDeclinedDeleteDoesNotRunTheRowOrDetailsHandoff()
    {
        var source = SourceTree.Read(@"src\PodWin.App\ContainersPage.xaml.cs")
            .ReplaceLineEndings("\n");
        var rowMutation = Method(source, "private async Task MutateAsync");
        var details = Method(source, "private async Task OpenDetailsAsync");

        Assert.Contains(
            "if (mutationSucceeded)",
            rowMutation,
            StringComparison.Ordinal);
        Assert.Contains(
            "mutationRan && mutationSucceeded);",
            details,
            StringComparison.Ordinal);
        Assert.Single(Regex.Matches(details, @"(?m)^\s*mutationSucceeded\s*="));
    }

    [Fact]
    public void FailedOrUnknownDetailsDeleteDoesNotRestoreAnAbsentOpener()
    {
        var source = SourceTree.Read(@"src\PodWin.App\ContainersPage.xaml.cs")
            .ReplaceLineEndings("\n");
        var details = Method(source, "private async Task OpenDetailsAsync");
        var removedGuard = details.IndexOf("!removed &&", StringComparison.Ordinal);
        var currentRow = details.IndexOf("FindItemByIdentity(row.Id) is not null", StringComparison.Ordinal);
        var loaded = details.IndexOf("opener.IsLoaded", StringComparison.Ordinal);
        var enabled = details.IndexOf("opener.IsEnabled", StringComparison.Ordinal);
        var visible = details.IndexOf("opener.Visibility == Visibility.Visible", StringComparison.Ordinal);
        var stillCurrent = details.IndexOf("openerStillCurrent()", StringComparison.Ordinal);
        var unfocused = details.IndexOf("opener.FocusState == FocusState.Unfocused", StringComparison.Ordinal);
        var openerRestore = details.IndexOf("opener.Focus(FocusState.Programmatic);", StringComparison.Ordinal);

        Assert.True(removedGuard >= 0);
        Assert.True(currentRow > removedGuard);
        Assert.True(loaded > currentRow);
        Assert.True(enabled > loaded);
        Assert.True(visible > enabled);
        Assert.True(stillCurrent > visible);
        Assert.True(unfocused > stillCurrent);
        Assert.True(openerRestore > unfocused);
    }

    [Fact]
    public void UnavailableRefreshUsesPageLevelFallbackOrder()
    {
        var source = SourceTree.Read(@"src\PodWin.App\ContainersPage.xaml.cs")
            .ReplaceLineEndings("\n");
        var handoff = Method(source, "private bool RestoreFocusAfterRemovedContainer");
        var tryFocus = Method(source, "private static bool TryFocus");

        var refresh = handoff.IndexOf("TryFocus(RefreshButton)", StringComparison.Ordinal);
        var filter = handoff.IndexOf("TryFocus(ContainerFilter)", StringComparison.Ordinal);
        var list = handoff.IndexOf("TryFocus(ContainerList)", StringComparison.Ordinal);

        Assert.True(refresh >= 0 && filter > refresh && list > filter);
        Assert.Contains(
            "_ = TryFocus(RefreshButton) || TryFocus(ContainerFilter) || TryFocus(ContainerList);",
            handoff,
            StringComparison.Ordinal);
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

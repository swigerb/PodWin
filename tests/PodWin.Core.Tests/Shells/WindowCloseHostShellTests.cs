using System.Text.RegularExpressions;

namespace PodWin.Core.Tests.Shells;

// What the window tells PodWin about shells when it closes, posts late work and shows the menus (#338). The decisions have
// their own tests. What can still go wrong is that the window leaves a decision out, so a host can't leave anything out and
// the few lines that connect the window to the decisions are pinned.
public sealed class WindowCloseHostShellTests
{
    private static string Code(string path) => Regex.Replace(SourceTree.ReadCode(path), @"\s+", " ");

    [Fact]
    public void ACloseHostHasNoDefaultForAnythingSoOneThatForgetsTheShellsDoesNotCompile()
    {
        var members = typeof(PodWin.App.IWindowCloseHost).GetMethods();

        Assert.Contains(members, member => member.Name == "get_OpenShells");
        Assert.Contains(members, member => member.Name == nameof(PodWin.App.IWindowCloseHost.ConfirmShellsExitAsync));
        Assert.All(members, member => Assert.True(member.IsAbstract, $"{member.Name} has a default body."));
    }

    [Fact]
    public void TheWindowReportsTheShellsOfTheListToTheCoordinatorAndAsksEveryCloseQuestionWithThem()
    {
        var window = Code(@"src\PodWin.App\MainWindow.xaml.cs");

        Assert.Contains("ShellCounts IWindowCloseHost.OpenShells => openShells.Counts;", window, StringComparison.Ordinal);
        Assert.Contains(
            "ConfirmCloseAsync(SessionConsentText.Exit(strings, target, sessionFlow.State, openShells.Counts))",
            window, StringComparison.Ordinal);
        Assert.Contains(
            "ConfirmCloseAsync(SessionConsentText.UnknownExit(strings, request, openShells.Counts))",
            window, StringComparison.Ordinal);
        Assert.Contains(
            "ConfirmCloseAsync(SessionConsentText.ExitWithShells(strings, shells))", window, StringComparison.Ordinal);
    }

    [Fact]
    public void TheWindowPostsLateShellWorkThroughTheTestedGuardWithItsOwnClosingFlag()
    {
        var window = Code(@"src\PodWin.App\MainWindow.xaml.cs");

        Assert.Equal(
            1,
            Regex.Count(window, Regex.Escape(
                "ContainerShellHost.PostUnlessClosing(action => DispatcherQueue.TryEnqueue(() => action()), () => closing)")));
        Assert.Equal(1, Regex.Count(window, @"new ContainerShellHost\("));
    }

    [Fact]
    public void BothMenusPutTheStateFromTheViewModelOnTheirItemsAndDecideNothingThemselves()
    {
        var items = Code(@"src\PodWin.App\ShellMenuItems.cs");
        var row = Code(@"src\PodWin.App\ContainersPage.xaml.cs");
        var details = Code(@"src\PodWin.App\ContainerDetailsDialog.xaml.cs");

        Assert.Contains("item.Visibility = state.Visible ? Visibility.Visible : Visibility.Collapsed;", items, StringComparison.Ordinal);
        Assert.Contains("item.IsEnabled = state.Enabled;", items, StringComparison.Ordinal);
        Assert.Contains("AutomationProperties.SetHelpText(item, state.Reason);", items, StringComparison.Ordinal);
        Assert.Contains("separator.Visibility = state.Visible ? Visibility.Visible : Visibility.Collapsed;", items, StringComparison.Ordinal);
        Assert.Contains("reasonItem.Visibility = state.Reason.Length > 0 ? Visibility.Visible : Visibility.Collapsed;", items, StringComparison.Ordinal);
        Assert.Equal(1, Regex.Count(row, Regex.Escape("ShellMenuItems.Apply(item, reasonItem, ViewModel.ShellMenu(row))")));
        Assert.Equal(1, Regex.Count(
            details, Regex.Escape("ShellMenuItems.Apply(ShellItem, ShellReasonItem, containers.ShellMenu(row), ShellSeparator)")));
        Assert.DoesNotMatch(@"ShowsShellAction|ShellUnavailableText", row + details);
    }

    // A page can always write to an item that it can reach, so a source test can't see every way to show the item again. What
    // holds the item down is the structure: ShellMenuItems is the only writer, each menu calls it last, and nothing that
    // the page does in its handler of the opening touches the shell item, its reason or its separator after that. Showing
    // the item where the action is not offered would be a dead end in production.
    [Fact]
    public void TheRowMenuDecidesTheShellItemLastAndNothingBeforeOrAfterWritesToIt()
    {
        var row = Code(@"src\PodWin.App\ContainersPage.xaml.cs");

        var opening = Body(row, "private void RowActions_Opening(");
        Assert.EndsWith("UpdateShellItem(menu, row);", opening, StringComparison.Ordinal);
        var skipsShell = opening.IndexOf("if (ContainersViewModel.IsRowShell(id)) continue;", StringComparison.Ordinal);
        Assert.True(skipsShell > 0, "The loop of the menu does not leave the shell item alone.");
        Assert.True(skipsShell < opening.IndexOf("item.IsEnabled =", StringComparison.Ordinal), "The loop writes before it skips the shell item.");

        var update = Body(row, "private void UpdateShellItem(");
        Assert.Equal(1, Regex.Count(update, @"ShellMenuItems\.Apply\("));
        Assert.DoesNotMatch(@"\.\s*(Visibility|IsEnabled|Text)\s*=|SetValue\(|SetHelpText\(|SetName\(", update);
    }

    [Fact]
    public void TheDetailsMenuDecidesTheShellItemLastAndNoOtherCodeNamesItsItems()
    {
        var details = Code(@"src\PodWin.App\ContainerDetailsDialog.xaml.cs");

        var opening = Body(details, "private void Actions_Opening(");
        Assert.EndsWith(
            "ShellMenuItems.Apply(ShellItem, ShellReasonItem, containers.ShellMenu(row), ShellSeparator);",
            opening, StringComparison.Ordinal);
        foreach (var name in new[] { "ShellItem", "ShellReasonItem", "ShellSeparator" })
            Assert.Equal(1, Regex.Count(details, $@"\b{name}\b"));
    }

    // The text of a member between its braces. Comments and strings are gone, and every run of white space is one space.
    private static string Body(string code, string signature)
    {
        var start = code.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, $"{signature} is missing.");
        var open = code.IndexOf('{', start);
        var depth = 0;
        for (var at = open; at < code.Length; at++)
        {
            if (code[at] == '{')
                depth++;
            else if (code[at] == '}' && --depth == 0)
                return code[(open + 1)..at].Trim();
        }

        throw new InvalidOperationException($"{signature} has no end.");
    }
}

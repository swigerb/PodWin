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
        Assert.Contains("reasonItem.Visibility = state.Reason.Length > 0 ? Visibility.Visible : Visibility.Collapsed;", items, StringComparison.Ordinal);
        Assert.Equal(1, Regex.Count(row, Regex.Escape("ShellMenuItems.Apply(item, reasonItem, ViewModel.ShellMenu(row))")));
        Assert.Equal(1, Regex.Count(details, Regex.Escape("ShellMenuItems.Apply(ShellItem, ShellReasonItem, shell)")));
        Assert.Contains("ShellSeparator.Visibility = shell.Visible ? Visibility.Visible : Visibility.Collapsed;", details, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"ShowsShellAction|ShellUnavailableText", row + details);
    }
}

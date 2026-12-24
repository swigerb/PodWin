using PodWin.Presentation;

namespace PodWin.Core.Tests;

// A minimized window ends a live run (#342). The WinUI types are out of reach of the unit tests, so the shell asks one small
// function about the presenter state by its name, and these tests move it through the same names.
public sealed class WindowStatesTests
{
    // The states of Microsoft.UI.Windowing.OverlappedPresenterState, by name.
    public enum PresenterState
    {
        Restored,
        Minimized,
        Maximized
    }

    [Theory]
    [InlineData(PresenterState.Minimized, true)]
    [InlineData(PresenterState.Maximized, false)]
    [InlineData(PresenterState.Restored, false)]
    public void OnlyAMinimizedWindowIsMinimizedNotAMaximizedOrARestoredOne(PresenterState state, bool expected) =>
        Assert.Equal(expected, WindowStates.IsMinimized(state));

    [Fact]
    public void AStateThatIsNoneOfTheNamesIsNotMinimized() =>
        Assert.False(WindowStates.IsMinimized((PresenterState)7));

    // What the unit test cannot reach is the call: both places that decide go through the one helper, and the window names
    // no presenter state itself, so the decision cannot drift back into the window where no test sees it.
    [Fact]
    public void TheWindowAsksTheOneFunctionAtBothPlacesAndNamesNoPresenterStateItself()
    {
        var window = SourceTree.ReadCode(@"src\PodWin.App\MainWindow.xaml.cs");

        Assert.DoesNotContain("OverlappedPresenterState", window, StringComparison.Ordinal);
        Assert.Contains("IsWindowMinimized = () => IsMinimized(AppWindow),", window, StringComparison.Ordinal);
        Assert.Contains("if (IsMinimized(sender))", window, StringComparison.Ordinal);
        Assert.Matches(
            @"private static bool IsMinimized\(Microsoft\.UI\.Windowing\.AppWindow window\)\s*=>\s*" +
            @"window\.Presenter is Microsoft\.UI\.Windowing\.OverlappedPresenter presenter\s*&&\s*" +
            @"WindowStates\.IsMinimized\(presenter\.State\);",
            window);
    }
}

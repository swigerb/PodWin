namespace PodWin.Core.Tests;

// A status line has a timer and a handful of events, and each of them can arrive after the window began to close. An
// element of a closed window answers "The object has been closed", and Wave 1 shipped a crash at exit from exactly that
// (a timer that ran after the close). These tests close the stage's window at the worst moments of a real LiveLine: while
// the pause runs, while the line waits behind a dialog, in the middle of the tick and right before the event is raised.
// From the close on, every element of the stage fails the way WinUI's do, and the stage counts each time one is asked.
public sealed class StatusLineClosingTests
{
    private static readonly TimeSpan second = TimeSpan.FromSeconds(1);

    private static readonly InvalidOperationException closed = new("The object has been closed.");

    [Fact]
    public void ACloseWhileThePauseRunsStopsTheTimerAndTouchesNothing()
    {
        var stage = new Stage();
        var shown = "";
        var line = stage.Add("Status", () => shown);
        stage.Load();
        shown = "Copied";
        stage.Changed();
        stage.Advance(TimeSpan.FromMilliseconds(100));
        Assert.True(line.IsRunning);

        stage.CloseWindow();
        stage.Advance(second);

        Assert.False(line.IsRunning);
        Assert.Empty(stage.Heard);
        Assert.Equal(0, stage.TouchesAfterClose);
    }

    // The line keeps asking while a dialog hides it, so its timer is the one that runs for the longest.
    [Fact]
    public void ACloseWhileALineWaitsBehindADialogStopsItsTimer()
    {
        var stage = new Stage();
        var shown = "";
        var line = stage.Add("Status", () => shown);
        stage.Load();
        stage.DialogIsOpen = true;
        shown = "Ready";
        stage.Changed();
        stage.Advance(second);
        Assert.True(line.IsRunning);

        stage.CloseWindow();
        stage.Advance(second);

        Assert.False(line.IsRunning);
        Assert.Empty(stage.Heard);
        Assert.Equal(0, stage.TouchesAfterClose);
    }

    // The window closes while the line lays itself out, which is the first thing that the tick asks of the element.
    [Fact]
    public void ACloseInTheMiddleOfTheTickEndsSilently()
    {
        var stage = new Stage();
        var shown = "";
        var line = stage.Add("Status", () => shown);
        line.WhenLayoutIsUpdated = () =>
        {
            stage.CloseWindow();
            throw closed;
        };
        stage.Load();
        shown = "Copied";
        stage.Changed();

        var failure = Record.Exception(() => stage.Advance(second));

        Assert.Null(failure);
        Assert.False(line.IsRunning);
        Assert.Empty(stage.Heard);
    }

    // The tick has decided to speak, and the window closes as the event is about to be raised.
    [Fact]
    public void ACloseRightBeforeTheEventIsRaisedEndsSilently()
    {
        var stage = new Stage();
        var shown = "";
        var line = stage.Add("Status", () => shown);
        line.WhenRaised = () =>
        {
            stage.CloseWindow();
            throw closed;
        };
        stage.Load();
        shown = "Copied";
        stage.Changed();

        var failure = Record.Exception(() => stage.Advance(second));

        Assert.Null(failure);
        Assert.False(line.IsRunning);
        Assert.Empty(stage.Heard);
    }

    // Loaded, Unloaded, a property change, the tick and a late Enable all arrive after the close in some order. None of
    // them may ask an element anything or start a timer.
    [Fact]
    public void EveryWayInAfterTheCloseTouchesNothingAndStartsNoTimer()
    {
        var stage = new Stage();
        var shown = "Ready";
        var line = stage.Add("Status", () => shown);
        stage.Load();
        stage.CloseWindow();
        shown = "Copied";

        line.Line.Changed();
        line.Line.Tick();
        line.Line.Unloaded();
        line.Line.Loaded();
        line.Line.Enable(false);
        line.Line.Enable(true);
        stage.Changed();
        stage.Advance(second);

        Assert.False(line.IsRunning);
        Assert.Empty(stage.Heard);
        Assert.Equal(0, stage.TouchesAfterClose);
    }

    // Every line of a page runs its own timer, and all of them have to end with the window.
    [Fact]
    public void EveryLineOfAPageStopsItsTimerWhenTheWindowCloses()
    {
        var stage = new Stage();
        var texts = new[] { "", "", "" };
        var lines = Enumerable.Range(0, texts.Length)
            .Select(index => stage.Add($"Line{index}", () => texts[index]))
            .ToArray();
        stage.Load();
        stage.DialogIsOpen = true;
        for (var index = 0; index < texts.Length; index++)
            texts[index] = $"Text {index}";
        stage.Changed();
        stage.Advance(second);
        Assert.All(lines, line => Assert.True(line.IsRunning));

        stage.CloseWindow();
        stage.Advance(second);

        Assert.All(lines, line => Assert.False(line.IsRunning));
        Assert.Empty(stage.Heard);
        Assert.Equal(0, stage.TouchesAfterClose);
    }

    // The guard is for the close. A failure in a window that is open is a fault, and hiding it would hide the next bug.
    [Fact]
    public void AFailureInAnOpenWindowIsStillAFault()
    {
        var stage = new Stage();
        var shown = "";
        var line = stage.Add("Status", () => shown);
        line.WhenLayoutIsUpdated = () => throw new InvalidOperationException("fault");
        stage.Load();
        shown = "Copied";
        stage.Changed();

        var fault = Assert.Throws<InvalidOperationException>(() => stage.Advance(second));

        Assert.Equal("fault", fault.Message);
    }

    // The window that is open keeps its lines working: the same journey without the close is heard once.
    [Fact]
    public void WithoutTheCloseTheLineIsHeardOnce()
    {
        var stage = new Stage();
        var shown = "";
        stage.Add("Status", () => shown);
        stage.Load();
        shown = "Copied";
        stage.Changed();

        stage.Advance(second);

        Assert.Equal(["Copied"], stage.Heard.Select(item => item.Text));
        Assert.Equal(0, stage.TouchesAfterClose);
    }
}

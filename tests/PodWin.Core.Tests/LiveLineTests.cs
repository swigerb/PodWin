using PodWin.Presentation;

namespace PodWin.Core.Tests;

// The part of a status line that decides things, with a window that answers every question and a clock that moves when
// the test says so. WinUI only forwards: LiveRegionContractTests checks that.
public sealed class LiveLineTests
{
    private static readonly TimeSpan second = TimeSpan.FromSeconds(1);

    [Fact]
    public void TextThatIsThereWhenTheLineLoadsIsNotReadButTheNextChangeIs()
    {
        var stage = new Stage();
        var shown = "Ready";
        stage.Add("Status", () => shown);
        stage.Load();

        stage.Changed();
        stage.Advance(second);
        Assert.Empty(stage.Heard);

        shown = "Reading";
        stage.Changed();
        stage.Advance(second);
        Assert.Equal(["Reading"], stage.Heard.Select(item => item.Text));
    }

    // WinUI keeps the parent and the XamlRoot of a line that leaves the tree, so a removed line is told apart only by
    // IsLoaded, and the stage's lines have no other way to say it.
    [Fact]
    public void ALineThatLoadsASecondTimeAttachesOnceAndStartsFromWhatItShows()
    {
        var stage = new Stage();
        var shown = "Ready";
        var line = stage.Add("Status", () => shown);
        stage.Load();

        line.IsLoaded = false;
        line.Line.Unloaded();
        shown = "Reading";
        line.IsLoaded = true;
        line.Line.Loaded();
        line.Line.Loaded();

        Assert.Equal(1, line.Observers);
        stage.Changed();
        stage.Advance(second);
        Assert.Empty(stage.Heard);
    }

    [Fact]
    public void ALineInsideAHiddenParentIsNotRead()
    {
        var stage = new Stage();
        var shown = "";
        var line = stage.Add("Status", () => shown);
        stage.Load();
        line.ParentsVisible.Add(false);

        shown = "Ready";
        stage.Changed();
        stage.Advance(second);

        Assert.Empty(stage.Heard);
    }

    [Fact]
    public void ALineThatIsNotLoadedYetIsNotRead()
    {
        var stage = new Stage();
        var shown = "";
        var line = stage.Add("Status", () => shown);
        stage.Load();

        shown = "Ready";
        stage.Changed();
        line.IsLoaded = false;
        stage.Advance(second);

        Assert.Empty(stage.Heard);
    }

    [Fact]
    public void ALineWithoutAHeightIsNotRead()
    {
        var stage = new Stage();
        var shown = "";
        var line = stage.Add("Status", () => shown);
        stage.Load();
        line.HasHeight = false;

        shown = "Ready";
        stage.Changed();
        stage.Advance(second);

        Assert.Empty(stage.Heard);
    }

    [Fact]
    public void AnUnloadedLineStopsItsTimerAndEveryListener()
    {
        var stage = new Stage();
        var shown = "";
        var line = stage.Add("Status", () => shown);
        stage.Load();
        Assert.Equal(1, line.Observers);
        shown = "Loading";
        stage.Changed();
        Assert.True(line.IsRunning);

        line.IsLoaded = false;
        line.Line.Unloaded();

        Assert.False(line.IsRunning);
        Assert.Equal(0, line.Observers);
        Assert.False(line.Line.IsAttached);
        stage.Advance(second);
        Assert.Empty(stage.Heard);
    }

    // The Unloaded event is posted, so it can arrive after the line went back into the tree. It must not end a line
    // that people can see.
    [Fact]
    public void AnUnloadedThatArrivesLateDoesNotSilenceALineThatIsBackInTheTree()
    {
        var stage = new Stage();
        var shown = "";
        var line = stage.Add("Status", () => shown);
        stage.Load();

        line.Line.Unloaded();

        Assert.True(line.Line.IsAttached);
        Assert.Equal(1, line.Observers);
        shown = "Copied";
        stage.Changed();
        stage.Advance(second);
        Assert.Equal(["Copied"], stage.Heard.Select(item => item.Text));
    }

    [Fact]
    public void ALineThatIsToldNotToAnnounceStopsListeningAndStaysSilent()
    {
        var stage = new Stage();
        var shown = "";
        var line = stage.Add("Status", () => shown);
        stage.Load();

        line.Line.Enable(false);
        shown = "Ready";
        stage.Changed();
        stage.Advance(second);

        Assert.Equal(0, line.Observers);
        Assert.Empty(stage.Heard);
    }

    [Fact]
    public void AnOpenDialogCoversTheLinesBehindItAndNeverTheOnesInsideIt()
    {
        var stage = new Stage();
        var behind = "";
        var inside = "";
        stage.Add("Behind", () => behind);
        stage.Add("Inside", () => inside, insideDialog: true);
        stage.Load();

        stage.DialogIsOpen = true;
        behind = "Ready";
        inside = "Loading";
        stage.Changed();
        stage.Advance(second);
        Assert.Equal(["Inside"], stage.HeardLines);

        // The dialog closes. What it covered was given by the dialog, so it does not come back.
        stage.DialogIsOpen = false;
        stage.Advance(second);
        stage.Changed();
        stage.Advance(second);
        Assert.Equal(["Inside"], stage.HeardLines);

        // What the line shows after the dialog is news again.
        behind = "Stale";
        stage.Changed();
        stage.Advance(second);
        Assert.Equal(["Inside", "Behind"], stage.HeardLines);
    }

    [Fact]
    public void ADialogThatClosesInsideThePauseLetsTheLineSpeak()
    {
        var stage = new Stage();
        var behind = "";
        stage.Add("Behind", () => behind);
        stage.Load();

        behind = "Ready";
        stage.Changed();
        stage.DialogIsOpen = true;
        stage.Advance(TimeSpan.FromMilliseconds(200));
        stage.DialogIsOpen = false;
        stage.Advance(second);

        Assert.Equal(["Behind"], stage.HeardLines);
    }

    [Fact]
    public void ATextThatIsShownQuietlyIsNotReadAndTheNextOneIs()
    {
        var stage = new Stage();
        var shown = "";
        var line = stage.Add("Status", () => shown);
        stage.Load();

        line.Line.Quiet("Trial finished");
        shown = "Trial finished";
        stage.Changed();
        stage.Advance(second);
        Assert.Empty(stage.Heard);

        shown = "Trial failed";
        stage.Changed();
        stage.Advance(second);
        Assert.Equal(["Trial failed"], stage.Heard.Select(item => item.Text));
    }

    [Fact]
    public void TheSameResultAfterItWasClearedIsReadAgain()
    {
        var stage = new Stage();
        var shown = "";
        stage.Add("Status", () => shown);
        stage.Load();

        foreach (var press in new[] { 1, 2, 3 })
        {
            shown = "";
            stage.Changed();
            shown = "Image ID copied.";
            stage.Changed();
            stage.Advance(second);
        }

        Assert.Equal(3, stage.Heard.Count);
    }

    // A pull reports a new number every 200 ms for a minute. The person hears "Starting" once and "Pulling" once, 400 ms
    // after each began. No number is read on its own, however often it changes.
    [Fact]
    public void AnUpdateEvery200MsForAMinuteIsReadOncePerStepAndNeverOnItsOwn()
    {
        var stage = new Stage();
        var status = "Image pull is unavailable.";
        var phase = "";
        stage.Add("ImagePullStatus", () => status, phase: () => phase);
        stage.Load();

        status = "Starting the confirmed image pull...";
        stage.Changed();
        phase = "Starting";
        stage.Changed();
        stage.Advance(second);

        for (var update = 1; update <= 300; update++)
        {
            status = $"Downloading: latest layer {update} MB / 300 MB (not overall progress)";
            stage.Changed();
            phase = "Pulling";
            stage.Changed();
            stage.Advance(TimeSpan.FromMilliseconds(200));
        }

        Assert.Equal(
            [TimeSpan.FromMilliseconds(400), TimeSpan.FromMilliseconds(1400)],
            stage.Heard.Select(item => item.At));
        Assert.StartsWith("Starting", stage.Heard[0].Text, StringComparison.Ordinal);
        Assert.StartsWith("Downloading", stage.Heard[1].Text, StringComparison.Ordinal);
    }

    [Fact]
    public void ATransferThatStopsMovingStillHasSpokenItsStepOnce()
    {
        var stage = new Stage();
        var status = "";
        var phase = "";
        stage.Add("ImageLoadStatus", () => status, phase: () => phase);
        stage.Load();

        status = "Preparing archive… 1 MB copied";
        phase = "Copying";
        stage.Changed();
        for (var update = 2; update <= 5; update++)
        {
            stage.Advance(TimeSpan.FromMilliseconds(200));
            status = $"Preparing archive… {update} MB copied";
            stage.Changed();
        }
        stage.Advance(TimeSpan.FromSeconds(30));

        Assert.Single(stage.Heard);
    }
}

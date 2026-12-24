using System.Text.RegularExpressions;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// A timer tick or a queued callback can arrive after its window closed. These tests force that order instead of hoping
// for it: the window begins to close while a timer runs, an element leaves the tree while its work runs, and a stop that
// fails. Wave 1 shipped a crash at exit that came from this order (closing within 1.5 seconds after a result).
public sealed class LateWorkTests
{
    private sealed class Window
    {
        public bool Closing;
        public bool Alive = true;
        public int Worked;
        public int Stopped;

        public void Run(Action? work = null) =>
            LateWork.Run(() => Closing, () => Alive, () => { Worked++; work?.Invoke(); }, () => Stopped++);
    }

    [Fact]
    public void WorkRunsWhileTheWindowIsOpenAndTheElementIsInIt()
    {
        var window = new Window();

        window.Run();

        Assert.Equal((1, 0), (window.Worked, window.Stopped));
    }

    [Fact]
    public void ATimerThatTicksAfterTheWindowBeganToCloseTouchesNothingAndStopsItself()
    {
        var window = new Window();
        var timerRuns = true;
        var ticks = 0;
        void Tick() => LateWork.Run(() => window.Closing, () => true, () => ticks++, () => timerRuns = false);

        for (var tick = 1; tick <= 12; tick++)
        {
            if (tick == 4)
                window.Closing = true;
            if (timerRuns)
                Tick();
        }

        Assert.Equal(3, ticks);
        Assert.False(timerRuns);
    }

    [Fact]
    public void ATickThatWasQueuedBeforeTheCloseButRunsAfterItDoesNothing()
    {
        var window = new Window();
        var queued = new Queue<Action>();
        queued.Enqueue(() => window.Run());
        queued.Enqueue(() => window.Run());
        queued.Enqueue(() => window.Run());

        queued.Dequeue()();
        window.Closing = true;
        while (queued.Count > 0)
            queued.Dequeue()();

        Assert.Equal(1, window.Worked);
        Assert.Equal(2, window.Stopped);
    }

    [Fact]
    public void AnElementThatLeftTheTreeGetsNoWorkAndItsTimerIsLeftAlone()
    {
        var window = new Window { Alive = false };

        window.Run();

        Assert.Equal((0, 0), (window.Worked, window.Stopped));
    }

    [Fact]
    public void WorkThatFailsBecauseTheWindowBeganToCloseInTheMeantimeEndsSilently()
    {
        var window = new Window();

        window.Run(() =>
        {
            window.Closing = true;
            throw new InvalidOperationException("The object has been closed.");
        });

        Assert.Equal((1, 1), (window.Worked, window.Stopped));
    }

    [Fact]
    public void WorkThatFailsBecauseItsElementLeftTheTreeEndsSilently()
    {
        var window = new Window();

        window.Run(() =>
        {
            window.Alive = false;
            throw new InvalidOperationException("The object has been closed.");
        });

        Assert.Equal((1, 0), (window.Worked, window.Stopped));
    }

    // A failure in an open window is a fault, and it must not be hidden: that is how the real ones are found.
    [Fact]
    public void WorkThatFailsInAnOpenWindowIsAFault()
    {
        var window = new Window();

        var fault = Assert.Throws<InvalidOperationException>(() => window.Run(() => throw new InvalidOperationException("fault")));

        Assert.Equal("fault", fault.Message);
        Assert.Equal(0, window.Stopped);
    }

    [Fact]
    public void AnElementThatCannotSayWhetherItIsAliveGetsNoWork()
    {
        var worked = false;

        LateWork.Run(() => false, () => throw new InvalidOperationException("The object has been closed."), () => worked = true);

        Assert.False(worked);
    }

    [Fact]
    public void AnElementThatCannotSayWhetherItIsAliveAfterTheWorkFailedEndsItSilently()
    {
        var alive = true;

        LateWork.Run(
            () => false,
            () => alive ? true : throw new InvalidOperationException("The object has been closed."),
            () =>
            {
                alive = false;
                throw new InvalidOperationException("The object has been closed.");
            });
    }

    [Fact]
    public void AStopThatFailsInAClosingWindowIsHarmless()
    {
        LateWork.Run(() => true, () => true, () => Assert.Fail("The window is closing."),
            () => throw new InvalidOperationException("The object has been closed."));
    }

    [Fact]
    public void ACloseThatItCannotReadCountsAsClosing()
    {
        var worked = false;

        LateWork.Run(() => throw new InvalidOperationException(), () => true, () => worked = true);

        Assert.False(worked);
    }

    // ---- The wiring that the logic above needs, in the files that these tests can't compile

    [Fact]
    public void TheWindowSaysItIsClosingWhereverItDecidesToClose()
    {
        var window = SourceTree.Read(Path.Combine("src", "PodWin.App", "MainWindow.xaml.cs")).ReplaceLineEndings("\n");

        var decisions = Regex.Count(window, @"closing = true;\n");
        var announced = Regex.Count(window, @"closing = true;\n\s*AppShutdown\.Begin\(\);\n");

        // The Closed handler, the start of the teardown and the restart of an update.
        Assert.Equal(3, decisions);
        Assert.Equal(decisions, announced);
    }

    [Fact]
    public void EveryCallbackOfTheResultBarRunsAsLateWork()
    {
        var code = SourceTree.Read(Path.Combine("src", "PodWin.App", "Controls", "OutcomeBar.xaml.cs")).ReplaceLineEndings("\n");

        // Each queued callback starts with the check, so that none runs on a closed tree.
        foreach (Match queued in Regex.Matches(code, @"DispatcherQueue\.TryEnqueue\([^\n]*\n[^\n]*\n[^\n]*"))
            Assert.Matches(@"AppShutdown\.(Run|Tick)\(", queued.Value);
        Assert.Equal(3, Regex.Count(code, @"DispatcherQueue\.TryEnqueue\("));
        // So does the timer's tick, which also ends itself.
        var tick = code[code.IndexOf("    private void RevealTimer_Tick(", StringComparison.Ordinal)..];
        tick = tick[..tick.IndexOf("\n    }\n", StringComparison.Ordinal)];
        Assert.Contains("AppShutdown.Tick(", tick, StringComparison.Ordinal);
        Assert.Contains("}, StopReveal);", tick, StringComparison.Ordinal);
        // The stop of a late tick runs when the window is closing, and asks nothing of an element then: the bar checks the
        // shutdown before it reads itself to decide whether to keep listening.
        var stop = code[code.IndexOf("    private bool KeepsWatching =>", StringComparison.Ordinal)..];
        stop = stop[..stop.IndexOf(";\n", StringComparison.Ordinal)];
        Assert.True(stop.IndexOf("!AppShutdown.HasBegun &&", StringComparison.Ordinal) is var closing && closing >= 0 &&
            stop.IndexOf("Bar.IsOpen", StringComparison.Ordinal) > closing && stop.IndexOf("IsLoaded", StringComparison.Ordinal) > closing);
        // Nothing starts while the window is closing, and nothing touches a window that has gone.
        var start = code[code.IndexOf("    private void StartReveal()", StringComparison.Ordinal)..];
        start = start[..start.IndexOf("\n    }\n", StringComparison.Ordinal)];
        Assert.True(start.IndexOf("if (AppShutdown.HasBegun)", StringComparison.Ordinal) < start.IndexOf("CreateTimer()", StringComparison.Ordinal));
        var unwatch = code[code.IndexOf("    private void UnwatchInput()", StringComparison.Ordinal)..];
        unwatch = unwatch[..unwatch.IndexOf("\n    }\n", StringComparison.Ordinal)];
        Assert.True(unwatch.IndexOf("if (AppShutdown.HasBegun)", StringComparison.Ordinal) < unwatch.IndexOf("viewer.RemoveHandler(", StringComparison.Ordinal));
        Assert.Contains("if (AppShutdown.HasBegun)\n            return;\n        if (outcome?.Current is not { } current)", code, StringComparison.Ordinal);
    }

    // Unloaded may not come before the window is gone, and it can come late, after the bar was loaded again.
    [Fact]
    public void TheResultBarStopsItsRevealWhenItLeavesTheTreeButNotWhenAnUnloadedArrivesLate()
    {
        var code = SourceTree.Read(Path.Combine("src", "PodWin.App", "Controls", "OutcomeBar.xaml.cs")).ReplaceLineEndings("\n");

        Assert.Contains("Unloaded += (_, _) =>\n        {\n            if (!IsLoaded)\n                StopReveal();\n        };", code, StringComparison.Ordinal);
        Assert.Contains("if (!IsLoaded || XamlRoot is null || !Bar.IsOpen || FindViewer() is not { } viewer)", code, StringComparison.Ordinal);
    }

    // The bar that is back starts a reveal that it owes as late work: Loaded can come while the window closes, and then
    // nothing starts, neither from the event nor from the decision it takes.
    [Fact]
    public void TheResultBarStartsARevealThatItOwesOnLoadAsLateWorkAndNotOnceTheWindowIsClosing()
    {
        var code = SourceTree.Read(Path.Combine("src", "PodWin.App", "Controls", "OutcomeBar.xaml.cs")).ReplaceLineEndings("\n");
        string Method(string signature)
        {
            var body = code[code.IndexOf(signature, StringComparison.Ordinal)..];
            return body[..body.IndexOf("\n    }\n", StringComparison.Ordinal)];
        }
        var back = Method("    private void Resume()");
        var resume = Method("    private void ResumeReveal()");
        var start = Method("    private void StartReveal()");

        Assert.Contains("Loaded += (_, _) => AppShutdown.Run(this, Resume);", code, StringComparison.Ordinal);
        Assert.Contains("ResumeReveal();", back, StringComparison.Ordinal);
        Assert.Contains("pendingReveal.StartsOnReturn(Bar.IsOpen, AppShutdown.HasBegun)", resume, StringComparison.Ordinal);
        Assert.True(start.IndexOf("if (AppShutdown.HasBegun)", StringComparison.Ordinal) < start.IndexOf("CreateTimer()", StringComparison.Ordinal));
        // No timer or callback of the reveal is started anywhere else.
        Assert.Equal(1, Regex.Count(code, @"\.CreateTimer\("));
    }

    // WinUI removes a routed handler by the COM object that it was given, and every new delegate is a new COM object:
    // a handler that is removed with a new delegate stays, and the next reveal adds another one.
    [Fact]
    public void NoRoutedHandlerIsRemovedWithADelegateThatWasMadeForTheRemoval()
    {
        var offenders = new List<string>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(SourceTree.Root(), "src", "PodWin.App"), "*.cs", SearchOption.AllDirectories)
                     .Where(path => !path.Contains(@"\obj\", StringComparison.OrdinalIgnoreCase) &&
                                    !path.Contains(@"\bin\", StringComparison.OrdinalIgnoreCase)))
        {
            var code = SourceTree.StripCommentsAndLiterals(File.ReadAllText(file)).ReplaceLineEndings("\n");
            foreach (Match removal in Regex.Matches(code, @"\.RemoveHandler\([^;]*;"))
                if (Regex.IsMatch(removal.Value, @"\bnew\s+\w*Handler\b"))
                    offenders.Add(Path.GetRelativePath(SourceTree.Root(), file) + ": " + removal.Value.ReplaceLineEndings(" "));
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public void TheSettingsRevealAddsAndRemovesTheSameDelegatesAndStopsWhenTheWindowCloses()
    {
        var code = SourceTree.Read(Path.Combine("src", "PodWin.App", "SettingsPage.xaml.cs")).ReplaceLineEndings("\n");

        Assert.DoesNotContain("new PointerEventHandler(", code, StringComparison.Ordinal);
        Assert.DoesNotContain("new KeyEventHandler(", code, StringComparison.Ordinal);
        Assert.DoesNotContain("new ManipulationStartedEventHandler(", code, StringComparison.Ordinal);
        foreach (var (input, handler) in new[]
                 {
                     ("PointerWheelChangedEvent", "aboutPointerInput"), ("PointerPressedEvent", "aboutPointerInput"),
                     ("ManipulationStartedEvent", "aboutManipulationInput"), ("KeyDownEvent", "aboutKeyInput")
                 })
        {
            Assert.Matches($@"AddHandler\(\s*UIElement\.{input}, {handler}, true\);", code);
            Assert.Matches($@"RemoveHandler\(\s*UIElement\.{input}, {handler}\);", code);
        }
        var reveal = code[code.IndexOf("    private void RevealAboutExpansionTarget(", StringComparison.Ordinal)..];
        reveal = reveal[..reveal.IndexOf("\n    }\n", StringComparison.Ordinal)];
        Assert.StartsWith("    private void RevealAboutExpansionTarget(bool countStableCheck = false)\n    {\n", reveal, StringComparison.Ordinal);
        Assert.True(reveal.IndexOf("AppShutdown.HasBegun", StringComparison.Ordinal) < reveal.IndexOf("aboutRevealClock is null", StringComparison.Ordinal));
    }

    // The scroll to a new row waits for a pass of the layout, and the window can close in the meantime.
    [Theory]
    [InlineData("NetworksPage.xaml.cs", "Networks_CreatedRowShown", "NetworksList")]
    [InlineData("VolumesPage.xaml.cs", "Volumes_CreatedRowSelected", "VolumeList")]
    public void TheScrollToANewRowIsLateWork(string file, string handler, string list)
    {
        var code = SourceTree.ReadCode(Path.Combine("src", "PodWin.App", file)).ReplaceLineEndings("\n");
        var method = Regex.Match(code, $@"private void {handler}\(.*?\}}\)\);", RegexOptions.Singleline).Value;

        Assert.NotEmpty(method);
        Assert.Matches(
            $@"DispatcherQueue\.TryEnqueue\(Microsoft\.UI\.Dispatching\.DispatcherQueuePriority\.Low, \(\) =>\s*AppShutdown\.Run\({list}, \(\) =>",
            method);
        Assert.Contains($"{list}.ScrollIntoView(row);", method, StringComparison.Ordinal);
    }
}

using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using System.Xml.Linq;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// Pause stops showing events, not reading them (#342). Nothing here sleeps: the 50 ms flush window is a gate the
// test opens and closes, and every wait ends when the view model reports the change it waits for.
public sealed class SessionEventsPauseTests
{
    private static readonly RuntimeSession watched = new(44, "PodWin");

    [Fact]
    public async Task PauseKeepsReadingAndHoldsNewEventsOutOfTheList()
    {
        await using var watch = await Watch.StartedAsync();
        watch.Source.Publish(Event("start", "id-1"), Event("die", "id-2"), Event("stop", "id-3"));
        await watch.Source.ConsumedAsync(3);
        watch.View.Pause();

        watch.Source.Publish(Event("start", "id-4"), Event("die", "id-5"));
        await watch.Source.ConsumedAsync(5);

        Assert.Equal(["id-1", "id-2", "id-3"], watch.Identifiers());
        Assert.True(watch.View.IsPaused);
        Assert.Equal(2, watch.View.NewWhilePausedCount);
        Assert.Equal(1, watch.Source.ActiveReaders);
        Assert.True(watch.View.IsRunning);
        Assert.Equal("Resume (2 new)", watch.View.PauseButtonText);
    }

    [Fact]
    public async Task ResumeShowsTheHeldEventsInArrivalOrderAndClearsTheCount()
    {
        await using var watch = await Watch.StartedAsync();
        watch.Source.Publish(Event("create", "id-1"));
        await watch.Source.ConsumedAsync(1);
        watch.View.Pause();
        watch.Source.Publish(Event("start", "id-2"), Event("die", "id-3"), Event("destroy", "id-4"));
        await watch.Source.ConsumedAsync(4);

        watch.View.Resume();

        Assert.Equal(["id-1", "id-2", "id-3", "id-4"], watch.Identifiers());
        Assert.False(watch.View.IsPaused);
        Assert.Equal(0, watch.View.NewWhilePausedCount);
        Assert.Equal("Pause", watch.View.PauseButtonText);
        Assert.Equal(1, watch.Source.ActiveReaders);
        Assert.Equal(LocalizationTests.English.GetString("SessionEventsWatchingStatus"), watch.View.Status);
    }

    [Fact]
    public async Task PausedWithoutNewEventsShowsPlainResumeNotZeroNew()
    {
        await using var watch = await Watch.StartedAsync();

        watch.View.Pause();

        Assert.Equal("Resume", watch.View.PauseButtonText);
        Assert.Equal("", watch.View.PauseCountDescription);
        Assert.Equal(LocalizationTests.English.GetString("SessionEventsPausedStatus"), watch.View.Status);
        Assert.Equal(LocalizationTests.English.GetString("SessionEventsPausedEmpty"), watch.View.EmptyMessage);
    }

    [Fact]
    public async Task HeldEventsKeepTheBufferLimitAndTheDroppedOnesAreCounted()
    {
        await using var watch = await Watch.StartedAsync();
        watch.View.Pause();
        watch.Source.Publish(Enumerable.Range(0, 130).Select(index => Event("start", $"id-{index}")).ToArray());
        await watch.Source.ConsumedAsync(130);

        Assert.Empty(watch.View.Events);
        Assert.Equal(130, watch.View.NewWhilePausedCount);
        Assert.Equal(30, watch.View.DroppedWhilePausedCount);
        Assert.True(watch.View.HasPausedDropped);
        Assert.Equal("30 new events dropped.", watch.View.PausedDroppedSummary);
        Assert.Equal("30 new events were dropped. The list holds the 100 most recent events.",
            watch.View.PausedDroppedNote);
        // One short note stands beside the status, and the dropped events come first.
        Assert.False(watch.View.ShowsCapNotice);
        Assert.Equal("Resume (130 new)", watch.View.PauseButtonText);

        watch.View.Resume();

        Assert.Equal(SessionEventsViewModel.EventCapacity, watch.View.Events.Count);
        Assert.Equal("id-30", watch.View.Events[0].Identifier);
        Assert.Equal("id-129", watch.View.Events[^1].Identifier);
        Assert.True(watch.View.DiscardedOlderEvents);
        Assert.True(watch.View.ShowsCapNotice);
        Assert.Equal("Newest 100 events shown.", watch.View.CapSummary);
        Assert.False(watch.View.HasPausedDropped);
        Assert.Equal("", watch.View.PausedDroppedNote);
        Assert.Equal("", watch.View.PausedDroppedSummary);
    }

    [Fact]
    public async Task OneDroppedEventIsNamedInTheSingular()
    {
        await using var watch = await Watch.StartedAsync();
        watch.View.Pause();
        watch.Source.Publish(Enumerable.Range(0, 101).Select(index => Event("start", $"id-{index}")).ToArray());
        await watch.Source.ConsumedAsync(101);

        Assert.Equal(1, watch.View.DroppedWhilePausedCount);
        Assert.Equal("1 new event dropped.", watch.View.PausedDroppedSummary);
        Assert.Equal("1 new event was dropped. The list holds the 100 most recent events.",
            watch.View.PausedDroppedNote);
    }

    [Fact]
    public async Task NoDroppedNoteAppearsWhileTheHeldEventsStillFit()
    {
        await using var watch = await Watch.StartedAsync();
        watch.View.Pause();
        watch.Source.Publish(Enumerable.Range(0, SessionEventsViewModel.EventCapacity)
            .Select(index => Event("start", $"id-{index}")).ToArray());
        await watch.Source.ConsumedAsync(SessionEventsViewModel.EventCapacity);

        Assert.False(watch.View.HasPausedDropped);
        Assert.Equal("", watch.View.PausedDroppedNote);
        Assert.Equal(0, watch.View.DroppedWhilePausedCount);
    }

    [Fact]
    public async Task ResumeKeepsTheNewestRowsWhenShownAndHeldEventsTogetherExceedTheLimit()
    {
        await using var watch = await Watch.StartedAsync();
        watch.Source.Publish(Enumerable.Range(0, 60).Select(index => Event("start", $"shown-{index}")).ToArray());
        await watch.Source.ConsumedAsync(60);
        watch.View.Pause();
        watch.Source.Publish(Enumerable.Range(0, 100).Select(index => Event("die", $"held-{index}")).ToArray());
        await watch.Source.ConsumedAsync(160);

        watch.View.Resume();

        Assert.Equal(SessionEventsViewModel.EventCapacity, watch.View.Events.Count);
        Assert.Equal("held-0", watch.View.Events[0].Identifier);
        Assert.Equal("held-99", watch.View.Events[^1].Identifier);
        Assert.True(watch.View.DiscardedOlderEvents);
        Assert.False(watch.View.HasPausedDropped);
    }

    [Fact]
    public async Task LargeCountsUseTheNumberFormatOfTheCurrentCulture()
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        await using var watch = await Watch.StartedAsync();
        watch.View.Pause();
        watch.Source.Publish(Enumerable.Range(0, 1200).Select(index => Event("start", $"id-{index}")).ToArray());
        await watch.Source.ConsumedAsync(1200);

        Assert.Equal("Resume (1,200 new)", watch.View.PauseButtonText);
        Assert.Equal("1,200 new events since you paused.", watch.View.PauseCountDescription);
        Assert.Equal(1100, watch.View.DroppedWhilePausedCount);
    }

    [Fact]
    public async Task TheAccessibleNameNamesOnlyTheActionSoACountNeverReannouncesIt()
    {
        await using var watch = await Watch.StartedAsync();
        Assert.Equal("Pause", watch.View.PauseActionName);
        var changed = new List<string?>();
        watch.View.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        watch.View.Pause();
        Assert.Equal("Resume", watch.View.PauseActionName);
        changed.Clear();
        watch.Source.Publish(Event("start", "id-1"), Event("die", "id-2"), Event("stop", "id-3"));
        await watch.Source.ConsumedAsync(3);

        Assert.Equal("Resume", watch.View.PauseActionName);
        Assert.Equal("3 new events since you paused.", watch.View.PauseCountDescription);
        Assert.DoesNotContain(nameof(SessionEventsViewModel.PauseActionName), changed);
        Assert.Contains(nameof(SessionEventsViewModel.PauseButtonText), changed);
        Assert.Contains(nameof(SessionEventsViewModel.PauseCountDescription), changed);
    }

    [Fact]
    public async Task HeldEventsChangeNoLiveTextSoNothingIsAnnouncedPerEvent()
    {
        await using var watch = await Watch.StartedAsync();
        watch.View.Pause();
        var changed = new List<string?>();
        watch.View.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        watch.Source.Publish(Event("start", "id-1"), Event("die", "id-2"));
        await watch.Source.ConsumedAsync(2);

        Assert.DoesNotContain(nameof(SessionEventsViewModel.Status), changed);
        Assert.DoesNotContain(nameof(SessionEventsViewModel.EmptyMessage), changed);
        Assert.Equal(LocalizationTests.English.GetString("SessionEventsPausedStatus"), watch.View.Status);
    }

    [Fact]
    public async Task PausedStatusSurvivesTheFirstLiveNotification()
    {
        await using var watch = await Watch.StartedAsync();
        watch.View.Pause();

        // The stream reports Live only after its first event, which here arrives while paused.
        watch.Source.Publish(Event("start", "id-1"));
        await watch.Source.ConsumedAsync(1);

        Assert.Equal(LocalizationTests.English.GetString("SessionEventsPausedStatus"), watch.View.Status);
        Assert.True(watch.View.IsPaused);
        Assert.Empty(watch.View.Events);
    }

    [Fact]
    public async Task EventsAcceptedBeforePauseButFlushedAfterAreHeldNotShown()
    {
        await using var watch = await Watch.StartedAsync();
        watch.Gate.Close();
        watch.Source.Publish(Event("start", "id-1"), Event("die", "id-2"));
        await watch.Source.ConsumedAsync(2);

        watch.View.Pause();
        watch.Gate.Open();
        await watch.WaitForAsync(() => watch.View.NewWhilePausedCount == 2);

        Assert.Empty(watch.View.Events);
        Assert.Equal("Resume (2 new)", watch.View.PauseButtonText);
        watch.View.Resume();
        Assert.Equal(["id-1", "id-2"], watch.Identifiers());
    }

    [Fact]
    public async Task StoppingWhilePausedShowsEverythingThatWasRead()
    {
        await using var watch = await Watch.StartedAsync();
        watch.View.Pause();
        watch.Source.Publish(Event("start", "id-1"), Event("die", "id-2"));
        await watch.Source.ConsumedAsync(2);

        await watch.View.StopAsync();

        Assert.False(watch.View.IsPaused);
        Assert.False(watch.View.IsRunning);
        Assert.False(watch.View.CanPause);
        Assert.Equal(["id-1", "id-2"], watch.Identifiers());
        Assert.Equal(0, watch.View.NewWhilePausedCount);
        Assert.Equal(LocalizationTests.English.GetString("SessionEventsStoppedStatus"), watch.View.Status);
        Assert.Equal("Pause", watch.View.PauseButtonText);
    }

    [Fact]
    public async Task AnEndedStreamWhilePausedShowsTheHeldEventsAndSaysSo()
    {
        await using var watch = await Watch.StartedAsync();
        watch.View.Pause();
        watch.Source.Publish(Event("start", "id-1"));
        await watch.Source.ConsumedAsync(1);

        watch.Source.End();
        await watch.WaitForAsync(() => !watch.View.IsRunning);

        Assert.False(watch.View.IsPaused);
        Assert.Equal(["id-1"], watch.Identifiers());
        Assert.Equal(LocalizationTests.English.GetString("SessionEventsEndedStatus"), watch.View.Status);
        Assert.True(watch.View.IsStreamWarningVisible);
    }

    [Fact]
    public async Task AnEndedStreamWhilePausedWithoutEventsRestoresTheWatchingText()
    {
        await using var watch = await Watch.StartedAsync();
        watch.View.Pause();

        watch.Source.End();
        await watch.WaitForAsync(() => !watch.View.IsRunning);

        Assert.False(watch.View.IsPaused);
        Assert.Empty(watch.View.Events);
        Assert.Equal(LocalizationTests.English.GetString("SessionEventsWatchingEmpty"), watch.View.EmptyMessage);
    }

    [Fact]
    public async Task ASwitchToAnotherSessionWhilePausedEndsThePauseAndShowsTheHeldEvents()
    {
        await using var watch = await Watch.StartedAsync();
        watch.View.Pause();
        watch.Source.Publish(Event("start", "id-1"));
        await watch.Source.ConsumedAsync(1);

        await watch.View.TargetChangedAsync();

        Assert.False(watch.View.IsPaused);
        Assert.Equal(["id-1"], watch.Identifiers());
        Assert.Equal(LocalizationTests.English.GetString("SessionEventsDisconnectedStatus"), watch.View.Status);
        Assert.True(watch.View.IsStreamWarningVisible);
    }

    [Fact]
    public async Task APauseIsRefusedWhenNoWatchIsRunningAndResumeDoesNothingUnpaused()
    {
        var source = new ChannelSource();
        await using var view = new SessionEventsViewModel(
            watched, source, LocalizationTests.English, action => action());

        view.Pause();
        view.Resume();
        view.TogglePause();

        Assert.False(view.CanPause);
        Assert.False(view.IsPaused);
        Assert.Equal("Pause", view.PauseButtonText);
        Assert.Equal(0, source.ActiveReaders);
    }

    [Fact]
    public async Task PausingAgainKeepsTheCountAndDoesNotResetTheHeldEvents()
    {
        await using var watch = await Watch.StartedAsync();
        watch.View.Pause();
        watch.Source.Publish(Event("start", "id-1"), Event("die", "id-2"));
        await watch.Source.ConsumedAsync(2);

        watch.View.Pause();

        Assert.Equal(2, watch.View.NewWhilePausedCount);
        watch.View.Resume();
        Assert.Equal(["id-1", "id-2"], watch.Identifiers());
    }

    [Fact]
    public async Task TheToggleAlternatesBetweenPauseAndResume()
    {
        await using var watch = await Watch.StartedAsync();

        watch.View.TogglePause();
        Assert.True(watch.View.IsPaused);
        watch.View.TogglePause();
        Assert.False(watch.View.IsPaused);
        watch.View.TogglePause();
        Assert.True(watch.View.IsPaused);
    }

    [Fact]
    public async Task AFreshWatchStartsWithoutAnyPauseState()
    {
        await using var watch = await Watch.StartedAsync();
        watch.View.Pause();
        watch.Source.Publish(Enumerable.Range(0, 120).Select(index => Event("start", $"id-{index}")).ToArray());
        await watch.Source.ConsumedAsync(120);
        await watch.View.StopAsync();

        Assert.True(await watch.View.StartAsync(watched));

        Assert.False(watch.View.IsPaused);
        Assert.Equal(0, watch.View.NewWhilePausedCount);
        Assert.Equal(0, watch.View.DroppedWhilePausedCount);
        Assert.Empty(watch.View.Events);
        Assert.Equal("Pause", watch.View.PauseButtonText);
    }

    [Fact]
    public async Task CopyEventsCopiesOnlyWhatIsShownWhilePaused()
    {
        await using var watch = await Watch.StartedAsync();
        watch.Source.Publish(Event("start", "id-1"));
        await watch.Source.ConsumedAsync(1);
        watch.View.Pause();
        watch.Source.Publish(Event("die", "id-2"));
        await watch.Source.ConsumedAsync(2);
        var clipboard = new RecordingClipboard();

        Assert.True(watch.View.CopyEvents(clipboard));

        Assert.Contains("id-1", clipboard.Text);
        Assert.DoesNotContain("id-2", clipboard.Text);
        Assert.Equal(ClipboardWriteOptions.Private, clipboard.Options);
    }

    [Fact]
    public void EveryImageActionOfTheStreamParsesWithItsWslcShape()
    {
        var events = Fixture("events-image-3.1.0.json").Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(WslcJson.ParseEvent).ToArray();

        Assert.Equal(["pull", "tag", "push", "save", "load", "import", "untag", "delete", "prune"],
            events.Select(value => value.Action));
        Assert.All(events, value =>
        {
            Assert.Equal("image", value.Type);
            Assert.Equal(value.Action, value.AdditionalFields["status"].GetString());
        });
        // WSLc adds "id" only when the actor ID is not empty. Only prune has none.
        Assert.All(events.Take(8), value =>
            Assert.Equal(value.Actor.ID, value.AdditionalFields["id"].GetString()));
        Assert.Matches("^sha256:[0-9a-f]{64}$", events[1].Actor.ID);
        Assert.Matches("^sha256:[0-9a-f]{64}$", events[4].Actor.ID);
        Assert.Matches("^sha256:[0-9a-f]{64}$", events[5].Actor.ID);
        Assert.Equal("", events[8].Actor.ID);
        Assert.False(events[8].AdditionalFields.ContainsKey("id"));
    }

    [Fact]
    public async Task ImageEventsAndAnUnknownKindReachTheListAsTheyAreFromTheFixtures()
    {
        await using var watch = await Watch.StartedAsync();
        var image = Fixture("events-image-3.1.0.json").Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        var unknown = Fixture("events.json").Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)[^1];
        var events = image.Append(unknown).Select(WslcJson.ParseEvent).ToArray();

        watch.Source.Publish(events);
        await watch.Source.ConsumedAsync(events.Length);

        Assert.Equal(10, watch.View.Events.Count);
        Assert.Equal(events.Select(value => (value.Type, value.Action, value.Actor.ID)),
            watch.View.Events.Select(row => (row.ResourceType, row.Action, row.Identifier)));
        Assert.Equal("future-kind", watch.View.Events[^1].ResourceType);
        Assert.False(watch.View.IsStreamWarningVisible);
        Assert.True(watch.View.IsRunning);
        // A row without an identifier still has a name a screen reader can say.
        var pruneName = SessionEventsViewModel.RowAccessibleName(watch.View.Events[8], LocalizationTests.English);
        Assert.Contains("Not reported", pruneName);
        Assert.Contains("image prune", pruneName);
    }

    [Fact]
    public void TheDialogOffersPauseWithoutAnyLiveTextOfItsOwn()
    {
        var dialog = LabelInNameContractTests.LoadSources()["SessionEventsDialog.xaml"];
        var xamlNamespace = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml");
        const string automationId = "AutomationProperties.AutomationId";

        var pause = Assert.Single(dialog.Descendants(), element => (string?)element.Attribute(automationId) == "SessionEventsPause");
        Assert.Equal("Button", pause.Name.LocalName);
        Assert.Null(pause.Attribute(xamlNamespace + "Uid"));
        Assert.Equal("{x:Bind ViewModel.PauseActionName, Mode=OneWay}", (string?)pause.Attribute("AutomationProperties.Name"));
        Assert.Equal("{x:Bind ViewModel.PauseCountDescription, Mode=OneWay}",
            (string?)pause.Attribute("AutomationProperties.FullDescription"));
        Assert.Null(pause.Attribute("AutomationProperties.LiveSetting"));
        Assert.Contains("ViewModel.CanPause", (string?)pause.Attribute("Visibility"));
        Assert.Contains(pause.Descendants(), element =>
            (string?)element.Attribute("Text") == "{x:Bind ViewModel.PauseButtonText, Mode=OneWay}");

        var dropped = Assert.Single(dialog.Descendants(), element => (string?)element.Attribute(automationId) == "SessionEventsPausedDropped");
        Assert.Null(dropped.Attribute("AutomationProperties.LiveSetting"));
        Assert.Contains("ViewModel.PausedDroppedSummary", (string?)dropped.Attribute("Text"));
        // The fact stays beside the status. Only the reason is behind Details.
        Assert.DoesNotContain(dropped.Ancestors(), element => element.Name.LocalName == "Expander");
        // The warning of a broken stream takes the place of the status line. The notes must not go with it.
        var cap = Assert.Single(dialog.Descendants(), element => (string?)element.Attribute(automationId) == "SessionEventsCapNotice");
        Assert.All(new[] { dropped, cap }, note => Assert.DoesNotContain(note.Ancestors(), element =>
            ((string?)element.Attribute("Visibility"))?.Contains("IsStreamWarningVisible", StringComparison.Ordinal) == true));
        var reason = Assert.Single(dialog.Descendants(), element =>
            (string?)element.Attribute(automationId) == "SessionEventsPausedDroppedDetails");
        Assert.Contains("ViewModel.PausedDroppedNote", (string?)reason.Attribute("Text"));
        Assert.Contains(reason.Ancestors(), element => (string?)element.Attribute(automationId) == "SessionEventsDetails");

        // Pause is said by the status line that the dialog already has, through the shared helper that reads a change once.
        // The warning that replaces the line while the stream is broken is a bar with its own live setting, and the note
        // about the cap is plain text. Nothing of the pause button's own is live.
        var status = Assert.Single(dialog.Descendants(), element => (string?)element.Attribute(automationId) == "SessionEventsStatus");
        Assert.Equal("Polite", LiveRegionSource.Announces(status));
        Assert.Null(status.Attribute("AutomationProperties.LiveSetting"));
        Assert.Equal("{x:Bind ViewModel.Status, Mode=OneWay}", (string?)status.Attribute("Text"));
        Assert.Equal(
            ["SessionEventsStatus"],
            dialog.Descendants().Where(element => LiveRegionSource.Announces(element) is not null)
                .Select(element => (string?)element.Attribute(automationId) ?? "(no AutomationId)"));
        var live = dialog.Descendants()
            .Where(element => element.Attribute("AutomationProperties.LiveSetting") is not null)
            .Select(element => (string?)element.Attribute(automationId) ?? "(no AutomationId)")
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(["SessionEventsStreamWarning"], live);
    }

    private static string Fixture(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    private static RuntimeEvent Event(string action, string identifier, string type = "container") => new()
    {
        Type = type,
        Action = action,
        Actor = new RuntimeEventActor { ID = identifier, Attributes = [] },
        Scope = "local",
        Time = 0,
        TimeNano = 0
    };

    private sealed class Watch : IAsyncDisposable
    {
        private Watch(FlushGate gate, ChannelSource source)
        {
            Gate = gate;
            Source = source;
            View = new SessionEventsViewModel(
                watched, source, LocalizationTests.English, action => action(),
                static () => new(TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(1)),
                gate.Delay);
        }

        public FlushGate Gate { get; }
        public ChannelSource Source { get; }
        public SessionEventsViewModel View { get; }

        public static async Task<Watch> StartedAsync()
        {
            var watch = new Watch(new FlushGate(), new ChannelSource());
            Assert.True(await watch.View.StartAsync(watched));
            return watch;
        }

        public string[] Identifiers() => View.Events.Select(row => row.Identifier).ToArray();

        public async Task WaitForAsync(Func<bool> condition)
        {
            var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void Check()
            {
                if (condition())
                    reached.TrySetResult();
            }
            PropertyChangedEventHandler propertyChanged = (_, _) => Check();
            NotifyCollectionChangedEventHandler collectionChanged = (_, _) => Check();
            View.PropertyChanged += propertyChanged;
            View.Events.CollectionChanged += collectionChanged;
            try
            {
                Check();
                await reached.Task.WaitAsync(TimeSpan.FromSeconds(10));
            }
            finally
            {
                View.PropertyChanged -= propertyChanged;
                View.Events.CollectionChanged -= collectionChanged;
            }
        }

        public async ValueTask DisposeAsync()
        {
            Gate.Open();
            await View.DisposeAsync();
        }
    }

    // The view model waits 50 ms before it shows accepted events. The test decides when that window ends.
    private sealed class FlushGate
    {
        private readonly object sync = new();
        private List<TaskCompletionSource> waiting = [];
        private bool open = true;

        public Task Delay(TimeSpan window, CancellationToken cancellationToken)
        {
            lock (sync)
            {
                if (open)
                    return Task.CompletedTask;
                var waiter = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                cancellationToken.Register(() => waiter.TrySetCanceled(cancellationToken));
                waiting.Add(waiter);
                return waiter.Task;
            }
        }

        public void Close()
        {
            lock (sync)
                open = false;
        }

        public void Open()
        {
            List<TaskCompletionSource> ready;
            lock (sync)
            {
                open = true;
                ready = waiting;
                waiting = [];
            }
            foreach (var waiter in ready)
                waiter.TrySetResult();
        }
    }

    private sealed class ChannelSource : IRuntimeEventSource
    {
        private readonly Channel<RuntimeEvent> events = Channel.CreateUnbounded<RuntimeEvent>();
        private readonly object sync = new();
        private TaskCompletionSource changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int consumed;
        private int activeReaders;

        public int ActiveReaders => Volatile.Read(ref activeReaders);

        public async IAsyncEnumerable<RuntimeEvent> SubscribeAsync(
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref activeReaders);
            try
            {
                await foreach (var item in events.Reader.ReadAllAsync(cancellationToken))
                {
                    yield return item;
                    MarkConsumed();
                }
            }
            finally { Interlocked.Decrement(ref activeReaders); }
        }

        public void Publish(params RuntimeEvent[] items)
        {
            foreach (var item in items)
                events.Writer.TryWrite(item);
        }

        public void End() => events.Writer.TryComplete();

        // An event counts as consumed once the view model has finished handling it.
        public async Task ConsumedAsync(int expected)
        {
            while (true)
            {
                Task wait;
                lock (sync)
                {
                    if (consumed >= expected)
                        return;
                    wait = changed.Task;
                }
                await wait.WaitAsync(TimeSpan.FromSeconds(10));
            }
        }

        private void MarkConsumed()
        {
            TaskCompletionSource previous;
            lock (sync)
            {
                consumed++;
                previous = changed;
                changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
            }
            previous.TrySetResult();
        }
    }

    private sealed class RecordingClipboard : IClipboardTextWriter
    {
        public string Text { get; private set; } = "";
        public ClipboardWriteOptions Options { get; private set; }

        public bool TrySetText(string text, ClipboardWriteOptions options)
        {
            Text = text;
            Options = options;
            return true;
        }
    }
}

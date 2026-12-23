using System.ComponentModel;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

internal sealed class ManualClock : TimeProvider
{
    private DateTimeOffset now = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => now;

    // Code that measures a span with the timestamp, as the dialog gate does, reads the same time as the lines.
    public override long GetTimestamp() => now.UtcTicks;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public void Advance(TimeSpan amount) => now += amount;

    public void Set(DateTimeOffset value) => now = value;
}

internal sealed record Heard(TimeSpan At, string Line, string Text);

/// <summary>
/// A window with status lines, a clock and nothing else. Each line is a real <see cref="LiveLine"/> that asks this stage
/// the questions that WinUI answers in the app. Tests change what the lines show the way a binding does, move the
/// clock, and read what was said and when. The first line to ask for a dialog gets the answer that the test gave.
/// </summary>
internal sealed class Stage
{
    private readonly List<StageLine> lines = [];
    private readonly DateTimeOffset started;

    public Stage()
    {
        started = Clock.GetUtcNow();
    }

    public ManualClock Clock { get; } = new();

    public IReadOnlyList<StageLine> Lines => lines;

    /// <summary>A dialog is open over the window.</summary>
    public bool DialogIsOpen { get; set; }

    /// <summary>
    /// What the lines are told about dialogs instead of <see cref="DialogIsOpen"/>, asked each time that a line looks. A test
    /// sets it to the answer that the app gives, which comes from a real dialog tracker.
    /// </summary>
    public Func<bool>? DialogProbe { get; set; }

    /// <summary>The open dialog gives the result of what finished behind it, as the result of a Run does.</summary>
    public bool DialogGivesResult { get; set; }

    /// <summary>
    /// The window is closing for good, as <c>AppShutdown.HasBegun</c> says. Its elements answer nothing from then on:
    /// each of them raises the error that WinUI raises, and the test counts every time that one is asked.
    /// </summary>
    public bool WindowIsClosing { get; private set; }

    /// <summary>How many times a line asked an element of the closing window for anything. It must stay zero.</summary>
    public int TouchesAfterClose { get; private set; }

    public void CloseWindow() => WindowIsClosing = true;

    internal T Ask<T>(Func<T> answer)
    {
        if (WindowIsClosing)
        {
            TouchesAfterClose++;
            throw new InvalidOperationException("The object has been closed.");
        }
        return answer();
    }

    public List<Heard> Heard { get; } = [];

    public IEnumerable<string> HeardLines => Heard.Select(item => item.Line);

    public StageLine Add(
        string name, Func<string> text, Func<bool>? visible = null, string subject = "", IPageVoices? page = null,
        Func<string>? phase = null, bool insideDialog = false, Func<bool>? parent = null)
    {
        var line = new StageLine(
            this, name, text, visible ?? (() => true), subject, page, phase ?? (() => ""), insideDialog,
            parent ?? (() => true));
        lines.Add(line);
        return line;
    }

    /// <summary>The lines load, as they do when their page opens. What they show now is not news.</summary>
    public void Load()
    {
        foreach (var line in lines)
        {
            // The attached property is set while the page is parsed and the line is not loaded yet.
            line.IsLoaded = false;
            line.Line.Enable(true);
            line.IsLoaded = true;
            line.Line.Loaded();
        }
    }

    /// <summary>Something on screen changed. Every line looks again, and only those that changed react.</summary>
    public void Changed()
    {
        foreach (var line in lines)
            line.Line.Changed();
    }

    /// <summary>Every change that this source reports reaches the lines, as a binding would deliver it.</summary>
    public void Watch(INotifyPropertyChanged source) => source.PropertyChanged += (_, _) => Changed();

    /// <summary>
    /// A result banner is a voice too. It speaks when it opens and when its result changes while it is open, and
    /// every change of the banner reaches the lines.
    /// </summary>
    public void Watch(OutcomeBannerViewModel outcome, string name = "Banner")
    {
        var wasOpen = outcome.IsOpen;
        outcome.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(OutcomeBannerViewModel.Current))
            {
                if (outcome.IsOpen && !wasOpen)
                    Heard.Add(new(Elapsed, name, outcome.Title));
                wasOpen = outcome.IsOpen;
            }
            Changed();
        };
        outcome.OpenResultChanged += (_, _) => Heard.Add(new(Elapsed, name, outcome.Title));
    }

    public void Advance(TimeSpan span)
    {
        var end = Clock.GetUtcNow() + span;
        while (lines.Where(line => line.Due is not null).MinBy(line => line.Due) is { Due: { } due } next && due <= end)
        {
            Clock.Set(due);
            next.Line.Tick();
        }
        Clock.Set(end);
    }

    internal TimeSpan Elapsed => Clock.GetUtcNow() - started;
}

internal sealed class StageLine : ILiveLineHost, IPauseTimer
{
    private readonly Stage stage;
    private readonly Func<string> text;
    private readonly Func<bool> visible;
    private readonly Func<string> phase;
    private readonly string subject;
    private readonly IPageVoices? page;
    private readonly bool insideDialog;
    private readonly Func<bool> parentVisible;
    private bool isLoaded = true;
    private bool hasHeight = true;

    public StageLine(
        Stage stage, string name, Func<string> text, Func<bool> visible, string subject, IPageVoices? page,
        Func<string> phase, bool insideDialog, Func<bool> parentVisible)
    {
        this.stage = stage;
        Name = name;
        this.text = text;
        this.visible = visible;
        this.phase = phase;
        this.insideDialog = insideDialog;
        this.parentVisible = parentVisible;
        this.subject = subject;
        this.page = page;
        Line = new LiveLine(this, this, stage.Clock);
    }

    public string Name { get; }

    public LiveLine Line { get; }

    public DateTimeOffset? Due { get; private set; }

    public bool IsRunning => Due is not null;

    /// <summary>How many places listen for a change. It is one while the line is attached and none after.</summary>
    public int Observers { get; private set; }

    /// <summary>
    /// What the element does when the platform asks it to lay itself out or to raise the event. A test sets it to close the
    /// window right there, at the worst moment, and to fail as an element of a closed window does.
    /// </summary>
    public Action? WhenLayoutIsUpdated { get; set; }

    public Action? WhenRaised { get; set; }

    public bool IsLoaded
    {
        get => stage.Ask(() => isLoaded);
        set => isLoaded = value;
    }

    public bool HasHeight
    {
        get => stage.Ask(() => hasHeight);
        set => hasHeight = value;
    }

    /// <summary>The visibility of the parents, nearest first.</summary>
    public List<bool> ParentsVisible { get; } = [];

    public string Text => stage.Ask(text);

    public string Phase => stage.Ask(phase);

    public string Subject => stage.Ask(() => subject);

    public IPageVoices? Page => stage.Ask(() => page);

    public bool IsVisible => stage.Ask(visible);

    public bool WindowIsClosing => stage.WindowIsClosing;

    public bool IsInsideDialog => stage.Ask(() => insideDialog);

    public bool DialogIsOpen => stage.Ask(() => stage.DialogProbe?.Invoke() ?? stage.DialogIsOpen);

    public bool DialogGivesResult => stage.Ask(() => stage.DialogGivesResult);

    public IEnumerable<bool> VisibleSelfAndParents()
    {
        yield return IsVisible;
        yield return stage.Ask(parentVisible);
        foreach (var parent in ParentsVisible)
            yield return parent;
    }

    public void Observe() => stage.Ask(() => ++Observers);

    public void StopObserving() => stage.Ask(() => Observers = 0);

    public void UpdateLayout() => stage.Ask(() =>
    {
        WhenLayoutIsUpdated?.Invoke();
        return 0;
    });

    public void Raise() => stage.Ask(() =>
    {
        WhenRaised?.Invoke();
        stage.Heard.Add(new(stage.Elapsed, Name, Text));
        return 0;
    });

    public void Start(TimeSpan delay) => Due = stage.Clock.GetUtcNow() + delay;

    public void Cancel() => Due = null;
}

namespace PodWin.Presentation;

/// <summary>What a status line needs from the element that shows it. The element is WinUI, so it stays behind this.</summary>
public interface ILiveLineHost
{
    string Text { get; }

    /// <summary>The step that the line is in, or empty when the text itself is what counts.</summary>
    string Phase { get; }

    /// <summary>Which kind of line this is, for <see cref="VoiceOrder"/>. Empty for a line that only a dialog covers.</summary>
    string Subject { get; }

    /// <summary>The page the line belongs to, when its read lines can be covered by that page's result or transfer.</summary>
    IPageVoices? Page { get; }

    /// <summary>The line's own visibility, not its parents'.</summary>
    bool IsVisible { get; }

    /// <summary>
    /// The line is in the live tree right now. The Loaded and Unloaded events arrive late and sometimes in the wrong
    /// order, so they say what happened, and this says what is true. It is false while the Loaded event of a line that
    /// just entered the tree is pending. WinUI keeps the parent and the XamlRoot of an element that leaves the tree, so
    /// neither says whether the line is still in it.
    /// </summary>
    bool IsLoaded { get; }

    /// <summary>The line has a size on screen.</summary>
    bool HasHeight { get; }

    /// <summary>
    /// The window is closing for good, so its elements answer nothing and whatever still runs for the line must touch none
    /// of them (see <see cref="LateWork"/>). It must never throw.
    /// </summary>
    bool WindowIsClosing { get; }

    /// <summary>The line is part of the open dialog.</summary>
    bool IsInsideDialog { get; }

    /// <summary>
    /// A dialog is open over the window, or the last one closed less than a pause ago: a dialog that opens another one
    /// leaves a moment with none open, and the line must not speak in it.
    /// </summary>
    bool DialogIsOpen { get; }

    /// <summary>The open dialog gives the result of what finished behind it, so the page's lines need not say it again.</summary>
    bool DialogGivesResult { get; }

    /// <summary>The visibility of the line and of each of its parents, starting with the line.</summary>
    IEnumerable<bool> VisibleSelfAndParents();

    /// <summary>Starts calling <see cref="LiveLine.Changed"/> when the text, the step or the visibility changes.</summary>
    void Observe();

    void StopObserving();

    void UpdateLayout();

    /// <summary>Tells assistive technology that the line changed.</summary>
    void Raise();
}

/// <summary>A timer that runs once each time it starts.</summary>
public interface IPauseTimer
{
    void Start(TimeSpan delay);

    void Cancel();
}

/// <summary>
/// One status line, from the moment it loads to the moment it unloads. It decides nothing about the screen: it asks
/// its <see cref="ILiveLineHost"/>, lets <see cref="StatusLineAnnouncement"/> time the pause, and asks
/// <see cref="VoiceOrder"/> whether a louder voice speaks for the line. It listens only while the line is loaded. Every
/// way in is work that an event or the timer delivers, possibly late, so each one runs as <see cref="LateWork"/>: when
/// the window is closing the line touches nothing and the timer stops.
/// </summary>
public sealed class LiveLine
{
    private readonly ILiveLineHost host;
    private readonly IPauseTimer timer;
    private readonly StatusLineAnnouncement announcement;
    private bool enabled;
    private bool attached;

    public LiveLine(ILiveLineHost host, IPauseTimer timer, TimeProvider clock)
    {
        this.host = host;
        this.timer = timer;
        announcement = new StatusLineAnnouncement(clock);
    }

    /// <summary>The line listens and the timer may run.</summary>
    public bool IsAttached => attached;

    /// <summary>The line was told to announce, or not to.</summary>
    public void Enable(bool value) => Guarded(() =>
    {
        enabled = value;
        if (!enabled)
            Detach();
        else if (host.IsLoaded)
            Attach();
    });

    public void Loaded() => Guarded(() =>
    {
        if (enabled)
            Attach();
    });

    // A late Unloaded can arrive after the line has already gone back into the tree. It would silence a line that is on
    // screen, so it counts only when the line is really out.
    public void Unloaded() => Guarded(() =>
    {
        if (!host.IsLoaded)
            Detach();
    });

    /// <summary>The line is about to show this text and the person has already heard it from somewhere else.</summary>
    public void Quiet(string text) => announcement.Quiet(text, host.Phase);

    /// <summary>
    /// The person asked for what this line reports, such as a read of its list. The next text that it settles on is read,
    /// also when it is the same as the one that was read last. The confirmation lasts as long as the request: see
    /// <see cref="EndConfirm"/>.
    /// </summary>
    public void Confirm() => announcement.ConfirmNext();

    /// <summary>The request ended. A confirmation that no read used is dropped.</summary>
    public void EndConfirm() => announcement.EndConfirm();

    public void Changed() => Guarded(() =>
    {
        if (!attached)
            return;
        switch (announcement.Change(host.Text, host.Phase, host.IsVisible))
        {
            case StatusLineWait.Start:
                timer.Start(StatusLineAnnouncement.Pause);
                break;
            case StatusLineWait.Stop:
                timer.Cancel();
                break;
        }
    });

    /// <summary>The pause ended.</summary>
    public void Tick() => Guarded(() =>
    {
        timer.Cancel();
        if (!attached)
            return;
        var onScreen = IsOnScreen();
        if (onScreen)
            host.UpdateLayout();
        var cover = VoiceOrder.Cover(
            host.Subject, host.Page, host.DialogIsOpen, host.DialogGivesResult, host.IsInsideDialog);
        switch (announcement.Settle(onScreen, onScreen && host.HasHeight, cover, out var wait))
        {
            case StatusLineStep.Wait:
                timer.Start(wait);
                break;
            case StatusLineStep.Announce:
                host.Raise();
                break;
        }
    });

    // The window can close between any two steps, and an element answers "The object has been closed" from then on. A
    // closing window gets no work, and the timer that delivers it stops. Any other failure is a fault and goes on.
    private void Guarded(Action work) => LateWork.Run(() => host.WindowIsClosing, () => true, work, timer.Cancel);

    private void Attach()
    {
        if (attached)
            return;
        attached = true;
        announcement.Open(host.Text, host.Phase, host.IsVisible);
        host.Observe();
    }

    private void Detach()
    {
        if (!attached)
            return;
        attached = false;
        host.StopObserving();
        announcement.Close();
        timer.Cancel();
    }

    // A line in a tab or section that isn't shown is not on screen, even though it is loaded.
    private bool IsOnScreen() => host.IsLoaded && host.VisibleSelfAndParents().All(visible => visible);
}

namespace PodWin.Presentation;

internal sealed class DialogPresentationTracker
{
    private static readonly TimeSpan pollInterval = TimeSpan.FromMilliseconds(10);
    private int closeSealed;
    private ActivePresentation? active;
    private Func<bool>? canShow;

    public DialogPresentationTracker()
        : this(new DialogGate())
    {
    }

    internal DialogPresentationTracker(DialogGate gate) =>
        Gate = gate ?? throw new ArgumentNullException(nameof(gate));

    public DialogGate Gate { get; }

    public bool IsActive => Gate.IsActive || Volatile.Read(ref active) is not null;

    /// <summary>
    /// A dialog is open, or the last one closed less than <paramref name="grace"/> ago. A voice that waits for a dialog
    /// asks this, so that it does not speak into the dialog that another dialog opens right after it.
    /// </summary>
    public bool IsActiveWithin(TimeSpan grace) => IsActive || Gate.IsActiveWithin(grace);

    /// <summary>The dialog on screen gives the result of what finished behind it.</summary>
    public bool ActiveGivesResult => Volatile.Read(ref active)?.GivesResult == true;

    public void RegisterWindowLifecycle(Func<bool> callback) => canShow = callback;

    public void Seal() => Volatile.Write(ref closeSealed, 1);

    public ActivePresentation Begin(
        Func<bool> isAttached, Action hide, Func<Action, bool> post, bool closeConsent = false,
        bool givesResult = false)
    {
        var presentation = new ActivePresentation(isAttached, hide, post) { GivesResult = givesResult };
        if (Interlocked.CompareExchange(ref active, presentation, null) is not null)
            throw new InvalidOperationException("Only one ContentDialog can be active per XamlRoot.");
        presentation.SetOwner(this, closeConsent);
        return presentation;
    }

    public async Task HideActiveAndWaitAsync(TimeSpan timeout)
    {
        Seal();
        using var cancellation = new CancellationTokenSource(timeout);
        try
        {
            while (IsActive)
            {
                Volatile.Read(ref active)?.RequestHide();
                await Task.Delay(pollInterval, cancellation.Token);
            }
        }
        catch (OperationCanceledException)
        {
            throw new TimeoutException("The active ContentDialog did not finish closing.");
        }
    }

    public void Resume() => Volatile.Write(ref closeSealed, 0);

    private bool CanShow(bool closeConsent) =>
        (Volatile.Read(ref closeSealed) == 0 || closeConsent) &&
        (canShow?.Invoke() ?? true);

    internal sealed class ActivePresentation : IDisposable
    {
        private readonly Func<bool> isAttached;
        private readonly Action hide;
        private readonly Func<Action, bool> post;
        private DialogPresentationTracker? owner;
        private bool closeConsent;
        private int hideRequested;

        internal ActivePresentation(Func<bool> isAttached, Action hide, Func<Action, bool> post)
        {
            this.isAttached = isAttached;
            this.hide = hide;
            this.post = post;
        }

        internal bool GivesResult { get; init; }

        internal void SetOwner(DialogPresentationTracker tracker, bool consent)
        {
            owner = tracker;
            closeConsent = consent;
        }

        public bool CanShow =>
            Volatile.Read(ref hideRequested) == 0 &&
            owner?.CanShow(closeConsent) == true &&
            isAttached();

        public void RequestHide()
        {
            Volatile.Write(ref hideRequested, 1);
            post(() =>
            {
                if (isAttached())
                    hide();
            });
        }

        public void Dispose() =>
            Interlocked.CompareExchange(ref owner!.active, null, this);
    }
}

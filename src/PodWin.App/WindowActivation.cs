namespace PodWin.App;

internal sealed class WindowActivation
{
    private readonly object gate = new();
    private Func<Action, bool>? enqueue;
    private Action? activate;
    private bool ready;
    private bool queued;
    private bool closed;

    internal bool Request()
    {
        lock (gate)
        {
            if (closed)
                return false;
            if (!ready)
                return true;
        }
        return Queue();
    }

    internal void Attach(Func<Action, bool> dispatcher, Action activateWindow)
    {
        lock (gate)
        {
            if (closed || enqueue is not null)
                throw new InvalidOperationException("The activation window is already attached or closed.");
            enqueue = dispatcher;
            activate = activateWindow;
        }
    }

    internal bool MarkReady()
    {
        lock (gate)
        {
            if (closed)
                return false;
            if (enqueue is null)
                throw new InvalidOperationException("The activation window is not attached.");
            if (ready)
                throw new InvalidOperationException("The activation window is already ready.");
            ready = true;
            // Preserve the launch's foreground grant while coalescing redirects received before readiness.
            activate!();
        }
        return true;
    }

    internal void Close()
    {
        lock (gate)
        {
            closed = true;
            queued = false;
            enqueue = null;
            activate = null;
        }
    }

    private bool Queue()
    {
        Func<Action, bool> dispatch;
        lock (gate)
        {
            if (closed)
                return false;
            if (enqueue is null)
                throw new InvalidOperationException("The activation window is not attached.");
            if (queued)
                return true;
            queued = true;
            dispatch = enqueue;
        }
        if (dispatch(Run))
            return true;
        lock (gate)
            queued = false;
        return false;
    }

    private void Run()
    {
        try
        {
            Action? action;
            lock (gate)
                action = closed ? null : activate;
            action?.Invoke();
        }
        finally
        {
            lock (gate)
                queued = false;
        }
    }
}

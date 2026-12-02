using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.App;

internal enum WindowCloseNotice { Deferred, Closing, ConsentUnavailable, Failed, Cleared }

internal interface IWindowCloseHost
{
    bool IsBusy { get; }
    bool HasActiveDialog { get; }
    Task HideActiveDialogAndWaitAsync();
    Task<bool?> ConfirmExitAsync(RuntimeSession target);
    Task<bool?> ConfirmUnknownExitAsync(SessionCreationRequest request);
    Task BeginTeardownAsync();
    void ShowNotice(WindowCloseNotice notice);
    void CloseStateChanged();
    void CloseWindow();
    bool Post(Action action);
}

// Ends a close request in exit or an explained state without time-boxing owner work.
internal sealed class WindowCloseCoordinator(IWindowCloseHost host, OwnedSessionService ownedSession,
    AppServiceLifetime lifetime, LocalDiagnostics diagnostics, TimeSpan? slowNoticeDelay = null)
{
    private readonly TimeSpan slowDelay = slowNoticeDelay ?? TimeSpan.FromSeconds(3);
    private bool running;
    private bool deferred;
    private bool tearingDown;
    private bool complete;
    private bool closeDispatchPending;
    private bool dialogClosePending;
    private bool closeConsentActive;
    private bool closeConsentClosing;
    private RuntimeSession? confirmedTarget;
    private SessionCreationRequest? confirmedUnknownRequest;
#if PODWIN_UI_SMOKE
    private const int nativeSmokeShutdownEventLimit = 12;
    private readonly Queue<DiagnosticEvent> nativeSmokeShutdownEvents = [];
    private int nativeSmokeRequestCloseCalls;

    internal event Action? NativeSmokeStateChanged;

    internal string NativeSmokeState
    {
        get
        {
            lock (nativeSmokeShutdownEvents)
            {
                return FormattableString.Invariant(
                    $"Running={running},Deferred={deferred},TearingDown={tearingDown},Complete={complete},DispatchPending={closeDispatchPending},ConsentActive={closeConsentActive},ConsentClosing={closeConsentClosing},RequestCloseCalls={Volatile.Read(ref nativeSmokeRequestCloseCalls)},ShutdownEvents={string.Join('>', nativeSmokeShutdownEvents)}");
            }
        }
    }
#endif

    internal bool IsActive =>
        !complete && (running || deferred || tearingDown || closeDispatchPending || dialogClosePending);
    internal Task Completion { get; private set; } = Task.CompletedTask;

    internal bool RequestClose()
    {
        if (!RecordCloseRequest())
            return false;
        StartClose();
        return true;
    }

    internal bool RequestCloseFromWindow()
    {
        if (!RecordCloseRequest())
            return false;
        if (running)
        {
            if (closeConsentActive && closeConsentClosing)
                QueueCloseAfterConsent();
        }
        else if (host.HasActiveDialog)
            HideDialogAndScheduleClose();
        else
            ScheduleClose();
        return true;
    }

    internal void NotifyCloseConsentClosing()
    {
        if (!closeConsentActive)
            return;
        closeConsentClosing = true;
#if PODWIN_UI_SMOKE
        NotifyNativeSmokeStateChanged();
#endif
    }

    internal void NotifyIdle()
    {
        if (deferred && !running && !host.IsBusy)
            host.Post(Resume);
    }

    internal void MarkClosed()
    {
        complete = true;
        closeDispatchPending = false;
#if PODWIN_UI_SMOKE
        NotifyNativeSmokeStateChanged();
#endif
    }

    private void Resume()
    {
        if (!deferred || running || complete || host.IsBusy)
            return;
        deferred = false;
#if PODWIN_UI_SMOKE
        RecordNativeSmokeShutdownEvent(DiagnosticEvent.ShutdownResumed);
#endif
        diagnostics.Record(DiagnosticEvent.ShutdownResumed);
        Completion = RunAsync();
    }

    private async Task RunAsync()
    {
        if (!tearingDown && host.IsBusy)
        {
            deferred = true;
#if PODWIN_UI_SMOKE
            RecordNativeSmokeShutdownEvent(DiagnosticEvent.ShutdownDeferredBusy);
#endif
            diagnostics.Record(DiagnosticEvent.ShutdownDeferredBusy);
            host.ShowNotice(WindowCloseNotice.Deferred);
            host.CloseStateChanged();
            return;
        }

        deferred = false;
        running = true;
#if PODWIN_UI_SMOKE
        NotifyNativeSmokeStateChanged();
#endif
        host.CloseStateChanged();
        try
        {
            if (!tearingDown)
            {
                if (!await ConfirmAsync())
                    return;
                tearingDown = true;
#if PODWIN_UI_SMOKE
                RecordNativeSmokeShutdownEvent(DiagnosticEvent.ShutdownTeardownStarted);
#endif
                diagnostics.Record(DiagnosticEvent.ShutdownTeardownStarted);
                await WithSlowNoticeAsync(host.BeginTeardownAsync());
            }
            await WithSlowNoticeAsync(lifetime.ShutdownAsync(
                confirmedTarget, CancellationToken.None, confirmedUnknownRequest));
            Close();
        }
        catch (Exception ex)
        {
#if PODWIN_UI_SMOKE
            RecordNativeSmokeShutdownEvent(DiagnosticEvent.ShutdownFailed);
#endif
            diagnostics.Record(DiagnosticEvent.ShutdownFailed, ex.HResult);
            if (lifetime.OwnerPhaseCompleted)
                Close();
            else
                host.ShowNotice(tearingDown ? WindowCloseNotice.Failed : WindowCloseNotice.ConsentUnavailable);
        }
        finally
        {
            running = false;
#if PODWIN_UI_SMOKE
            NotifyNativeSmokeStateChanged();
#endif
            if (closeDispatchPending && !complete)
                PostPendingClose();
            if (!complete)
                host.CloseStateChanged();
        }
    }

    private async Task<bool> ConfirmAsync()
    {
        var ownerRequest = ownedSession.GetUnconfirmedOwnerRequestAsync(CancellationToken.None);
        await WithSlowNoticeAsync(ownerRequest);
        var unknownRequest = await ownerRequest;
        var target = ownedSession.Lifecycle?.Target;
        if (target is null && unknownRequest is null)
            return true;

        closeConsentActive = true;
        closeConsentClosing = false;
        bool? accepted;
        try
        {
            accepted = target is not null
                ? await host.ConfirmExitAsync(target)
                : await host.ConfirmUnknownExitAsync(unknownRequest!);
        }
        catch
        {
            closeDispatchPending = false;
            throw;
        }
        finally
        {
            closeConsentActive = false;
            closeConsentClosing = false;
        }
        if (accepted == true)
        {
            closeDispatchPending = false;
            confirmedTarget = target;
            confirmedUnknownRequest = target is null ? unknownRequest : null;
            return true;
        }

        var shutdownEvent = accepted is null
            ? DiagnosticEvent.ShutdownConsentUnavailable
            : DiagnosticEvent.ShutdownDeclined;
#if PODWIN_UI_SMOKE
        RecordNativeSmokeShutdownEvent(shutdownEvent);
#endif
        diagnostics.Record(shutdownEvent);
        host.ShowNotice(accepted is null
            ? WindowCloseNotice.ConsentUnavailable
            : WindowCloseNotice.Cleared);
        return false;
    }

    private async Task WithSlowNoticeAsync(Task task)
    {
        try
        {
            await task.WaitAsync(slowDelay);
            return;
        }
        catch (TimeoutException)
        {
            host.ShowNotice(WindowCloseNotice.Closing);
        }
        await task;
    }

    private void Close()
    {
        complete = true;
        closeDispatchPending = false;
#if PODWIN_UI_SMOKE
        RecordNativeSmokeShutdownEvent(DiagnosticEvent.ShutdownWindowClosed);
#endif
        diagnostics.Record(DiagnosticEvent.ShutdownWindowClosed);
        host.CloseWindow();
    }

    private bool RecordCloseRequest()
    {
        if (complete)
            return false;
#if PODWIN_UI_SMOKE
        Interlocked.Increment(ref nativeSmokeRequestCloseCalls);
        RecordNativeSmokeShutdownEvent(DiagnosticEvent.ShutdownRequested);
#endif
        diagnostics.Record(DiagnosticEvent.ShutdownRequested);
        return true;
    }

    private void StartClose()
    {
        if (running)
            return;
        Completion = RunAsync();
    }

    private void ScheduleClose()
    {
        if (complete || running || closeDispatchPending)
            return;
        closeDispatchPending = true;
#if PODWIN_UI_SMOKE
        NotifyNativeSmokeStateChanged();
#endif
        PostPendingClose();
    }

    private void QueueCloseAfterConsent()
    {
        if (complete || closeDispatchPending)
            return;
        closeDispatchPending = true;
#if PODWIN_UI_SMOKE
        NotifyNativeSmokeStateChanged();
#endif
    }

    private void HideDialogAndScheduleClose()
    {
        if (complete || running || dialogClosePending)
            return;
        dialogClosePending = true;
#if PODWIN_UI_SMOKE
        NotifyNativeSmokeStateChanged();
#endif
        Completion = HideDialogThenCloseAsync();
    }

    private async Task HideDialogThenCloseAsync()
    {
        try
        {
            await host.HideActiveDialogAndWaitAsync();
        }
        catch (Exception ex)
        {
#if PODWIN_UI_SMOKE
            RecordNativeSmokeShutdownEvent(DiagnosticEvent.ShutdownFailed);
#endif
            diagnostics.Record(DiagnosticEvent.ShutdownFailed, ex.HResult);
            host.ShowNotice(WindowCloseNotice.ConsentUnavailable);
            return;
        }
        finally
        {
            dialogClosePending = false;
#if PODWIN_UI_SMOKE
            NotifyNativeSmokeStateChanged();
#endif
        }

        ScheduleClose();
    }

    private void PostPendingClose()
    {
        if (!closeDispatchPending || host.Post(StartScheduledClose))
            return;
        closeDispatchPending = false;
        diagnostics.Record(DiagnosticEvent.ShutdownConsentUnavailable);
        host.ShowNotice(WindowCloseNotice.ConsentUnavailable);
#if PODWIN_UI_SMOKE
        NotifyNativeSmokeStateChanged();
#endif
    }

    private void StartScheduledClose()
    {
        closeDispatchPending = false;
        if (complete || running)
            return;
        StartClose();
    }

#if PODWIN_UI_SMOKE
    private void RecordNativeSmokeShutdownEvent(DiagnosticEvent operation)
    {
        lock (nativeSmokeShutdownEvents)
        {
            if (nativeSmokeShutdownEvents.Count == nativeSmokeShutdownEventLimit)
                nativeSmokeShutdownEvents.Dequeue();
            nativeSmokeShutdownEvents.Enqueue(operation);
        }
        NotifyNativeSmokeStateChanged();
    }

    private void NotifyNativeSmokeStateChanged() => NativeSmokeStateChanged?.Invoke();
#endif
}

using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.App.Shell;

/// <summary>
/// What runs between the accepted review of <b>Switch to PodWin session</b> and the close of the old connection: create,
/// reopen or check the PodWin session, and prove that it runs. The review already covered the exact session and its
/// settings, so the flow's own dialogs answer yes at once, and the settings are exactly the ones that the review showed.
/// Nothing is resolved, read or normalized again here: the class gets the review, the flow and a way to keep the settings
/// of a session that it created, and no storage to read them from. It holds no WinUI, so the journey tests run these very
/// steps.
/// </summary>
internal sealed class SessionSwitchPreparation(
    SessionLaunchFlowViewModel sessionFlow,
    Func<SessionCreationRequest, CancellationToken, Task<bool>> keepOwnedSession)
{
    /// <summary>
    /// Runs the plan of <paramref name="review"/> and returns the PodWin session only when it is proven to run and is the
    /// session that the review named. Throws <see cref="SessionSwitchPrepareException"/> otherwise.
    /// </summary>
    public async Task<RuntimeSession> PrepareAsync(SessionSwitchReview review, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(review);

        static Task<bool> Reviewed(SessionLaunchConfirmation confirmation, CancellationToken token) =>
            Task.FromResult(true);

        switch (review.Plan)
        {
            case SessionSwitchPlan.Create:
                var request = review.Settings ?? throw new InvalidOperationException();
                if (sessionFlow.RefuseUnqualifiedCreate() is not null)
                    throw new SessionSwitchPrepareException(sessionFlow.StatusText);
                sessionFlow.AuthorizeConsolidatedConnect();
                var created = await sessionFlow.CreateAsync(request, Reviewed, cancellationToken);
                // PodWin began to compact the disk of its session after the review. Nothing was asked or opened.
                if (created == SessionLaunchFlowState.DiskCompacting)
                    throw new SessionSwitchPrepareException(sessionFlow.StartBlockedText);
                await OwnedSessionCreateCompletionPolicy.CompleteAsync(
                    created, false, () => keepOwnedSession(request, cancellationToken),
                    () => Task.CompletedTask, () => { }, cancellationToken);
                break;
            case SessionSwitchPlan.Reopen:
                sessionFlow.AuthorizeConsolidatedConnect();
                var reopened = await sessionFlow.ReconnectAsync(
                    review.Settings ?? throw new InvalidOperationException(), Reviewed, cancellationToken);
                if (reopened == SessionLaunchFlowState.DiskCompacting)
                    throw new SessionSwitchPrepareException(sessionFlow.StartBlockedText);
                break;
            case SessionSwitchPlan.Check:
                sessionFlow.AuthorizeConsolidatedConnect();
                await sessionFlow.ObserveAsync(Reviewed, cancellationToken);
                break;
        }

        return SessionSwitchRules.ProvenTarget(
                review, sessionFlow.Target, sessionFlow.State,
                sessionFlow.FlowState is SessionLaunchFlowState.ReadyForObservation or SessionLaunchFlowState.Running)
            ?? throw new SessionSwitchPrepareException(sessionFlow.StatusText);
    }
}

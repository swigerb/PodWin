using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.App;

// Breaks the MainWindow <-> ConnectionService construction cycle: the window attaches itself once it exists.
public sealed class ConnectionDialogsHost : IConnectionDialogs
{
    private IConnectionDialogs? target;

    internal void Attach(IConnectionDialogs dialogs) => target = dialogs;

    public Task<bool> ConfirmConnectionAsync(RuntimeSession session, CancellationToken cancellationToken)
    {
#if PODWIN_QUAL_IMAGE305
        Qualification92SessionAdmission.RequireAdmission(session);
#endif
        return (target ?? throw new InvalidOperationException("The connection dialogs are not attached."))
            .ConfirmConnectionAsync(session, cancellationToken);
    }
}

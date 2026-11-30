namespace PodWin.App.DirectStartup;

public sealed class DirectStartupRegistrationFacade
{
    private readonly DirectStartupRegistration registration;
    private readonly object gate = new();

    public DirectStartupRegistrationFacade(DirectStartupRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(registration);
        this.registration = registration;
    }

    public DirectStartupResult GetStatus()
    {
        lock (gate)
            return registration.GetStatus();
    }

    public DirectStartupResult Enable(DirectStartupConsent? consent)
    {
        lock (gate)
            return registration.Enable(consent);
    }

    public DirectStartupResult Disable()
    {
        lock (gate)
            return registration.Disable();
    }

    public Task<DirectStartupResult> GetStatusAsync(CancellationToken cancellationToken) =>
        RunAsync(registration.GetStatus, cancellationToken);

    public Task<DirectStartupResult> EnableAsync(DirectStartupConsent consent, CancellationToken cancellationToken) =>
        RunAsync(() => registration.Enable(consent), cancellationToken);

    public Task<DirectStartupResult> DisableAsync(CancellationToken cancellationToken) =>
        RunAsync(registration.Disable, cancellationToken);

    private Task<DirectStartupResult> RunAsync(Func<DirectStartupResult> operation, CancellationToken cancellationToken) =>
        Task.Run(() =>
        {
            lock (gate)
            {
                // Cancellation can prevent a queued write, but cannot undo a write already accepted by Windows.
                cancellationToken.ThrowIfCancellationRequested();
                return operation();
            }
        }, cancellationToken);
}

namespace PodWin.Presentation;

/// <summary>
/// The one answer to "are approved destinations available?". The reading of an agent request, the approval dialogs and the
/// check of the hosts that the person allows all ask this object, so that none of them can be on while another is off: a
/// request that is read as exactly what the agent named, answered by a dialog that shows only what is enforced, would drop
/// hosts without a word. Each consumer asks at the moment that it needs the answer.
/// </summary>
public sealed class SandboxDestinationsAvailability(Func<bool> isAvailable)
{
    private readonly Func<bool> isAvailable = isAvailable ?? throw new ArgumentNullException(nameof(isAvailable));

    public bool IsAvailable => isAvailable();
}

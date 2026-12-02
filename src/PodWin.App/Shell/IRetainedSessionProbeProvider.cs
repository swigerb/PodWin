namespace PodWin.App;

internal sealed record RetainedSessionProbeOutcome(
    PodWin.Core.RetainedSessionProbeResult State,
    string? RepairPath);

internal interface IRetainedSessionProbeProvider
{
    RetainedSessionProbeOutcome ProbeRetainedSessionWithRepairPath(
        PodWin.Core.SessionCreationRequest request);
}

namespace PodWin.Core;

public sealed partial class WslcClient
{
    /// <summary>
    /// Runs one <c>volume create</c> and reports what the output proves. A timeout or a lost process throws, and
    /// the service reports that as unknown. Nothing here runs a command a second time.
    /// </summary>
    public async Task<ResourceCreatePortStatus> CreateVolumeAsync(
        RuntimeSession session, VolumeCreateRequest request, RuntimeCapabilityContext context,
        CancellationToken cancellationToken)
    {
        var arguments = VolumeMutationCommandBuilder.BuildCreate(session, request, context);
        var result = await runner.RunAsync(arguments, cancellationToken).ConfigureAwait(false);
        return ResourceCreateOutcome.Classify(result, request.Name);
    }
}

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

    /// <summary>
    /// Runs one <c>network create</c> and reports what the output proves. The CLI echoes the name of the network
    /// after the service accepted it. A timeout or a lost process throws, and the service reports that as unknown.
    /// Nothing here runs a command a second time.
    /// </summary>
    public async Task<ResourceCreatePortStatus> CreateNetworkAsync(
        RuntimeSession session, NetworkCreateRequest request, RuntimeCapabilityContext context,
        CancellationToken cancellationToken)
    {
        var arguments = NetworkMutationCommandBuilder.BuildCreate(session, request, context);
        var result = await runner.RunAsync(arguments, cancellationToken).ConfigureAwait(false);
        return ResourceCreateOutcome.Classify(result, request.Name);
    }

    /// <summary>
    /// Runs one <c>network connect</c>. The command prints nothing after it worked
    /// (<see href="https://github.com/microsoft/WSL/blob/3.1.0/src/windows/wslc/tasks/NetworkTasks.cpp#L304-L333">NetworkTasks.cpp</see>),
    /// so exit code 0 and an empty output are the proof. Nothing here runs a command a second time.
    /// </summary>
    public async Task<NetworkMutationPortStatus> ConnectNetworkAsync(
        RuntimeSession session, NetworkAttachmentRequest request, RuntimeCapabilityContext context,
        CancellationToken cancellationToken)
    {
        var arguments = NetworkMutationCommandBuilder.BuildConnect(session, request, context);
        var result = await runner.RunAsync(arguments, cancellationToken).ConfigureAwait(false);
        return ResourceCreateOutcome.ClassifyAttachment(result);
    }

    /// <summary>Runs one <c>network disconnect</c>, judged like <see cref="ConnectNetworkAsync"/>.</summary>
    public async Task<NetworkMutationPortStatus> DisconnectNetworkAsync(
        RuntimeSession session, NetworkAttachmentRequest request, RuntimeCapabilityContext context,
        CancellationToken cancellationToken)
    {
        var arguments = NetworkMutationCommandBuilder.BuildDisconnect(session, request, context);
        var result = await runner.RunAsync(arguments, cancellationToken).ConfigureAwait(false);
        return ResourceCreateOutcome.ClassifyAttachment(result);
    }
}

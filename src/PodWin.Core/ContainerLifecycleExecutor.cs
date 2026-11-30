namespace PodWin.Core;

public enum ContainerLifecycleAction
{
    Start,
    Stop,
    Restart
}

public sealed class ContainerLifecycleConsent
{
    public ContainerLifecycleConsent(
        RuntimeSession session, ContainerLifecycleAction action, IEnumerable<string> exactContainerIds)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(exactContainerIds);
        if (!Enum.IsDefined(action))
            throw new ArgumentOutOfRangeException(nameof(action), "Select a supported container lifecycle action.");
        if (session.Id < 0 || !ContainerRunCommandBuilder.IsToken(session.Name) || session.Name.StartsWith('-'))
            throw new ArgumentException("Consent must name an exact existing session.", nameof(session));

        var ids = exactContainerIds.ToArray();
        if (ids.Length == 0 || ids.Distinct(StringComparer.Ordinal).Count() != ids.Length)
            throw new ArgumentException("Consent must name each exact container once.", nameof(exactContainerIds));
        foreach (var id in ids)
            ContainerLifecycleCommandBuilder.ValidateContainerId(id);

        Session = session;
        Action = action;
        ContainerIds = Array.AsReadOnly(ids);
    }

    public RuntimeSession Session { get; }
    public ContainerLifecycleAction Action { get; }
    public IReadOnlyList<string> ContainerIds { get; }
}

public interface IContainerLifecyclePort
{
    Task<bool> StartContainerAsync(
        RuntimeSession session, string exactContainerId, RuntimeCapabilityContext capabilities,
        CancellationToken cancellationToken);

    Task<bool> StopContainerAsync(
        RuntimeSession session, string exactContainerId, RuntimeCapabilityContext capabilities,
        CancellationToken cancellationToken);

    Task<bool> RestartContainerAsync(
        RuntimeSession session, string exactContainerId, RuntimeCapabilityContext capabilities,
        CancellationToken cancellationToken);
}

public sealed class ContainerLifecycleConsentRequiredException()
    : InvalidOperationException("Consent must name the exact session, action, and container IDs.");

public sealed class ContainerLifecycleExecutor(IContainerLifecyclePort port)
{
    public Task<ContainerLifecycleBulkResult> ExecuteAsync(
        RuntimeSession session,
        ContainerLifecycleAction action,
        IReadOnlyList<string> exactContainerIds,
        ContainerLifecycleConsent? consent,
        RuntimeCapabilityContext capabilities,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(exactContainerIds);
        ArgumentNullException.ThrowIfNull(capabilities);
        ArgumentNullException.ThrowIfNull(port);
        if (!Enum.IsDefined(action))
            throw new ArgumentOutOfRangeException(nameof(action), "Select a supported container lifecycle action.");

        var targets = exactContainerIds.ToArray();
        if (consent is null ||
            consent.Session != session ||
            consent.Action != action ||
            !consent.ContainerIds.SequenceEqual(targets, StringComparer.Ordinal))
            throw new ContainerLifecycleConsentRequiredException();

        return ContainerLifecycleBulkAggregator.ExecuteAsync(
            targets,
            async (containerId, token) =>
            {
                var succeeded = action switch
                {
                    ContainerLifecycleAction.Start =>
                        await port.StartContainerAsync(session, containerId, capabilities, token).ConfigureAwait(false),
                    ContainerLifecycleAction.Stop =>
                        await port.StopContainerAsync(session, containerId, capabilities, token).ConfigureAwait(false),
                    ContainerLifecycleAction.Restart =>
                        await port.RestartContainerAsync(session, containerId, capabilities, token).ConfigureAwait(false),
                    _ => false
                };
                return succeeded ? ContainerLifecycleItemStatus.Succeeded : ContainerLifecycleItemStatus.Failed;
            },
            cancellationToken);
    }
}

using System.Collections.Immutable;
using Microsoft.WSL.Containers;
using PodWin.Core;
using PodWin.Core.Contracts;
using PodWin.Presentation;

namespace PodWin.App.AgentSandboxes;

// Creates SDK-backed sandbox owners for the AgentSandboxes scope. Capability is
// checked before allocation; the owner pulls the requested image into the
// private session and runs one network-disabled container. Non-empty allowlists,
// token metering, and reclamation remain unavailable.
internal sealed class SdkSandboxOwnerFactory : ISessionOwnerFactory
{
    private static readonly RuntimeOperation[] requiredOperations =
    [
        RuntimeOperation.CreateStartEnvironment,
        RuntimeOperation.PullImage,
        RuntimeOperation.ContainerCreateStartStopDelete,
        RuntimeOperation.NonTtyProcess
    ];

    private readonly PodWinChannelCapabilities channelCapabilities;
    private readonly SandboxPrivileges privileges;

    public SdkSandboxOwnerFactory(PodWinChannelCapabilities channelCapabilities, SandboxPrivileges privileges)
    {
        ArgumentNullException.ThrowIfNull(channelCapabilities);
        ArgumentNullException.ThrowIfNull(privileges);
        this.privileges = privileges;
        this.channelCapabilities = channelCapabilities;
    }

    public ISessionOwner Create(SessionCreationRequest request, string storagePath)
    {
        var installedRuntimeVersion = PreflightAfterStorage();
        var settings = SandboxSessionSettings.For(request);
        return new NativeSandboxOwner(new SdkNativeSession(
            new Session(new SessionSettings(request.Name, storagePath)
            {
                CpuCount = settings.CpuCount,
                MemorySizeInMB = settings.MemorySizeInMB,
                Timeout = settings.BootTimeout,
                EnableGpu = settings.EnableGpu
            }),
            CapabilityContext,
            RuntimeCapabilities.CanRemoveSandboxPrivileges(installedRuntimeVersion)));
    }

    public void Preflight() => PreflightCore(preStorage: true);

    private string PreflightAfterStorage() => PreflightCore(preStorage: false);

    // Returns the installed runtime version that it read and checked.
    private string PreflightCore(bool preStorage)
    {
        if (!channelCapabilities.SupportsAgentSandboxes)
            ThrowUnavailable(
                "Agent sandboxes are unavailable for this distribution channel.", [],
                preStorage, postStorageChannelRefusal: true);
        var context = CapabilityContext();
        RequireCapabilities(
            context, RuntimeCapabilities.EvaluateSandboxBeforeRuntimeRead, preStorage);
        var version = WslcService.GetVersion();
        var installedRuntimeVersion = $"{version.Major}.{version.Minor}.{version.Revision}";
        RequireCapabilities(
            context with { InstalledRuntimeVersion = installedRuntimeVersion },
            RuntimeCapabilities.EvaluateSandbox,
            preStorage);
        // A runtime that can't keep what the review said about the Linux privileges is refused like any other missing capability.
        RequireCapabilities(
            context with { InstalledRuntimeVersion = installedRuntimeVersion },
            privileges.Evaluate,
            preStorage);
        return installedRuntimeVersion;
    }

    private RuntimeCapabilityContext CapabilityContext() =>
        new(
            null, null, WslcSdk.PackageVersion,
            Environment.OSVersion.Version.Build,
            HostArchitecture.Current(),
            channelCapabilities.Channel);

    private static void RequireCapabilities(
        RuntimeCapabilityContext context,
        Func<RuntimeCapabilityContext, RuntimeOperation, RuntimeCapability> evaluate,
        bool preStorage)
    {
        foreach (var operation in requiredOperations)
        {
            var capability = evaluate(context, operation);
            if (!capability.IsAvailable)
                ThrowUnavailable(
                    string.Join(" ", capability.UnavailableReasons),
                    capability.UnavailableReasons,
                    preStorage,
                    postStorageChannelRefusal: false);
        }
    }

    private static void ThrowUnavailable(
        string message, IReadOnlyList<string> unavailableReasons, bool preStorage,
        bool postStorageChannelRefusal)
    {
        if (!preStorage)
            throw postStorageChannelRefusal
                ? new NotSupportedException(message)
                : new InvalidOperationException(message);
        throw new SandboxCapabilityUnavailableException(message)
        {
            IsPreStorageRefusal = true,
            UnavailableReasons = unavailableReasons
        };
    }
}

// Creates a scoped OwnedSessionService for one agent-owned sandbox under the
// separate channel sandbox root. The App implements this with the existing private
// storage and the SDK sandbox owner factory; Core never touches the disk path.
internal sealed class SandboxOwnerScopeFactory(
    string sandboxDirectory,
    string? privateStoreDirectory,
    string? storageUnavailableMessage,
    Func<string, string?>? privatePathUnavailableMessage,
    SdkSandboxOwnerFactory ownerFactory,
    WslcClient discovery)
    : ISandboxOwnerScopeFactory
{
    public OwnedSessionService CreateScope(Guid sandboxId)
    {
        ownerFactory.Preflight();
        var rootPath = Path.Combine(sandboxDirectory, sandboxId.ToString("N"));
        var storage = new PrivateSessionStorage(
            rootPath,
            privateStoreDirectory is null
                ? [sandboxDirectory]
                : [privateStoreDirectory, sandboxDirectory],
            storageUnavailableMessage,
            privatePathUnavailableMessage);
        return new OwnedSessionService(storage, ownerFactory, discovery, requireReviewedClient: true);
    }
}

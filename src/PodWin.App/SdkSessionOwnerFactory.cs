using Microsoft.WSL.Containers;
using PodWin.Core;
using PodWin.Presentation;
using PodWin.Presentation.Logging;

namespace PodWin.App;

internal sealed class SdkSessionOwnerFactory(
    PodWinChannelCapabilities channelCapabilities,
    IRunFolderChecker folders,
    IHostPortReader ports,
    ICommandRunner commandRunner,
    IRunEnvironmentFileStore environmentFiles,
    OperationLog log) : ISessionOwnerFactory
{
    public void EnsureCreateCapability()
    {
        var capability = EvaluateCapability(RuntimeOperation.CreateStartEnvironment, channelCapabilities);
        if (!capability.IsAvailable)
            throw new SessionCapabilityUnavailableException(capability.UnavailableReasons);
    }

    public bool IsCreateQualifiedOnHost() =>
        RuntimeCapabilities.EvaluateBeforeRuntimeRead(
            CapabilityContext(channelCapabilities), RuntimeOperation.CreateStartEnvironment).IsAvailable;

    public ISessionOwner Create(SessionCreationRequest request, string storagePath)
    {
        RequireCapability(RuntimeOperation.CreateStartEnvironment, channelCapabilities);
        // Construction only stores settings. The service retains this owner before its one-shot Start.
        return new Owner(new Session(new SessionSettings(request.Name, storagePath)
        {
            CpuCount = request.CpuCount,
            MemorySizeInMB = request.MemorySizeInMB,
            Timeout = TimeSpan.FromSeconds(90),
            EnableGpu = false
        }), channelCapabilities, folders, ports, commandRunner, environmentFiles, log);
    }

    private static void RequireCapability(
        RuntimeOperation operation,
        PodWinChannelCapabilities channelCapabilities)
    {
        RequireAvailable(operation, EvaluateCapability(operation, channelCapabilities));
    }

    internal static bool IsCapabilityAvailable(
        RuntimeOperation operation,
        PodWinChannelCapabilities channelCapabilities) =>
        EvaluateCapability(operation, channelCapabilities).IsAvailable;

    private static RuntimeCapability EvaluateCapability(
        RuntimeOperation operation,
        PodWinChannelCapabilities channelCapabilities)
    {
        var context = operation == RuntimeOperation.LoadImage
            ? AppServices.ReadRuntimeContext()
            : CapabilityContext(channelCapabilities);
        var beforeRuntimeRead =
            RuntimeCapabilities.EvaluateBeforeRuntimeRead(context, operation);
        if (!beforeRuntimeRead.IsAvailable)
            return beforeRuntimeRead;
        var version = WslcService.GetVersion();
        var installedRuntimeVersion = $"{version.Major}.{version.Minor}.{version.Revision}";
        return RuntimeCapabilities.Evaluate(
            context with { InstalledRuntimeVersion = installedRuntimeVersion },
            operation);
    }

    private static RuntimeCapabilityContext CapabilityContext(
        PodWinChannelCapabilities channelCapabilities) =>
        new(
            null, null, WslcSdk.PackageVersion,
            Environment.OSVersion.Version.Build,
            HostArchitecture.Current(),
            channelCapabilities.Channel);

    private static void RequireAvailable(RuntimeOperation operation, RuntimeCapability capability)
    {
        if (!capability.IsAvailable)
        {
            if (operation == RuntimeOperation.PullImage)
                throw new ImagePullRefusedException(string.Join(" ", capability.UnavailableReasons));
            throw new InvalidOperationException(string.Join(" ", capability.UnavailableReasons));
        }
    }

    private sealed class Owner : ISessionOwner, IImagePullOwner, IContainerRunOwner, IImageLoadOwner, IImageTagRoute
    {
        private readonly Session session;
        private readonly PodWinChannelCapabilities channelCapabilities;
        private readonly IRunFolderChecker folders;
        private readonly IHostPortReader ports;
        private readonly ICommandRunner commandRunner;
        private readonly IRunEnvironmentFileStore environmentFiles;
        private readonly OperationLog log;
        private readonly SessionTerminationHandler terminationHandler;

        public Owner(
            Session session,
            PodWinChannelCapabilities channelCapabilities,
            IRunFolderChecker folders,
            IHostPortReader ports,
            ICommandRunner commandRunner,
            IRunEnvironmentFileStore environmentFiles,
            OperationLog log)
        {
            this.session = session;
            this.channelCapabilities = channelCapabilities;
            this.folders = folders;
            this.ports = ports;
            this.commandRunner = commandRunner;
            this.environmentFiles = environmentFiles;
            this.log = log;
            terminationHandler = _ => Terminated?.Invoke();
            session.Terminated += terminationHandler;
        }

        public event Action? Terminated;

        public void Start() => log.Watch(WslcSdkWork.StartSession, session.Start);
        public void Terminate() => log.Watch(WslcSdkWork.EndSession, session.Terminate);

        public async Task PullImageAsync(ImagePullRequest request, IProgress<ImagePullProgress> progress,
            CancellationToken cancellationToken)
        {
            request.Validate();
            cancellationToken.ThrowIfCancellationRequested();
            RequireCapability(RuntimeOperation.PullImage, channelCapabilities);
            try
            {
                var operation = log.Begin(
                    WslcSdkWork.PullImage, () => session.PullImageAsync(new PullImageOptions(request.Reference)));
                try
                {
                    operation.Progress = (_, update) => progress.Report(ImagePullProgress.FromNative(
                        (int)update.Status, update.CurrentBytes, update.TotalBytes));
                    // Do not pass the token to AsTask: cancellation must not release the owner
                    // while the SDK's blocking registry operation is still in flight.
                    await ImagePullCompletion.WaitAsync(
                        log.WatchAsync(WslcSdkWork.PullImage, operation.AsTask()), operation.Cancel, cancellationToken);
                }
                finally { operation.Close(); }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception ex) { throw new ImagePullException(ex.HResult); }
        }

        public async Task<ImageLoadNativeResult> LoadImageAsync(string stagedPath,
            IProgress<ImagePullProgress> progress, Func<bool> stillCurrent, CancellationToken cancellationToken)
        {
            if (!channelCapabilities.SupportsImageLoad || channelCapabilities.Channel != RuntimeChannel.Store)
                return ImageLoadNativeResult.NotDispatched(ImageLoadOutcome.Refused);
            var dispatched = false;
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!IsCapabilityAvailable(RuntimeOperation.LoadImage, channelCapabilities))
                    return ImageLoadNativeResult.NotDispatched(ImageLoadOutcome.Refused);
                cancellationToken.ThrowIfCancellationRequested();
                if (!stillCurrent())
                    return ImageLoadNativeResult.NotDispatched(ImageLoadOutcome.Refused);
                var operation = log.Begin(WslcSdkWork.LoadImage, () => session.LoadImageAsync(stagedPath));
                dispatched = true;
                try
                {
                    operation.Progress = (_, update) => progress.Report(ImagePullProgress.FromNative(
                        (int)update.Status, update.CurrentBytes, update.TotalBytes));
                    // Never pass the token to AsTask: the owner stays held until native settlement.
                    return await ImageLoadCompletion.SettleAsync(
                            log.WatchAsync(WslcSdkWork.LoadImage, operation.AsTask()), operation.Cancel, cancellationToken)
                        .ConfigureAwait(false);
                }
                finally { operation.Close(); }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not AccessViolationException and
                not StackOverflowException)
            {
                var failed = ImageLoadCompletion.FromException(ex, cancellationToken);
                return dispatched ? failed : ImageLoadNativeResult.NotDispatched(failed.Outcome, failed.HResult);
            }
        }

        // The SDK route for a tag exists only on a PC that has a row in ImageTagQualification: that table is the one switch.
        public IImageTagOwner? CreateImageTagOwner(RuntimeSession target) =>
            channelCapabilities.SupportsImageTag ? new SdkImageTagOwner(target, session) : null;

        public async Task<OrdinaryContainerRunResult> RunContainerAsync(
            OrdinaryContainerRunPlan plan,
            CancellationToken cancellationToken)
        {
            try
            {
                return await Task.Run(
                        () => OrdinaryContainerRunExecutor.RunAsync(
                            plan,
                            OrdinaryRunRelease.Production,
                            () => RunLogging.Observe(CreateRunSession(plan), plan, log),
                            TimeProvider.System,
                            cancellationToken,
                            folders,
                            ports),
                        CancellationToken.None)
                    .ConfigureAwait(false);
            }
            catch (OrdinaryRunNativeException exception)
            {
                return new OrdinaryContainerRunResult(
                    OrdinaryContainerRunOutcome.Unknown,
                    exception.Failure,
                    null,
                    null,
                    exception.HResult);
            }
        }

        // The SDK is the route unless the Run needs a field that only the WSLc command line has.
        private IOrdinaryRunNativeSession CreateRunSession(OrdinaryContainerRunPlan plan)
        {
            var sdk = new SdkOrdinaryRunNativeSession(
                session,
                () => IsCapabilityAvailable(
                    RuntimeOperation.ContainerCreateStartStopDelete,
                    channelCapabilities));
            return plan.Route == OrdinaryRunRoute.Cli
                ? new CliOrdinaryRunNativeSession(
                    sdk, sdk.Open, commandRunner, environmentFiles, plan.Target, ReadCommandLineContext)
                : sdk;
        }

        // The client is the wslc.exe that PodWin runs, and the runtime is the one that the service reports.
        private static RuntimeCapabilityContext ReadCommandLineContext()
        {
            var version = WslcService.GetVersion();
            return AppServices.ReadRuntimeContext() with
            {
                InstalledRuntimeVersion = $"{version.Major}.{version.Minor}.{version.Revision}"
            };
        }

        public void Dispose()
        {
            session.Terminated -= terminationHandler;
            Terminated = null;
            session.Dispose();
        }
    }
}

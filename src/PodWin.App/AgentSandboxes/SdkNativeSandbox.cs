using System.Collections.Immutable;
using Microsoft.WSL.Containers;
using PodWin.Core;
using SdkProcess = Microsoft.WSL.Containers.Process;

namespace PodWin.App.AgentSandboxes;

// Adapts the pinned Microsoft.WSL.Containers SDK Session to the Core native
// seam. Only network-disabled containers are created; the pinned SDK cannot
// qualify allowlisting, so a non-disabled request is refused explicitly.
internal sealed class SdkNativeSession : ISandboxNativeSession
{
    // keeps the container alive without a shell; workloads run as separate processes.
    internal static readonly ImmutableArray<string> InitCommand = ["sleep", "2147483647"];

    private readonly Session session;
    private readonly SessionTerminationHandler terminationHandler;
    private readonly Func<RuntimeCapabilityContext> capabilityContext;

    public event Action? Terminated;

    public SdkNativeSession(Session session,Func<RuntimeCapabilityContext> capabilityContext)
    {
        this.session = session;
        this.capabilityContext = capabilityContext;
        terminationHandler = _ => Terminated?.Invoke();
        session.Terminated += terminationHandler;
    }

    public void Start() => session.Start();
    public void Terminate() => session.Terminate();
    public async Task PullImageAsync(string imageReference, CancellationToken token)
    {
        var operation = session.PullImageAsync(new PullImageOptions(imageReference));
        try
        {
            // Do not pass the token to AsTask: the session must not be released while the
            // registry operation is in flight, so cancellation requests Cancel and still waits.
            await ImagePullCompletion.WaitAsync(operation.AsTask(), operation.Cancel, token);
        }
        catch (Exception ex) when (ex is not OperationCanceledException && token.IsCancellationRequested)
        {
            throw new OperationCanceledException("The image pull was canceled.", ex, token);
        }
        finally { operation.Close(); }
    }

    public ISandboxNativeContainer CreateContainer(string imageReference, bool networkDisabled)
    {
        if (!networkDisabled)
            throw new SandboxCapabilityUnavailableException("Only network-disabled sandbox containers are supported by the pinned SDK.");
        var settings = new ContainerSettings(imageReference)
        {
            NetworkingMode = ContainerNetworkingMode.None,
            InitProcess = new ProcessSettings
            {
                CommandLine = new List<string>(InitCommand),
                OutputMode = ProcessOutputMode.Discard,
                EnableStandardInput = false,
                EnvironmentVariables = new Dictionary<string, string>(
                    SandboxContainerEnvironment.ProxyFree, StringComparer.Ordinal)
            },
            EnableAutoRemove = false,
            EnableGpu = false,
            Privileged = false
        };
        return new SdkNativeContainer(session.CreateContainer(settings),capabilityContext);
    }

    public ISandboxNativeContainer OpenContainer(string exactContainerId)
        => new SdkNativeContainer(session.OpenContainer(exactContainerId,ProcessOutputMode.Discard),capabilityContext);

    public void Dispose()
    {
        session.Terminated -= terminationHandler;
        Terminated = null;
        session.Dispose();
    }
}

internal sealed class SdkNativeContainer : ISandboxNativeContainer
{
    private readonly Container container;
    private readonly Func<RuntimeCapabilityContext> capabilityContext;

    public SdkNativeContainer(Container container,Func<RuntimeCapabilityContext> capabilityContext)
    {
        this.container = container;
        this.capabilityContext = capabilityContext;
    }

    public string Id => container.Id;
    public bool IsRunning => container.State == ContainerState.Running;
    public bool HasEnded => container.State is ContainerState.Exited or ContainerState.Deleted;

    public void Start() => container.Start();

    public void Stop(SandboxNativeSignal signal, TimeSpan timeout)
        => container.Stop(signal == SandboxNativeSignal.Kill ? Signal.SIGKILL : Signal.SIGTERM, timeout);

    public void Delete(bool force)
        => container.Delete(force ? DeleteContainerOption.Force : DeleteContainerOption.None);

    public ISandboxNativeProcess CreateProcess(ImmutableArray<string> argv)
        => new SdkNativeProcess(container.CreateProcess(new ProcessSettings
        {
            CommandLine = new List<string>(argv),
            OutputMode = ProcessOutputMode.Event,
            EnableStandardInput = false
        }));

    public ISandboxNativeProcess CreateProcess(
        ImmutableArray<string> argv,
        ImmutableDictionary<string, string> environment)
    {
        if (environment.IsEmpty)
        {
            return CreateProcess(argv);
        }

        return new SdkNativeProcess(
            container.CreateProcess(
                new ProcessSettings
                {
                    CommandLine = new List<string>(argv),
                    OutputMode = ProcessOutputMode.Event,
                    EnableStandardInput = false,
                    EnvironmentVariables =
                        new Dictionary<string, string>(
                            environment,
                            StringComparer.Ordinal)
                }));
    }

    public ISandboxRelayProcess CreateRelayProcess(ImmutableArray<string> argv)
    {
        string installedVersion;
        var version = WslcService.GetVersion();
        installedVersion =
            $"{version.Major}.{version.Minor}.{version.Revision}";
        RuntimeCapability capability =
            RuntimeCapabilities.EvaluateSandbox(
                capabilityContext() with
                {
                    InstalledRuntimeVersion = installedVersion
                },
                RuntimeOperation.SandboxStreamProcess);
        if (!capability.IsAvailable)
        {
            throw new SandboxCapabilityUnavailableException(
                "Stream-mode sandbox process capability is unavailable.");
        }

        return new SdkRelayProcess(
            container.CreateProcess(
                new ProcessSettings
                {
                    CommandLine = new List<string>(argv),
                    OutputMode = ProcessOutputMode.Stream,
                    EnableStandardInput = true
                }));
    }

    public Task<int> KillInContainerAsync(
        uint containerPid,
        CancellationToken token) =>
        SandboxCommandRunner.StopPidInContainerAsync(
            this,
            containerPid,
            token);

    public void Dispose() => container.Dispose();
}

internal sealed class SdkNativeProcess : ISandboxNativeProcess
{
    private readonly SdkProcess process;
    private readonly ProcessOutputHandler outputHandler;
    private readonly ProcessOutputHandler errorHandler;
    private readonly ProcessExitHandler exitHandler;

    public event Action<ReadOnlyMemory<byte>>? StandardOutput;
    public event Action<ReadOnlyMemory<byte>>? StandardError;
    public event Action<int>? Exited;

    public SdkNativeProcess(SdkProcess process)
    {
        this.process = process;
        outputHandler = data => StandardOutput?.Invoke(data ?? []);
        errorHandler = data => StandardError?.Invoke(data ?? []);
        exitHandler = code => Exited?.Invoke(code);
        process.OutputReceived += outputHandler;
        process.ErrorReceived += errorHandler;
        process.Exited += exitHandler;
    }

    public void Start() => process.Start();

    public void Dispose()
    {
        process.OutputReceived -= outputHandler;
        process.ErrorReceived -= errorHandler;
        process.Exited -= exitHandler;
        StandardOutput = null;
        StandardError = null;
        Exited = null;
        process.Dispose();
    }
}

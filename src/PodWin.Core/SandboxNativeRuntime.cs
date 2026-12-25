using System.Collections.Immutable;

namespace PodWin.Core;

public enum SandboxNativeSignal { Terminate, Kill }

// One native session. The App adapts the SDK Session to this; Core never sees SDK types.
public interface ISandboxNativeSession : IDisposable
{
    event Action? Terminated;
    void Start();
    void Terminate();
    // Cancellation asks the runtime to stop the pull; the task still settles only after native work ends.
    Task PullImageAsync(string imageReference, CancellationToken token);
    // Creates the container in Created state. networkDisabled=true means no networking at all.
    ISandboxNativeContainer CreateContainer(string imageReference, bool networkDisabled);
    ISandboxNativeContainer OpenContainer(string exactContainerId);
}

public interface ISandboxNativeContainer : IDisposable
{
    string Id { get; }
    bool IsRunning { get; }
    // The proof of a stop: WSLc says that the container ended. "Not running" can also mean that WSLc can't tell.
    bool HasEnded { get; }
    void Start();
    // "Stop" is the domain term for halting a container; it is a VB keyword, so CA1716 is a false positive here.
    #pragma warning disable CA1716
    void Stop(SandboxNativeSignal signal, TimeSpan timeout);
    #pragma warning restore CA1716
    void Delete(bool force);
    ISandboxNativeProcess CreateProcess(ImmutableArray<string> argv);
    ISandboxNativeProcess CreateProcess(
        ImmutableArray<string> argv, ImmutableDictionary<string, string> environment) =>
        environment.IsEmpty ? CreateProcess(argv) :
            throw new SandboxCapabilityUnavailableException(
                "Process environment variables are not supported by this container.");
    ISandboxRelayProcess CreateRelayProcess(ImmutableArray<string> argv) =>
        throw new SandboxCapabilityUnavailableException(
            "Relay processes are not supported by this container.");
    Task<int> KillInContainerAsync(uint containerPid, CancellationToken token) =>
        throw new SandboxCapabilityUnavailableException("In-container kill is not supported by this container.");
}

// Streams exist only after Start. Exited fires once; host-side Process.Signal is not supported.
public interface ISandboxRelayProcess : IDisposable
{
    event Action<int>? Exited;
    void Start();
    Stream Input { get; }
    Stream Output { get; }
#pragma warning disable CA1716
    Stream Error { get; }
#pragma warning restore CA1716
}

public interface ISandboxNativeProcess : IDisposable
{
    event Action<ReadOnlyMemory<byte>>? StandardOutput;
    event Action<ReadOnlyMemory<byte>>? StandardError;
    event Action<int>? Exited;
    void Start();
}

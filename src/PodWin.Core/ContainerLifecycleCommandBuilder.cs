using System.Collections.ObjectModel;
using System.Globalization;

namespace PodWin.Core;

public enum ContainerKillSignal
{
    Interrupt,
    Kill,
    Terminate
}

/// <summary>
/// Builds exact-session lifecycle argv without authorizing or executing a mutation.
/// Grammar reviewed at Microsoft/WSL commit ce886386d3093e339593e2729a0721972546fa69:
/// src/windows/wslc/commands/Container{Start,Stop,Restart,Kill,Remove}Command.cpp,
/// src/windows/wslc/arguments/ArgumentDefinitions.h, and SpecParsing.cpp.
/// </summary>
public static class ContainerLifecycleCommandBuilder
{
    public const int MinimumTimeoutSeconds = 1;
    public const int MaximumTimeoutSeconds = 300;

    public static IReadOnlyList<string> BuildStart(
        RuntimeSession session, string containerId, RuntimeCapabilityContext capabilities) =>
        Build(session, containerId, capabilities, "start");

    public static IReadOnlyList<string> BuildStop(
        RuntimeSession session, string containerId, RuntimeCapabilityContext capabilities, int? timeoutSeconds = null)
    {
        List<string> options = [];
        AddTimeout(options, "--time", timeoutSeconds);
        return Build(session, containerId, capabilities, "stop", options);
    }

    public static IReadOnlyList<string> BuildRestart(
        RuntimeSession session, string containerId, RuntimeCapabilityContext capabilities, int? timeoutSeconds = null)
    {
        List<string> options = [];
        AddTimeout(options, "--timeout", timeoutSeconds);
        return Build(session, containerId, capabilities, "restart", options);
    }

    public static IReadOnlyList<string> BuildKill(
        RuntimeSession session, string containerId, RuntimeCapabilityContext capabilities, ContainerKillSignal? signal = null)
    {
        List<string> options = [];
        if (signal is { } value)
        {
            options.Add("--signal");
            options.Add(value switch
            {
                ContainerKillSignal.Interrupt => "SIGINT",
                ContainerKillSignal.Kill => "SIGKILL",
                ContainerKillSignal.Terminate => "SIGTERM",
                _ => throw new ArgumentOutOfRangeException(nameof(signal), "Select a supported container kill signal.")
            });
        }

        return Build(session, containerId, capabilities, "kill", options);
    }

    public static IReadOnlyList<string> BuildRemove(
        RuntimeSession session, string containerId, RuntimeCapabilityContext capabilities,
        bool force = false, bool removeVolumes = false)
    {
        List<string> options = [];
        if (force)
            options.Add("--force");
        if (removeVolumes)
            options.Add("--volumes");
        return Build(session, containerId, capabilities, "rm", options);
    }

    internal static void ValidateContainerId(string containerId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(containerId);
        if (containerId.Length != 64 || containerId.Any(character => !char.IsAsciiHexDigit(character)))
            throw new ArgumentException("Select a full container ID.", nameof(containerId));
    }

    private static ReadOnlyCollection<string> Build(
        RuntimeSession session,
        string containerId,
        RuntimeCapabilityContext capabilities,
        string command,
        IReadOnlyList<string>? options = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(capabilities);
        if (session.Id < 0 || !ContainerRunCommandBuilder.IsToken(session.Name) || session.Name.StartsWith('-'))
            throw new ArgumentException("Select an exact existing session.", nameof(session));
        ValidateContainerId(containerId);

        var capability = RuntimeCapabilities.Evaluate(capabilities, RuntimeOperation.ContainerCreateStartStopDelete);
        if (!capability.IsAvailable)
            throw new NotSupportedException(string.Join(" ", capability.UnavailableReasons));
        if (!RuntimeCapabilities.IsReviewedClientVersion(capabilities.ClientVersion))
            throw new NotSupportedException("CLI preview requires a reviewed WSLc client version.");

        List<string> arguments = ["--session", session.Name, "container", command];
        if (options is not null)
            arguments.AddRange(options);
        arguments.Add(containerId);
        return Array.AsReadOnly(arguments.ToArray());
    }

    private static void AddTimeout(List<string> options, string option, int? timeoutSeconds)
    {
        if (timeoutSeconds is null)
            return;
        if (timeoutSeconds is < MinimumTimeoutSeconds or > MaximumTimeoutSeconds)
            throw new ArgumentOutOfRangeException(
                nameof(timeoutSeconds),
                $"Timeout must be between {MinimumTimeoutSeconds} and {MaximumTimeoutSeconds} seconds.");

        options.Add(option);
        options.Add(timeoutSeconds.Value.ToString(CultureInfo.InvariantCulture));
    }
}

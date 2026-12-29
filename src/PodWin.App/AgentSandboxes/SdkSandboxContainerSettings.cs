using System.Collections.Immutable;
using Microsoft.WSL.Containers;
using PodWin.Core;

namespace PodWin.App.AgentSandboxes;

/// <summary>
/// The one place that sets what a sandbox container may do. An agent sandbox and a trial sandbox both get exactly these
/// settings. A test builds them with stand-ins for the SDK types and compares the whole object.
/// </summary>
internal static class SdkSandboxContainerSettings
{
    // keeps the container alive without a shell; workloads run as separate processes.
    internal static readonly ImmutableArray<string> InitCommand = ["sleep", "2147483647"];

    // Every Linux capability is removed, and none is added back. This narrows what root in the container can do. It is no
    // proof of isolation. A WSLc runtime before 3.1.0 refuses a container that asks for this, so there it is left out, and the
    // review of the sandbox says so (SandboxPrivileges).
    internal const string AllCapabilities = "ALL";

    public static ContainerSettings Build(string imageReference, bool removePrivileges) => new(imageReference)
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
        Privileged = false,
        CapabilityDrops = removePrivileges ? new List<string> { AllCapabilities } : []
    };
}

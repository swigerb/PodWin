using Microsoft.WSL.Containers;
using PodWin.Core;
using ContainerPortMapping = Microsoft.WSL.Containers.ContainerPortMapping;

namespace PodWin.App;

/// <summary>
/// The one place that turns a reviewed create request into the SDK's container settings. A test builds these settings
/// with stand-ins for the SDK types and compares the whole object, so a setting can't change without a test noticing.
/// </summary>
internal static class SdkOrdinaryContainerSettings
{
    public static ContainerSettings Build(OrdinaryNativeCreateSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        // The SDK has no restart policy setting, so a Run that has one takes the command line route. Sending it here would
        // drop the policy without a word.
        if (spec.Restart != OrdinaryRestartPolicy.No)
            throw new InvalidOperationException("The SDK can't carry a restart policy.");

        var settings = new ContainerSettings(spec.ImageName)
        {
            Name = spec.Name,
            NetworkingMode = ContainerNetworkingMode.Bridged,
            EnableAutoRemove = false,
            EnableGpu = false,
            Privileged = false,
            HostName = string.Empty,
            DomainName = string.Empty,
            PortMappings = [.. spec.Ports.Select(port => new ContainerPortMapping(
                (ushort)port.HostPort,
                (ushort)port.ContainerPort,
                PortProtocol.TCP)
            {
                WindowsAddress = new Windows.Networking.HostName("127.0.0.1")
            })],
            // WSLc would create a folder that is missing. The Run has checked every folder by now, and checks it again
            // right before this request is sent.
            Volumes = [.. spec.Mounts
                .Where(mount => mount.Kind == OrdinaryRunMountKind.WindowsFolder)
                .Select(mount => new ContainerVolume(mount.Source, mount.ContainerPath, mount.ReadOnly))],
            NamedVolumes = [.. spec.Mounts
                .Where(mount => mount.Kind == OrdinaryRunMountKind.Volume)
                .Select(mount => new ContainerNamedVolume(mount.Source, mount.ContainerPath, mount.ReadOnly))]
        };
        if (!spec.Command.IsEmpty || spec.WorkingDirectory.Length > 0 || !spec.Environment.IsDefaultOrEmpty)
        {
            // An empty command line is not sent, so the image keeps its own entry point and command. WSLc adds these
            // environment values to the image's own and replaces a value of the same name.
            settings.InitProcess = new ProcessSettings
            {
                CommandLine = [.. spec.Command],
                OutputMode = ProcessOutputMode.Discard,
                EnableStandardInput = false,
                WorkingDirectory = spec.WorkingDirectory,
                EnvironmentVariables = spec.Environment.IsDefaultOrEmpty
                    ? new Dictionary<string, string>()
                    : spec.Environment.ToDictionary(variable => variable.Name, variable => variable.Value.Reveal(), StringComparer.Ordinal)
            };
        }

        return settings;
    }
}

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
            Volumes = [],
            NamedVolumes = []
        };
        if (!spec.Command.IsEmpty || spec.WorkingDirectory.Length > 0)
        {
            // An empty command line is not sent, so the image keeps its own entry point and command.
            settings.InitProcess = new ProcessSettings
            {
                CommandLine = [.. spec.Command],
                OutputMode = ProcessOutputMode.Discard,
                EnableStandardInput = false,
                WorkingDirectory = spec.WorkingDirectory,
                EnvironmentVariables = new Dictionary<string, string>()
            };
        }

        return settings;
    }
}

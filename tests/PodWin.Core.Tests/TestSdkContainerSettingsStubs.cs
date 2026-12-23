namespace Microsoft.WSL.Containers;

// Stand-ins for the WinRT projection of Microsoft.WSL.Containers 3.1.0 (src/windows/WslcSDK/winrt/wslcsdk.idl).
// Only what SdkOrdinaryContainerSettings touches, with the defaults of the real classes: every text is empty and
// every collection is empty. They record what the code sets and never call anything.
internal enum ContainerNetworkingMode { None = 0, Bridged = 1 }

internal enum PortProtocol { TCP = 0, UDP = 1 }

internal enum ProcessOutputMode { Discard = 0, Stream = 1, Event = 2 }

internal enum ContainerState { Invalid = 0, Created = 1, Running = 2, Exited = 3, Deleted = 4 }

internal sealed class ContainerPortMapping(ushort windowsPort, ushort containerPort, PortProtocol protocol)
{
    public ushort WindowsPort { get; set; } = windowsPort;
    public ushort ContainerPort { get; set; } = containerPort;
    public PortProtocol Protocol { get; set; } = protocol;
    public Windows.Networking.HostName? WindowsAddress { get; set; }
}

internal sealed class ContainerVolume(string windowsPath, string containerPath, bool readOnly)
{
    public string WindowsPath { get; set; } = windowsPath;
    public string ContainerPath { get; set; } = containerPath;
    public bool ReadOnly { get; set; } = readOnly;
}

internal sealed class ContainerNamedVolume(string name, string containerPath, bool readOnly)
{
    public string Name { get; set; } = name;
    public string ContainerPath { get; set; } = containerPath;
    public bool ReadOnly { get; set; } = readOnly;
}

internal sealed class ContainerNetwork(string name)
{
    public string Name { get; set; } = name;
    public IList<string> Aliases { get; set; } = new List<string>();
    public Windows.Networking.HostName? IPv4Address { get; set; }
    public Windows.Networking.HostName? IPv6Address { get; set; }
}

internal sealed class ProcessSettings
{
    public string WorkingDirectory { get; set; } = "";
    public IList<string> CommandLine { get; set; } = new List<string>();
    public IDictionary<string, string> EnvironmentVariables { get; set; } = new Dictionary<string, string>();
    public ProcessOutputMode OutputMode { get; set; } = ProcessOutputMode.Discard;
    public bool EnableStandardInput { get; set; }
}

internal sealed class ContainerSettings(string imageName)
{
    public string ImageName { get; set; } = imageName;
    public string Name { get; set; } = "";
    public ProcessSettings? InitProcess { get; set; }
    public ContainerNetworkingMode? NetworkingMode { get; set; }
    public string HostName { get; set; } = "";
    public string DomainName { get; set; } = "";
    public bool EnableAutoRemove { get; set; }
    public bool EnableGpu { get; set; }
    public bool Privileged { get; set; }
    public IList<ContainerPortMapping> PortMappings { get; set; } = new List<ContainerPortMapping>();
    public IList<ContainerVolume> Volumes { get; set; } = new List<ContainerVolume>();
    public IList<ContainerNamedVolume> NamedVolumes { get; set; } = new List<ContainerNamedVolume>();
    public IList<ContainerNetwork> Networks { get; set; } = new List<ContainerNetwork>();
    public IList<string> CapabilityAdditions { get; set; } = new List<string>();
    public IList<string> CapabilityDrops { get; set; } = new List<string>();
}

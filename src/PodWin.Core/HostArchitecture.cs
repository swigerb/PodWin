using System.Runtime.InteropServices;

namespace PodWin.Core;

/// <summary>Maps the OS and process architectures to the qualification axis; never trusts the process alone.</summary>
public static class HostArchitecture
{
    public static RuntimeArchitecture Current() =>
        Map(RuntimeInformation.OSArchitecture, RuntimeInformation.ProcessArchitecture);

    public static RuntimeArchitecture Map(Architecture osArchitecture, Architecture processArchitecture) =>
        (osArchitecture, processArchitecture) switch
        {
            (Architecture.X64, Architecture.X64) => RuntimeArchitecture.X64,
            (Architecture.Arm64, _) => RuntimeArchitecture.Arm64,
            _ => RuntimeArchitecture.Unknown
        };
}

using System.Collections.Immutable;

namespace PodWin.Core;

/// <summary>
/// Everything PodWin sets on the WSLc session of an agent sandbox. The App copies these values onto the SDK object and
/// sets nothing else, so a test can hold the whole list. HostLoopback is not a member on purpose: WSLc keeps a
/// container away from this PC's localhost unless a host name is set, and PodWin never sets one.
/// </summary>
public sealed record SandboxSessionSettings(
    uint CpuCount, uint MemorySizeInMB, TimeSpan BootTimeout, bool EnableGpu)
{
    public static SandboxSessionSettings For(SessionCreationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return new(request.CpuCount, request.MemorySizeInMB, TimeSpan.FromSeconds(90), false);
    }
}

/// <summary>
/// WSLc 3.1.0 has no switch that turns off its copy of the Windows proxy settings. It creates a container's
/// environment from the init process's variables and then adds http_proxy, https_proxy and no_proxy (both cases) and
/// WSL_PAC_URL from Windows, except for a name that the init process already sets (WSLCProxy.cpp, AddProxyEnvironmentDefaults;
/// WSLCContainer.cpp, Create). A sandbox container therefore sets all of them to empty, so no proxy address from this PC
/// reaches an agent's environment.
/// </summary>
public static class SandboxContainerEnvironment
{
    public static ImmutableDictionary<string, string> ProxyFree { get; } =
        ImmutableDictionary.CreateRange(
            StringComparer.Ordinal,
            new[]
            {
                "http_proxy", "HTTP_PROXY", "https_proxy", "HTTPS_PROXY",
                "no_proxy", "NO_PROXY", "WSL_PAC_URL"
            }.Select(name => KeyValuePair.Create(name, "")));
}

using System.Reflection;

namespace PodWin.Core.Tests;

public sealed class SandboxNativeSettingsTests
{
    // Every variable that WSLc 3.1.0 can put into a container's environment from the Windows proxy settings:
    // src/windows/common/LxssHttpProxy.cpp (HttpProxySettings::AddToEnvironment) with the names from LxssHttpProxy.h.
    private static readonly string[] namesWslcCanAdd =
    [
        "http_proxy", "HTTP_PROXY", "https_proxy", "HTTPS_PROXY", "no_proxy", "NO_PROXY", "WSL_PAC_URL"
    ];

    [Theory]
    [InlineData(1u, 256u)]
    [InlineData(2u, 2048u)]
    [InlineData(64u, 65536u)]
    public void TheSessionSettingsAreExactlyTheseValues(uint cpuCount, uint memorySizeInMB)
    {
        var settings = SandboxSessionSettings.For(new SessionCreationRequest("name", cpuCount, memorySizeInMB));

        Assert.Equal(new SandboxSessionSettings(cpuCount, memorySizeInMB, TimeSpan.FromSeconds(90), false), settings);
    }

    [Fact]
    public void TheSessionSettingsHaveNoMemberForHostLoopbackOrAnythingElse()
    {
        var members = typeof(SandboxSessionSettings)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => property.Name != "EqualityContract")
            .Select(property => property.Name)
            .Order(StringComparer.Ordinal);

        Assert.Equal(["BootTimeout", "CpuCount", "EnableGpu", "MemorySizeInMB"], members);
    }

    [Fact]
    public void ProxyFreeSetsEveryVariableThatWslcCanAddToEmpty()
    {
        Assert.Equal(namesWslcCanAdd.Order(StringComparer.Ordinal), SandboxContainerEnvironment.ProxyFree.Keys.Order(StringComparer.Ordinal));
        Assert.All(SandboxContainerEnvironment.ProxyFree, pair => Assert.Equal("", pair.Value));
    }

    [Fact]
    public void WslcAddsNoProxyVariableWhenTheInitProcessSetsThemAll()
    {
        var windowsProxy = namesWslcCanAdd.Select(name => $"{name}=proxy.example:8080").ToArray();

        var withoutOurs = AddProxyEnvironmentDefaults([], windowsProxy);
        var withOurs = AddProxyEnvironmentDefaults(
            [.. SandboxContainerEnvironment.ProxyFree.Select(pair => $"{pair.Key}={pair.Value}")], windowsProxy);

        // The first call is the control: without the explicit entries WSLc copies the Windows proxy in.
        Assert.Equal(windowsProxy, withoutOurs);
        Assert.Equal(namesWslcCanAdd.Order(StringComparer.Ordinal).Select(name => $"{name}="),
            withOurs.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void WslcStillAddsAVariableThatOurEnvironmentLeavesOut()
    {
        var withoutPac = SandboxContainerEnvironment.ProxyFree
            .Where(pair => pair.Key != "WSL_PAC_URL")
            .Select(pair => $"{pair.Key}={pair.Value}")
            .ToList();

        var result = AddProxyEnvironmentDefaults(withoutPac, ["WSL_PAC_URL=http://wpad/wpad.dat"]);

        Assert.Contains("WSL_PAC_URL=http://wpad/wpad.dat", result);
    }

    // The rule of src/windows/common/wslc/WSLCProxy.cpp (AddProxyEnvironmentDefaults), WSL 3.1.0: a default is not
    // added when the explicit environment sets the same name, or any case variant of a proxy name.
    private static List<string> AddProxyEnvironmentDefaults(List<string> environment, IEnumerable<string> defaults)
    {
        (string Lower, string Upper)[] proxyNames =
            [("http_proxy", "HTTP_PROXY"), ("https_proxy", "HTTPS_PROXY"), ("no_proxy", "NO_PROXY")];
        var explicitCount = environment.Count;
        static string NameOf(string entry)
        {
            var index = entry.IndexOf('=');
            return index < 0 ? entry : entry[..index];
        }
        foreach (var entry in defaults)
        {
            var name = NameOf(entry);
            var aliases = proxyNames.Where(pair => name == pair.Lower || name == pair.Upper).ToArray();
            if (aliases.Length > 0 && environment.Take(explicitCount).Any(
                    value => NameOf(value) == aliases[0].Lower || NameOf(value) == aliases[0].Upper))
                continue;
            if (!environment.Any(value => NameOf(value) == name))
                environment.Add(entry);
        }
        return environment;
    }
}

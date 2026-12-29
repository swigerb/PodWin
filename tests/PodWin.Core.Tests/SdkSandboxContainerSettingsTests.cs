using PodWin.App.AgentSandboxes;
using PodWin.Core;

namespace PodWin.Core.Tests;

// Builds the real mapping code against stand-ins for the SDK types and compares the whole settings object.
public sealed class SdkSandboxContainerSettingsTests
{
    // An older WSLc refuses a container that asks to remove capabilities, so there the list stays empty.
    [Theory]
    [InlineData(true, "[\"ALL\"]")]
    [InlineData(false, "[]")]
    public void ASandboxHasNoNetworkIsNotPrivilegedAndLosesEveryCapabilityWhenWslcCanRemoveThem(bool remove, string drops)
    {
        var proxyFree = string.Join(", ", SandboxContainerEnvironment.ProxyFree
            .OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => $"{pair.Key}=\"{pair.Value}\""));

        Assert.Equal(
            $$"""
            ContainerSettings
              CapabilityAdditions = []
              CapabilityDrops = {{drops}}
              DomainName = ""
              EnableAutoRemove = False
              EnableGpu = False
              HostName = ""
              ImageName = "synthetic/agent:latest"
              InitProcess = ProcessSettings
                CommandLine = ["sleep", "2147483647"]
                EnableStandardInput = False
                EnvironmentVariables = {{{proxyFree}}}
                OutputMode = Discard
                WorkingDirectory = ""
              Name = ""
              NamedVolumes = []
              NetworkingMode = None
              Networks = []
              PortMappings = []
              Privileged = False
              Volumes = []
            """.ReplaceLineEndings("\n"),
            SdkOrdinaryContainerSettingsTests.Dump(SdkSandboxContainerSettings.Build("synthetic/agent:latest", remove)));
    }

    // The agent sandbox and the trial sandbox share one native session type, so one call hands over the settings of both.
    [Fact]
    public void TheAgentAndTheTrialSandboxGetTheirSettingsFromThisOnePlace()
    {
        var folder = AppFolder();
        var sources = Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj"))
            .ToDictionary(path => Path.GetFileName(path) + "|" + path, File.ReadAllText);

        Assert.Equal(["SdkNativeSandbox.cs"], Files("SdkSandboxContainerSettings.Build("));
        Assert.Equal(["SdkSandboxOwner.cs"], Files("new SdkNativeSession("));
        Assert.Contains("session.CreateContainer(SdkSandboxContainerSettings.Build(imageReference, removePrivileges))",
            sources.Single(pair => pair.Key.StartsWith("SdkNativeSandbox.cs|", StringComparison.Ordinal)).Value);

        string[] Files(string text) =>
            [.. sources.Where(pair => pair.Value.Contains(text, StringComparison.Ordinal)).Select(pair => pair.Key.Split('|')[0])];
    }

    private static string AppFolder()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "PodWin.slnx")))
                return Path.Combine(directory.FullName, "src", "PodWin.App");
        throw new DirectoryNotFoundException("The repository was not found.");
    }
}

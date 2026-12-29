using System.Collections;
using System.Collections.Immutable;
using System.Globalization;
using System.Reflection;
using System.Text;
using PodWin.App;
using PodWin.Core;

namespace PodWin.Core.Tests;

// Builds the real mapping code against stand-ins for the SDK types (TestSdkContainerSettingsStubs) and compares the whole
// settings object, property by property, so a setting can't change, appear or disappear without a test noticing.
public sealed class SdkOrdinaryContainerSettingsTests
{
    private const string image = "synthetic/run:latest";
    private static readonly OrdinaryRunPort loopback = new("127.0.0.1", 8080, 80);

    [Fact]
    public void ARunWithoutNewFieldsSendsExactlyTheSettingsThatShippedBeforeTheRunFormGrew()
    {
        var spec = new OrdinaryNativeCreateSpec(image, "run-337", ImmutableArray.Create("sh", "-c", "echo ok"), loopback);

        AssertSettings(
            """
            ContainerSettings
              CapabilityAdditions = []
              CapabilityDrops = []
              DomainName = ""
              EnableAutoRemove = False
              EnableGpu = False
              HostName = ""
              ImageName = "synthetic/run:latest"
              InitProcess = ProcessSettings
                CommandLine = ["sh", "-c", "echo ok"]
                EnableStandardInput = False
                EnvironmentVariables = {}
                OutputMode = Discard
                WorkingDirectory = ""
              Name = "run-337"
              NamedVolumes = []
              NetworkingMode = Bridged
              Networks = []
              PortMappings = [ContainerPortMapping
                ContainerPort = 80
                Protocol = TCP
                WindowsAddress = host("127.0.0.1")
                WindowsPort = 8080]
              Privileged = False
              Volumes = []
            """,
            spec);
    }

    [Fact]
    public void ARunWithoutACommandOrAPortLeavesTheImageCommandAndNetworkAlone()
    {
        var spec = new OrdinaryNativeCreateSpec(image, "run-337", ImmutableArray<string>.Empty, null);

        AssertSettings(
            """
            ContainerSettings
              CapabilityAdditions = []
              CapabilityDrops = []
              DomainName = ""
              EnableAutoRemove = False
              EnableGpu = False
              HostName = ""
              ImageName = "synthetic/run:latest"
              InitProcess = null
              Name = "run-337"
              NamedVolumes = []
              NetworkingMode = Bridged
              Networks = []
              PortMappings = []
              Privileged = False
              Volumes = []
            """,
            spec);
    }

    [Fact]
    public void AWorkingDirectoryGoesToTheInitProcessAndAnEmptyCommandStaysEmptySoTheImageKeepsItsOwn()
    {
        var spec = new OrdinaryNativeCreateSpec(image, "run-337", ImmutableArray<string>.Empty, ImmutableArray<OrdinaryRunPort>.Empty)
        {
            WorkingDirectory = "/srv/app"
        };

        AssertSettings(
            """
            ContainerSettings
              CapabilityAdditions = []
              CapabilityDrops = []
              DomainName = ""
              EnableAutoRemove = False
              EnableGpu = False
              HostName = ""
              ImageName = "synthetic/run:latest"
              InitProcess = ProcessSettings
                CommandLine = []
                EnableStandardInput = False
                EnvironmentVariables = {}
                OutputMode = Discard
                WorkingDirectory = "/srv/app"
              Name = "run-337"
              NamedVolumes = []
              NetworkingMode = Bridged
              Networks = []
              PortMappings = []
              Privileged = False
              Volumes = []
            """,
            spec);
    }

    [Fact]
    public void AWorkingDirectoryAndACommandTravelTogether()
    {
        var spec = new OrdinaryNativeCreateSpec(image, "run-337", ImmutableArray.Create("node", "server.js"), ImmutableArray<OrdinaryRunPort>.Empty)
        {
            WorkingDirectory = "/srv/app"
        };

        var settings = SdkOrdinaryContainerSettings.Build(spec);

        Assert.Equal(["node", "server.js"], settings.InitProcess!.CommandLine);
        Assert.Equal("/srv/app", settings.InitProcess.WorkingDirectory);
    }

    [Fact]
    public void EnvironmentValuesAloneLeaveTheCommandLineEmptySoTheImageKeepsItsEntryPointAndCommand()
    {
        var spec = new OrdinaryNativeCreateSpec(image, "run-337", ImmutableArray<string>.Empty, ImmutableArray<OrdinaryRunPort>.Empty)
        {
            Environment =
            [
                new("POSTGRES_USER", new RunSecretText("app"), false),
                new("POSTGRES_PASSWORD", new RunSecretText("p@ss w=rd"), true)
            ]
        };

        AssertSettings(
            """
            ContainerSettings
              CapabilityAdditions = []
              CapabilityDrops = []
              DomainName = ""
              EnableAutoRemove = False
              EnableGpu = False
              HostName = ""
              ImageName = "synthetic/run:latest"
              InitProcess = ProcessSettings
                CommandLine = []
                EnableStandardInput = False
                EnvironmentVariables = {POSTGRES_PASSWORD="p@ss w=rd", POSTGRES_USER="app"}
                OutputMode = Discard
                WorkingDirectory = ""
              Name = "run-337"
              NamedVolumes = []
              NetworkingMode = Bridged
              Networks = []
              PortMappings = []
              Privileged = False
              Volumes = []
            """,
            spec);
    }

    [Fact]
    public void EnvironmentValuesTravelWithACommandAndAWorkingDirectory()
    {
        var spec = new OrdinaryNativeCreateSpec(image, "run-337", ImmutableArray.Create("node", "server.js"), ImmutableArray<OrdinaryRunPort>.Empty)
        {
            WorkingDirectory = "/srv/app",
            Environment = [new("MODE", new RunSecretText("production"), false)]
        };

        var process = SdkOrdinaryContainerSettings.Build(spec).InitProcess!;

        Assert.Equal(["node", "server.js"], process.CommandLine);
        Assert.Equal("/srv/app", process.WorkingDirectory);
        Assert.Equal("production", Assert.Single(process.EnvironmentVariables).Value);
    }

    [Fact]
    public void FoldersAndVolumesAreSentAsTheirOwnKindsInTheOrderOfTheForm()
    {
        var spec = new OrdinaryNativeCreateSpec(image, "run-337", ImmutableArray<string>.Empty, ImmutableArray<OrdinaryRunPort>.Empty)
        {
            Mounts =
            [
                new(OrdinaryRunMountKind.WindowsFolder, @"C:\Projects\app", "/srv/app", true),
                new(OrdinaryRunMountKind.Volume, "pgdata", "/var/lib/postgresql/data", false),
                new(OrdinaryRunMountKind.WindowsFolder, @"D:\Shared", "/shared", false)
            ]
        };

        AssertSettings(
            """
            ContainerSettings
              CapabilityAdditions = []
              CapabilityDrops = []
              DomainName = ""
              EnableAutoRemove = False
              EnableGpu = False
              HostName = ""
              ImageName = "synthetic/run:latest"
              InitProcess = null
              Name = "run-337"
              NamedVolumes = [ContainerNamedVolume
                ContainerPath = "/var/lib/postgresql/data"
                Name = "pgdata"
                ReadOnly = False]
              NetworkingMode = Bridged
              Networks = []
              PortMappings = []
              Privileged = False
              Volumes = [ContainerVolume
                ContainerPath = "/srv/app"
                ReadOnly = True
                WindowsPath = "C:\Projects\app", ContainerVolume
                ContainerPath = "/shared"
                ReadOnly = False
                WindowsPath = "D:\Shared"]
            """,
            spec);
    }

    [Theory]
    [InlineData(OrdinaryRestartPolicy.OnFailure)]
    [InlineData(OrdinaryRestartPolicy.Always)]
    [InlineData(OrdinaryRestartPolicy.UnlessStopped)]
    public void ARestartPolicyIsRefusedHereBecauseTheSdkHasNoSettingForItAndMustNotDropIt(OrdinaryRestartPolicy policy)
    {
        var spec = new OrdinaryNativeCreateSpec(image, "run-337", ImmutableArray<string>.Empty, ImmutableArray<OrdinaryRunPort>.Empty)
        {
            Restart = policy
        };

        Assert.Throws<InvalidOperationException>(() => SdkOrdinaryContainerSettings.Build(spec));
    }

    [Fact]
    public void SeveralPortsAreEachPublishedOnLoopbackInTheOrderOfTheForm()
    {
        var spec = new OrdinaryNativeCreateSpec(
            image, "run-337", ImmutableArray<string>.Empty, [loopback, new("127.0.0.1", 5432, 5432)]);

        AssertSettings(
            """
            ContainerSettings
              CapabilityAdditions = []
              CapabilityDrops = []
              DomainName = ""
              EnableAutoRemove = False
              EnableGpu = False
              HostName = ""
              ImageName = "synthetic/run:latest"
              InitProcess = null
              Name = "run-337"
              NamedVolumes = []
              NetworkingMode = Bridged
              Networks = []
              PortMappings = [ContainerPortMapping
                ContainerPort = 80
                Protocol = TCP
                WindowsAddress = host("127.0.0.1")
                WindowsPort = 8080, ContainerPortMapping
                ContainerPort = 5432
                Protocol = TCP
                WindowsAddress = host("127.0.0.1")
                WindowsPort = 5432]
              Privileged = False
              Volumes = []
            """,
            spec);
    }

    private static void AssertSettings(string expected, OrdinaryNativeCreateSpec spec) =>
        Assert.Equal(expected.ReplaceLineEndings("\n"), Dump(SdkOrdinaryContainerSettings.Build(spec)));

    // Writes every public property of the stand-ins, in name order, so nothing that the mapping sets can go unseen.
    internal static string Dump(object value)
    {
        var text = new StringBuilder();
        Write(text, value, 0);
        return text.ToString();
    }

    private static void Write(StringBuilder text, object? value, int indent)
    {
        switch (value)
        {
            case null:
                text.Append("null");
                break;
            case string literal:
                text.Append('"').Append(literal).Append('"');
                break;
            case Windows.Networking.HostName host:
                text.Append("host(\"").Append(host.CanonicalName).Append("\")");
                break;
            case IDictionary<string, string> map:
                text.Append('{')
                    .Append(string.Join(", ", map.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                        .Select(pair => $"{pair.Key}=\"{pair.Value}\"")))
                    .Append('}');
                break;
            case IEnumerable sequence:
                var items = sequence.Cast<object?>().ToArray();
                text.Append('[');
                for (var index = 0; index < items.Length; index++)
                {
                    if (index > 0)
                        text.Append(", ");
                    Write(text, items[index], indent);
                }
                text.Append(']');
                break;
            case Enum or bool:
                text.Append(value);
                break;
            case IFormattable formattable:
                text.Append(formattable.ToString(null, CultureInfo.InvariantCulture));
                break;
            default:
                text.Append(value.GetType().Name);
                foreach (var property in value.GetType()
                             .GetProperties(BindingFlags.Public | BindingFlags.Instance)
                             .OrderBy(property => property.Name, StringComparer.Ordinal))
                {
                    text.Append('\n').Append(' ', indent + 2).Append(property.Name).Append(" = ");
                    Write(text, property.GetValue(value), indent + 2);
                }
                break;
        }
    }
}

using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class RunConfigurationErrorCodeTests
{
    private const string imageId = "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private static readonly ImageSummary image = new(imageId, "synthetic/run", "latest", "1");
    private static readonly RuntimeSession target = new(7, "owned");
    private static readonly RuntimeCapabilityContext known = new(
        "3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);

    private const string imageField = "Image";
    private const string portField = "Ports[0]";

    // Others lists every other error the same input yields, so an extra wrong code anywhere fails the row.
    private sealed record Row(
        Func<OrdinaryContainerRunValidation> Run,
        string Field,
        string Message,
        RunConfigurationErrorCode Code,
        (string Field, RunConfigurationErrorCode Code)[] Others);

    private static readonly (string Field, RunConfigurationErrorCode Code)[] none = [];

    private static readonly Row[] rows =
    [
        new(() => Run(Cfg(name: null)), "Name",
            "A container name is required.", RunConfigurationErrorCode.NameRequired, none),
        new(() => Run(Cfg(name: "-bad")), "Name",
            "Use an alphanumeric first character, followed by letters, digits, _, . or -.",
            RunConfigurationErrorCode.NameInvalid, none),
        new(() => Run(Cfg(), host: new() { ContainerNames = [Cfg().Name!] }), "Name",
            "Another container has this name.", RunConfigurationErrorCode.NameInUse, none),
        new(() => Run(Cfg(command: ["sh", ""])), "Command[1]",
            "Command elements cannot be empty.", RunConfigurationErrorCode.CommandArgumentEmpty, none),
        new(() => Run(Cfg(command: ["sh", "a\0b"])), "Command[1]",
            "Provide a nonempty executable and NUL-free arguments.", RunConfigurationErrorCode.CommandArgumentInvalid, none),
        new(() => Run(Cfg(command: [" "])), "Command[0]",
            "Provide a nonempty executable and NUL-free arguments.", RunConfigurationErrorCode.CommandArgumentInvalid, none),
        new(() => Run(Cfg(nullCommand: true)), "Command",
            "Provide an argv list, or an empty list to use the image command.",
            RunConfigurationErrorCode.CommandArgumentInvalid, none),
        new(() => Run(Cfg(), image: new("", "", "<none>", "1")), imageField,
            "Use a non-dangling image row.", RunConfigurationErrorCode.ImageDangling,
            [(imageField, RunConfigurationErrorCode.ImageDigestRequired), (imageField, RunConfigurationErrorCode.ImageReferenceMismatch)]),
        new(() => Run(Cfg(), image: image with { Id = "sha256:short" }), imageField,
            "Use an image row with a full digest.", RunConfigurationErrorCode.ImageDigestRequired, none),
        new(() => Run(Cfg(image: "synthetic/run:other")), imageField,
            "Use the exact image row reference.", RunConfigurationErrorCode.ImageReferenceMismatch, none),
        new(() => Run(Cfg(image: "UPPER:latest")), imageField,
            "Use a lowercase image path with an optional registry/port, tag, or sha256 digest.",
            RunConfigurationErrorCode.ImageReferenceInvalid, [(imageField, RunConfigurationErrorCode.ImageReferenceMismatch)]),
        new(() => Run(Cfg(), session: new(7, "")), "Target",
            "Select an exact existing session.", RunConfigurationErrorCode.SessionInvalid,
            [("session", RunConfigurationErrorCode.SessionInvalid)]),
        new(() => Run(Cfg(), session: new(7, "-x")), "session",
            "Select an exact existing session.", RunConfigurationErrorCode.SessionInvalid, none),
        new(() => Run(Cfg(hostname: "host")), "Hostname",
            "Field is not supported in this version", RunConfigurationErrorCode.FieldNotSupported, none),
        new(() => Run(Cfg(ports: ManyPorts(11))), "Ports",
            "At most 10 port mappings are supported.", RunConfigurationErrorCode.PortsTooMany, none),
        new(() => Run(Cfg(ports: [Port(), Port(containerPort: 81)])), "Ports[1].HostPort",
            "This host port is used twice.", RunConfigurationErrorCode.PortHostPortDuplicate, none),
        new(() => Run(Cfg(ports: [Port()]), host: new() { Ports = new HostPortSnapshot([8080]) }), "Ports[0].HostPort",
            "This host port is in use.", RunConfigurationErrorCode.PortHostPortInUse, none),
        new(() => Run(Cfg(ports: [Port()]), host: new() { Ports = new HostPortSnapshot([], _ => HostPortState.Reserved) }), "Ports[0].HostPort",
            "Windows doesn't let PodWin use this host port.", RunConfigurationErrorCode.PortHostPortReserved, none),
        new(() => Run(Cfg(workingDirectory: "app")), "WorkingDirectory",
            "Use an absolute Linux working directory.", RunConfigurationErrorCode.WorkingDirectoryInvalid, none),
        new(() => Run(Cfg(environment: Variables(51))), "Environment",
            "At most 50 environment values are supported.", RunConfigurationErrorCode.EnvironmentTooMany, none),
        new(() => Run(Cfg(environment: [Variable("")])), "Environment[0].Name",
            "Enter a variable name.", RunConfigurationErrorCode.EnvironmentNameRequired, none),
        new(() => Run(Cfg(environment: [Variable("1A")])), "Environment[0].Name",
            "Use letters, digits and underscores, and don't start with a digit.",
            RunConfigurationErrorCode.EnvironmentNameInvalid, none),
        new(() => Run(Cfg(environment: [Variable("A"), Variable("A")])), "Environment[1].Name",
            "This name is already used.", RunConfigurationErrorCode.EnvironmentNameDuplicate, none),
        new(() => Run(Cfg(environment: [Variable("A", "a\0b")])), "Environment[0].Value",
            "This value can't be sent.", RunConfigurationErrorCode.EnvironmentValueInvalid, none),
        new(() => Run(Cfg(environment: [Variable("A", required: true)])), "Environment[0].Value",
            "This value is required.", RunConfigurationErrorCode.EnvironmentValueRequired, none),
        new(() => Run(Cfg(environment: [Variable("A", "x", license: "EULA")])), "Environment[0].License",
            "Accept the license to continue.", RunConfigurationErrorCode.EnvironmentLicenseNotAccepted, none),
        new(() => Run(Cfg(mounts: Mounts(11)), host: Facts()), "Mounts",
            "At most 10 mounts are supported.", RunConfigurationErrorCode.MountsTooMany, none),
        new(() => Run(Cfg(mounts: [Folder("")]), host: Facts()), "Mounts[0].Source",
            sourceMessage, RunConfigurationErrorCode.MountSourceRequired, none),
        new(() => Run(Cfg(mounts: [Folder(@"C:\x")]), host: Facts(RunFolderProblem.Invalid)), "Mounts[0].Source",
            sourceMessage, RunConfigurationErrorCode.MountFolderInvalid, none),
        new(() => Run(Cfg(mounts: [Folder(@"C:\x")]), host: Facts(RunFolderProblem.NotLocal)), "Mounts[0].Source",
            sourceMessage, RunConfigurationErrorCode.MountFolderNotLocal, none),
        new(() => Run(Cfg(mounts: [Folder(@"C:\x")]), host: Facts(RunFolderProblem.DriveRoot)), "Mounts[0].Source",
            sourceMessage, RunConfigurationErrorCode.MountFolderDriveRoot, none),
        new(() => Run(Cfg(mounts: [Folder(@"C:\x")]), host: Facts(RunFolderProblem.Protected)), "Mounts[0].Source",
            sourceMessage, RunConfigurationErrorCode.MountFolderProtected, none),
        new(() => Run(Cfg(mounts: [Folder(@"C:\x")]), host: Facts(RunFolderProblem.Link)), "Mounts[0].Source",
            sourceMessage, RunConfigurationErrorCode.MountFolderLink, none),
        new(() => Run(Cfg(mounts: [Folder(@"C:\x")]), host: Facts(RunFolderProblem.Missing)), "Mounts[0].Source",
            sourceMessage, RunConfigurationErrorCode.MountFolderMissing, none),
        new(() => Run(Cfg(mounts: [Folder(@"C:\x")]), host: Facts(RunFolderProblem.Unreadable)), "Mounts[0].Source",
            sourceMessage, RunConfigurationErrorCode.MountFolderUnreadable, none),
        new(() => Run(Cfg(mounts: [Folder(@"C:\x")]), host: Facts(RunFolderProblem.RealPathUnknown)), "Mounts[0].Source",
            sourceMessage, RunConfigurationErrorCode.MountFolderRealPathUnknown, none),
        new(() => Run(Cfg(mounts: [Volume("gone")]), host: Facts()), "Mounts[0].Source",
            sourceMessage, RunConfigurationErrorCode.MountVolumeUnknown, none),
        new(() => Run(Cfg(mounts: [Volume("data", "/")]), host: Facts()), "Mounts[0].Target",
            "Use an absolute Linux path other than /.", RunConfigurationErrorCode.MountTargetInvalid, none),
        new(() => Run(Cfg(mounts: [Volume("data", "/a"), Volume("data", "/a")]), host: Facts()), "Mounts[1].Target",
            "Another mount already uses this path.", RunConfigurationErrorCode.MountTargetDuplicate, none),
        new(() => Run(Cfg(mounts: [new() { Kind = ContainerMountKind.Tmpfs, Target = "/t" }]), host: Facts()), "Mounts[0].Kind",
            "Field is not supported in this version", RunConfigurationErrorCode.FieldNotSupported, none),
        new(() => Run(Cfg(restartPolicy: "always")), "RestartPolicy",
            "The WSLc client must be version 3.1.0 or later. The installed WSLc runtime must be version 3.1.0 or later.",
            RunConfigurationErrorCode.RestartPolicyUnavailable, none),
        new(() => Run(Cfg(restartPolicy: "never"), capabilities: known310), "RestartPolicy",
            "Field is not supported in this version", RunConfigurationErrorCode.FieldNotSupported, none),
        new(() => Run(Cfg(restartPolicy: "always", environment: [Variable("A", "x\ny")]), capabilities: known310), "Environment[0].Value",
            "A value with a line break can't be sent with a restart policy.",
            RunConfigurationErrorCode.EnvironmentValueLineBreak, none),
        new(() => Run(Cfg(environment: [Variable("A", "x\u001Ay")])), "Environment[0].Value",
            "A value with Ctrl+Z (U+001A) can't be sent.", RunConfigurationErrorCode.EnvironmentValueControlZ, none),
        new(() => Run(Cfg(ports: [null!])), portField,
            "Provide a port mapping.", RunConfigurationErrorCode.PortMappingRequired,
            [(portField, RunConfigurationErrorCode.PortMappingInvalid)]),
        new(() => Run(Cfg(nullPorts: true)), "Ports",
            "Provide a port list, or an empty list.", RunConfigurationErrorCode.PortMappingRequired, none),
        new(() => Run(Cfg(ports: [Port(address: "bad")])), portField, canonicalPort,
            RunConfigurationErrorCode.PortMappingInvalid,
            [("Ports[0].HostAddress", RunConfigurationErrorCode.PortHostAddressNotLoopback)]),
        new(() => Run(Cfg(ports: [Port(address: "0.0.0.0")])), "Ports[0].HostAddress",
            "Bind to the exact IPv4 loopback address.", RunConfigurationErrorCode.PortHostAddressNotLoopback, none),
        new(() => Run(Cfg(ports: [Port(hostPort: null)])), "Ports[0].HostPort",
            "Provide a host port from 1 through 65535.", RunConfigurationErrorCode.PortHostPortOutOfRange, none),
        new(() => Run(Cfg(ports: [Port(containerPort: 0)])), "Ports[0].ContainerPort",
            "Provide a container port from 1 through 65535.", RunConfigurationErrorCode.PortContainerPortOutOfRange,
            [(portField, RunConfigurationErrorCode.PortMappingInvalid)]),
        new(() => Run(Cfg(ports: [Port(hostEnd: 8081)])), "Ports[0].HostPortEnd",
            "Host port ranges are not supported.", RunConfigurationErrorCode.PortRangeNotSupported,
            [(portField, RunConfigurationErrorCode.PortMappingInvalid)]),
        new(() => Run(Cfg(ports: [Port(containerEnd: 81)])), "Ports[0].ContainerPortEnd",
            "Container port ranges are not supported.", RunConfigurationErrorCode.PortRangeNotSupported,
            [(portField, RunConfigurationErrorCode.PortMappingInvalid)]),
        new(() => Run(Cfg(ports: [Port(protocol: ContainerPortProtocol.Udp)])),
            "Ports[0].Protocol", "Only TCP is supported.", RunConfigurationErrorCode.PortProtocolNotSupported, none),
        // The form clamps the address and protocol but not the numbers: these inputs are reachable from it.
        new(() => Run(Cfg(ports: [Port(hostPort: 70000)])), portField, canonicalPort,
            RunConfigurationErrorCode.PortMappingInvalid,
            [("Ports[0].HostPort", RunConfigurationErrorCode.PortHostPortOutOfRange)]),
        new(() => Run(Cfg(ports: [Port(containerPort: 0)])), portField, canonicalPort,
            RunConfigurationErrorCode.PortMappingInvalid,
            [("Ports[0].ContainerPort", RunConfigurationErrorCode.PortContainerPortOutOfRange)]),
        new(() => Run(Cfg(ports: [Port(containerPort: 70000)])), portField, canonicalPort,
            RunConfigurationErrorCode.PortMappingInvalid,
            [("Ports[0].ContainerPort", RunConfigurationErrorCode.PortContainerPortOutOfRange)]),
        new(() => Run(Cfg(ports: [Port(hostPort: null, containerPort: 0)])), portField, canonicalPort,
            RunConfigurationErrorCode.PortMappingInvalid,
            [("Ports[0].HostPort", RunConfigurationErrorCode.PortHostPortOutOfRange),
             ("Ports[0].ContainerPort", RunConfigurationErrorCode.PortContainerPortOutOfRange)])
    ];

    private static readonly RuntimeCapabilityContext known310 = known with { ClientVersion = "3.1.0", InstalledRuntimeVersion = "3.1.0" };

    private const string canonicalPort =
        "Use an explicit canonical IPv4/IPv6 address, ascending matching port ranges in 1-65535 (or null host port), and TCP or UDP.";

    private const string sourceMessage = "This mount source can't be used.";

    private static ContainerRunConfiguration Cfg(
        string? image = "synthetic/run:latest",
        string? name = "run-282",
        IReadOnlyList<string>? command = null,
        IReadOnlyList<ContainerPortMapping>? ports = null,
        string? hostname = null,
        bool nullCommand = false,
        bool nullPorts = false,
        string? workingDirectory = null,
        IReadOnlyList<ContainerEnvironmentVariable>? environment = null,
        IReadOnlyList<ContainerMount>? mounts = null,
        string? restartPolicy = null) =>
        new()
        {
            Image = image!,
            Name = name,
            Command = nullCommand ? null! : command ?? [],
            Ports = nullPorts ? null! : ports ?? [],
            Hostname = hostname,
            WorkingDirectory = workingDirectory,
            Environment = environment ?? [],
            Mounts = mounts ?? [],
            RestartPolicy = restartPolicy
        };

    private static ContainerMount Folder(string source) =>
        new() { Kind = ContainerMountKind.Bind, Source = source, Target = "/t", ReadOnly = true };

    private static ContainerMount Volume(string name, string target = "/t") =>
        new() { Kind = ContainerMountKind.NamedVolume, Source = name, Target = target };

    private static ContainerMount[] Mounts(int count) =>
        [.. Enumerable.Range(0, count).Select(offset => new ContainerMount
        {
            Kind = ContainerMountKind.NamedVolume,
            Source = "data",
            Target = "/m" + offset
        })];

    private sealed class FixedFolders(RunFolderProblem problem) : IRunFolderChecker
    {
        public RunFolderCheck Check(string path) => RunFormFixtures.FolderAnswer(problem, path);
    }

    private static OrdinaryRunHostFacts Facts(RunFolderProblem problem = RunFolderProblem.None) =>
        new() { Folders = new FixedFolders(problem), Volumes = new HostVolumeSnapshot(["data"]) };

    private static ContainerEnvironmentVariable Variable(
        string name, string value = "", bool required = false, string? license = null) =>
        new() { Name = name, Value = value, Required = required, License = license };

    private static ContainerEnvironmentVariable[] Variables(int count) =>
        [.. Enumerable.Range(0, count).Select(offset => Variable("NAME_" + offset))];


    public static IEnumerable<object[]> RowIndexes() => rows.Select((_, index) => new object[] { index });

    [Theory]
    [MemberData(nameof(RowIndexes))]
    public void EveryReachableOrdinaryRunErrorCarriesItsCode(int index)
    {
        var row = rows[index];
        var validation = row.Run();
        Assert.Null(validation.Plan);
        Assert.Single(validation.Errors, error =>
            error.Field == row.Field && error.Message == row.Message && error.Code == row.Code);

        var expected = row.Others.Append((row.Field, row.Code)).OrderBy(pair => pair.Field, StringComparer.Ordinal)
            .ThenBy(pair => pair.Code).ToArray();
        var actual = validation.Errors.Select(error => (error.Field, error.Code))
            .OrderBy(pair => pair.Field, StringComparer.Ordinal).ThenBy(pair => pair.Code).ToArray();
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void FormReachablePortInputsReachThePortMappingInvalidSite()
    {
        foreach (var (host, container) in new (int?, int)[] { (70000, 80), (8080, 0), (null, 0), (0, 80), (8080, 70000) })
        {
            var errors = Run(Cfg(ports: [Port(hostPort: host, containerPort: container)])).Errors;
            Assert.Contains(errors, error =>
                error.Field == portField && error.Message == canonicalPort &&
                error.Code == RunConfigurationErrorCode.PortMappingInvalid);
            Assert.DoesNotContain(errors, error => error.Code == RunConfigurationErrorCode.PortMappingRequired);
        }
    }

    [Fact]
    public void EarlierErrorsKeepTheirCodeWhenCapabilityErrorsAreStamped()
    {
        foreach (var capabilities in new[] { known with { WindowsBuild = 22621 }, known with { ClientVersion = "3.0.2" } })
        {
            var validation = Run(Cfg(name: "-bad", ports: [Port()]), capabilities: capabilities);
            var name = Assert.Single(validation.Errors, error => error.Field == "Name");
            Assert.Equal(RunConfigurationErrorCode.NameInvalid, name.Code);
            var stamped = validation.Errors.Where(error => error.Field != "Name").ToArray();
            Assert.NotEmpty(stamped);
            var expected = capabilities.ClientVersion == "3.0.2"
                ? RunConfigurationErrorCode.ClientVersionUnreviewed
                : RunConfigurationErrorCode.CapabilityUnavailable;
            Assert.All(stamped, error => Assert.Equal(expected, error.Code));
        }
    }

    private sealed record UnspecifiedCase(ContainerRunConfiguration Config, string[] Fields);

    private static ContainerMount Mount(
        ContainerMountKind kind = ContainerMountKind.Bind,
        string source = @"C:\data",
        string target = "/t",
        bool createSource = false,
        string? recursive = null,
        string? propagation = null,
        IReadOnlyList<string>? tmpfsOptions = null,
        long? tmpfsSize = null,
        uint? tmpfsMode = null,
        bool readOnly = false,
        bool? nonRecursive = null,
        bool? noCopy = null,
        string? driver = null,
        IReadOnlyList<ContainerLabel>? volumeLabels = null,
        IReadOnlyList<ContainerLabel>? volumeOptions = null,
        string? consistency = null,
        bool nullTmpfsOptions = false) =>
        new()
        {
            Kind = kind,
            Source = source,
            Target = target,
            CreateSourceIfMissing = createSource,
            BindRecursive = recursive,
            BindPropagation = propagation,
            TmpfsOptions = nullTmpfsOptions ? null! : tmpfsOptions ?? [],
            TmpfsSizeBytes = tmpfsSize,
            TmpfsMode = tmpfsMode,
            ReadOnly = readOnly,
            BindNonRecursive = nonRecursive,
            VolumeNoCopy = noCopy,
            VolumeDriver = driver,
            VolumeLabels = volumeLabels ?? [],
            VolumeOptions = volumeOptions ?? [],
            Consistency = consistency
        };

    private static ContainerRunConfiguration WithMount(ContainerMount mount) =>
        new() { Image = "alpine", Mounts = [mount] };

    private static readonly ContainerLabel label = new() { Key = "k", Value = "v" };

    private static readonly UnspecifiedCase[] unspecifiedCases =
    [
        new(WithMount(Mount(ContainerMountKind.NamedVolume, "valid", "/v", createSource: true)), ["Mounts[0].CreateSourceIfMissing"]),
        new(WithMount(Mount(target: "/a:b", createSource: true)), ["Mounts[0].Target"]),
        new(WithMount(Mount(createSource: true, recursive: "enabled")), ["Mounts[0].BindRecursive"]),
        new(WithMount(Mount(ContainerMountKind.NamedVolume, "valid", "/v", recursive: "enabled")), ["Mounts[0].BindRecursive"]),
        new(WithMount(Mount(recursive: "disabled")), ["Mounts[0].BindRecursive"]),
        new(WithMount(Mount(nullTmpfsOptions: true)), ["Mounts[0].TmpfsOptions"]),
        new(WithMount(Mount(ContainerMountKind.Tmpfs, "", tmpfsOptions: ["ro"], readOnly: true)), ["Mounts[0].TmpfsOptions"]),
        new(WithMount(Mount(ContainerMountKind.Tmpfs, "", "/a:b", tmpfsOptions: ["ro"])), ["Mounts[0].Target"]),
        new(WithMount(Mount(ContainerMountKind.Tmpfs, "", tmpfsOptions: ["bad,token"])), ["Mounts[0].TmpfsOptions[0]"]),
        new(WithMount(Mount(tmpfsSize: -1)), ["Mounts[0].TmpfsSizeBytes"]),
        new(WithMount(Mount(tmpfsMode: 1)), ["Mounts[0].TmpfsMode"]),
        new(WithMount(Mount(propagation: "rshared")), ["Mounts[0].BindPropagation"]),
        new(WithMount(Mount(nonRecursive: true)), ["Mounts[0].BindNonRecursive"]),
        new(WithMount(Mount(noCopy: true)), ["Mounts[0].VolumeNoCopy"]),
        new(WithMount(Mount(driver: "local")), ["Mounts[0].VolumeDriver"]),
        new(WithMount(Mount(volumeLabels: [label])), ["Mounts[0].VolumeLabels"]),
        new(WithMount(Mount(volumeOptions: [label])), ["Mounts[0].VolumeOptions"]),
        new(WithMount(Mount(consistency: "cached")), ["Mounts[0].Consistency"]),
        new(WithMount(Mount(target: "relative")), ["Mounts[0].Target"]),
        new(new() { Image = "alpine", Mounts = [null!] }, ["Mounts[0]"]),
        new(new() { Image = "alpine", Environment = [new() { Name = "1bad", Value = "x" }] }, ["Environment[0]"]),
        new(new() { Image = "alpine", EnvironmentFiles = ["relative.env"] }, ["EnvironmentFiles[0]"]),
        new(new() { Image = "alpine", Labels = [new() { Key = "a=b", Value = "v" }] }, ["Labels[0].Key"]),
        new(new() { Image = "alpine", Labels = [new() { Key = "a", Value = null! }] }, ["Labels[0].Value"]),
        new(new() { Image = "alpine", Gpus = "1" }, ["Gpus"]),
        new(new() { Image = "alpine", SharedMemoryBytes = -1 }, ["SharedMemoryBytes"]),
        new(new() { Image = "alpine", StopSignal = 99 }, ["StopSignal"]),
        new(new() { Image = "alpine", PullPolicy = (ContainerPullPolicy)9 }, ["PullPolicy"]),
        new(new() { Image = "alpine", PrimaryIpAddress = "10.0.0.2" }, ["PrimaryIpAddress"]),
        new(new() { Image = "alpine", Privileged = true }, ["Privileged"]),
        new(new() { Image = "alpine", Hostname = "bad host" }, ["Hostname"])
    ];

    public static IEnumerable<object[]> UnspecifiedIndexes() => unspecifiedCases.Select((_, index) => new object[] { index });

    [Theory]
    [MemberData(nameof(UnspecifiedIndexes))]
    public void NonOrdinarySitesStayUnspecified(int index)
    {
        var item = unspecifiedCases[index];
        var errors = ContainerRunCommandBuilder.BuildPreview(item.Config, target, known, ContainerCreationMode.Create).Errors;

        Assert.Equal(item.Fields.Order(StringComparer.Ordinal), errors.Select(error => error.Field).Order(StringComparer.Ordinal));
        Assert.All(errors, error => Assert.Equal(RunConfigurationErrorCode.Unspecified, error.Code));
    }

    [Fact]
    public void CapabilityErrorsCarryCapabilityUnavailable()
    {
        var reasons = RuntimeCapabilities.Evaluate(
            known with { WindowsBuild = 22621 }, RuntimeOperation.ContainerCreateStartStopDelete).UnavailableReasons;
        Assert.NotEmpty(reasons);
        var validation = Run(Cfg(ports: [Port()]), capabilities: known with { WindowsBuild = 22621 });

        Assert.Equal(reasons.Count * 2, validation.Errors.Count);
        Assert.All(validation.Errors, error =>
        {
            Assert.Contains(error.Message, reasons);
            Assert.Equal(RunConfigurationErrorCode.CapabilityUnavailable, error.Code);
        });
        Assert.Contains(validation.Errors, error => error.Field == "capabilities");
        Assert.Contains(validation.Errors, error => error.Field == "Ports");
    }

    [Fact]
    public void UnreviewedClientVersionCarriesClientVersionUnreviewed()
    {
        var validation = Run(Cfg(), capabilities: known with { ClientVersion = "3.0.2" });

        Assert.Contains(validation.Errors, error =>
            error.Field == "ClientVersion" &&
            error.Message == "CLI preview requires a reviewed WSLc client version." &&
            error.Code == RunConfigurationErrorCode.ClientVersionUnreviewed);
    }

    [Fact]
    public void ValidFormHasNoErrors()
    {
        var validation = Run(Cfg(ports: [Port()]));
        Assert.Empty(validation.Errors);
        Assert.NotNull(validation.Plan);
    }

    [Fact]
    public void NonOrdinaryOptionErrorsStayUnspecified()
    {
        var preview = ContainerRunCommandBuilder.BuildPreview(
            new()
            {
                Image = "alpine",
                Mounts =
                [
                    new() { Source = @"C:\data", Target = "relative" },
                    new() { Kind = ContainerMountKind.NamedVolume, Source = "valid", Target = "/v", CreateSourceIfMissing = true }
                ]
            },
            target, known, ContainerCreationMode.Create);

        Assert.Equal(["Mounts[0].Target", "Mounts[1].CreateSourceIfMissing"], preview.Errors.Select(error => error.Field));
        Assert.All(preview.Errors, error => Assert.Equal(RunConfigurationErrorCode.Unspecified, error.Code));
    }

    [Fact]
    public void DefaultCodeIsUnspecifiedAndFirst()
    {
        Assert.Equal(0, (int)RunConfigurationErrorCode.Unspecified);
        Assert.Equal(RunConfigurationErrorCode.Unspecified, new RunConfigurationError("Field", "Message").Code);
    }

    [Fact]
    public void EveryCodeExceptUnspecifiedIsProducedByAReachableSite()
    {
        HashSet<RunConfigurationErrorCode> produced = [.. rows.SelectMany(row => row.Run().Errors).Select(error => error.Code)];
        foreach (var capabilities in new[] { known with { WindowsBuild = 22621 }, known with { ClientVersion = "3.0.2" } })
            foreach (var error in Run(Cfg(), capabilities: capabilities).Errors)
                produced.Add(error.Code);

        var expected = Enum.GetValues<RunConfigurationErrorCode>()
            .Where(code => code != RunConfigurationErrorCode.Unspecified);
        Assert.Empty(expected.Except(produced));
    }

    private static ContainerPortMapping[] ManyPorts(int count) =>
        [.. Enumerable.Range(0, count).Select(offset => Port(hostPort: 8000 + offset))];

    private static OrdinaryContainerRunValidation Run(
        ContainerRunConfiguration value,
        ImageSummary? image = null,
        RuntimeSession? session = null,
        RuntimeCapabilityContext? capabilities = null,
        OrdinaryRunHostFacts? host = null) =>
        OrdinaryContainerRunPolicy.Validate(
            value, image ?? RunConfigurationErrorCodeTests.image, session ?? target, capabilities ?? known, host);

    private static ContainerPortMapping Port(
        string address = "127.0.0.1",
        int? hostPort = 8080,
        int? hostEnd = null,
        int containerPort = 80,
        int? containerEnd = null,
        ContainerPortProtocol protocol = ContainerPortProtocol.Tcp) =>
        new()
        {
            HostAddress = address,
            HostPort = hostPort,
            HostPortEnd = hostEnd,
            ContainerPort = containerPort,
            ContainerPortEnd = containerEnd,
            Protocol = protocol
        };
}

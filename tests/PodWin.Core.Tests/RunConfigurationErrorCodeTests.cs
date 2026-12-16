using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class RunConfigurationErrorCodeTests
{
    private const string imageId = "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private static readonly ImageSummary image = new(imageId, "synthetic/run", "latest", "1");
    private static readonly RuntimeSession target = new(7, "owned");
    private static readonly RuntimeCapabilityContext known = new(
        "3.0.4", "3.0.4", "3.0.3", 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);

    private sealed record Row(
        Func<OrdinaryContainerRunValidation> Run,
        string Field,
        string Message,
        RunConfigurationErrorCode Code);

    private static readonly Row[] rows =
    [
        new(() => Run(Cfg(name: null)), "Name",
            "A container name is required.", RunConfigurationErrorCode.NameRequired),
        new(() => Run(Cfg(name: "-bad")), "Name",
            "Use an alphanumeric first character, followed by letters, digits, _, . or -.",
            RunConfigurationErrorCode.NameInvalid),
        new(() => Run(Cfg(command: ["sh", ""])), "Command[1]",
            "Command elements cannot be empty.", RunConfigurationErrorCode.CommandArgumentEmpty),
        new(() => Run(Cfg(command: ["sh", "a\0b"])), "Command[1]",
            "Provide a nonempty executable and NUL-free arguments.", RunConfigurationErrorCode.CommandArgumentInvalid),
        new(() => Run(Cfg(command: [" "])), "Command[0]",
            "Provide a nonempty executable and NUL-free arguments.", RunConfigurationErrorCode.CommandArgumentInvalid),
        new(() => Run(Cfg(nullCommand: true)), "Command",
            "Provide an argv list, or an empty list to use the image command.",
            RunConfigurationErrorCode.CommandArgumentInvalid),
        new(() => Run(Cfg(), image: new("", "", "<none>", "1")), "Image",
            "Use a non-dangling image row.", RunConfigurationErrorCode.ImageDangling),
        new(() => Run(Cfg(), image: image with { Id = "sha256:short" }), "Image",
            "Use an image row with a full digest.", RunConfigurationErrorCode.ImageDigestRequired),
        new(() => Run(Cfg(image: "synthetic/run:other")), "Image",
            "Use the exact image row reference.", RunConfigurationErrorCode.ImageReferenceMismatch),
        new(() => Run(Cfg(image: "UPPER:latest")), "Image",
            "Use a lowercase image path with an optional registry/port, tag, or sha256 digest.",
            RunConfigurationErrorCode.ImageReferenceInvalid),
        new(() => Run(Cfg(), session: new(7, "")), "Target",
            "Select an exact existing session.", RunConfigurationErrorCode.SessionInvalid),
        new(() => Run(Cfg(), session: new(7, "-x")), "session",
            "Select an exact existing session.", RunConfigurationErrorCode.SessionInvalid),
        new(() => Run(Cfg(hostname: "host")), "Hostname",
            "Field is not supported in this version", RunConfigurationErrorCode.FieldNotSupported),
        new(() => Run(Cfg(ports: [Port(), Port()])), "Ports",
            "Only one port mapping is supported.", RunConfigurationErrorCode.PortsTooMany),
        new(() => Run(Cfg(ports: [null!])), "Ports[0]",
            "Provide a port mapping.", RunConfigurationErrorCode.PortMappingRequired),
        new(() => Run(Cfg(nullPorts: true)), "Ports",
            "Provide a port list, or an empty list.", RunConfigurationErrorCode.PortMappingRequired),
        new(() => Run(Cfg(ports: [Port(address: "bad")])), "Ports[0]", canonicalPort,
            RunConfigurationErrorCode.PortMappingRequired),
        new(() => Run(Cfg(ports: [Port(address: "0.0.0.0")])), "Ports[0].HostAddress",
            "Bind to the exact IPv4 loopback address.", RunConfigurationErrorCode.PortHostAddressNotLoopback),
        new(() => Run(Cfg(ports: [Port(hostPort: null)])), "Ports[0].HostPort",
            "Provide a host port from 1 through 65535.", RunConfigurationErrorCode.PortHostPortOutOfRange),
        new(() => Run(Cfg(ports: [Port(containerPort: 0)])), "Ports[0].ContainerPort",
            "Provide a container port from 1 through 65535.", RunConfigurationErrorCode.PortContainerPortOutOfRange),
        new(() => Run(Cfg(ports: [Port(hostEnd: 8081)])), "Ports[0].HostPortEnd",
            "Host port ranges are not supported.", RunConfigurationErrorCode.PortRangeNotSupported),
        new(() => Run(Cfg(ports: [Port(containerEnd: 81)])), "Ports[0].ContainerPortEnd",
            "Container port ranges are not supported.", RunConfigurationErrorCode.PortRangeNotSupported),
        new(() => Run(Cfg(ports: [Port(protocol: ContainerPortProtocol.Udp)])),
            "Ports[0].Protocol", "Only TCP is supported.", RunConfigurationErrorCode.PortProtocolNotSupported)
    ];

    private const string canonicalPort =
        "Use an explicit canonical IPv4/IPv6 address, ascending matching port ranges in 1-65535 (or null host port), and TCP or UDP.";

    private static ContainerRunConfiguration Cfg(
        string? image = "synthetic/run:latest",
        string? name = "run-282",
        IReadOnlyList<string>? command = null,
        IReadOnlyList<ContainerPortMapping>? ports = null,
        string? hostname = null,
        bool nullCommand = false,
        bool nullPorts = false) =>
        new()
        {
            Image = image!,
            Name = name,
            Command = nullCommand ? null! : command ?? [],
            Ports = nullPorts ? null! : ports ?? [],
            Hostname = hostname
        };


    public static IEnumerable<object[]> RowIndexes() => rows.Select((_, index) => new object[] { index });

    [Theory]
    [MemberData(nameof(RowIndexes))]
    public void EveryReachableOrdinaryRunErrorCarriesItsCode(int index)
    {
        var row = rows[index];
        var validation = row.Run();
        Assert.Null(validation.Plan);
        Assert.Contains(validation.Errors, error =>
            error.Field == row.Field && error.Message == row.Message && error.Code == row.Code);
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

    private static OrdinaryContainerRunValidation Run(
        ContainerRunConfiguration value,
        ImageSummary? image = null,
        RuntimeSession? session = null,
        RuntimeCapabilityContext? capabilities = null) =>
        OrdinaryContainerRunPolicy.Validate(
            value, image ?? RunConfigurationErrorCodeTests.image, session ?? target, capabilities ?? known);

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

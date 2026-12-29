using System.Collections;
using System.Collections.Immutable;
using System.Reflection;
using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class OrdinaryContainerRunPolicyTests
{
    private const string imageId = "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private static readonly string[] allowedPropertyNames =
        [nameof(ContainerRunConfiguration.Image), nameof(ContainerRunConfiguration.Name),
            nameof(ContainerRunConfiguration.Command), nameof(ContainerRunConfiguration.Ports),
            nameof(ContainerRunConfiguration.WorkingDirectory), nameof(ContainerRunConfiguration.Environment),
            nameof(ContainerRunConfiguration.Mounts), nameof(ContainerRunConfiguration.RestartPolicy)];
    private static readonly string[] rejectedPropertyNames =
    [
        nameof(ContainerRunConfiguration.AutoRemove), nameof(ContainerRunConfiguration.Detach),
        nameof(ContainerRunConfiguration.EnvironmentFiles),
        nameof(ContainerRunConfiguration.Networks),
        nameof(ContainerRunConfiguration.Entrypoint),
        nameof(ContainerRunConfiguration.User), nameof(ContainerRunConfiguration.Labels),
        nameof(ContainerRunConfiguration.Cpus), nameof(ContainerRunConfiguration.MemoryBytes),
        nameof(ContainerRunConfiguration.Gpus), nameof(ContainerRunConfiguration.HealthCheck),
        nameof(ContainerRunConfiguration.Hostname), nameof(ContainerRunConfiguration.Domainname),
        nameof(ContainerRunConfiguration.DnsServers), nameof(ContainerRunConfiguration.DnsSearchDomains),
        nameof(ContainerRunConfiguration.DnsOptions), nameof(ContainerRunConfiguration.PrimaryIpAddress),
        nameof(ContainerRunConfiguration.NetworkContainerId), nameof(ContainerRunConfiguration.Interactive),
        nameof(ContainerRunConfiguration.Tty), nameof(ContainerRunConfiguration.PublishAll),
        nameof(ContainerRunConfiguration.PullPolicy), nameof(ContainerRunConfiguration.ContainerIdFile),
        nameof(ContainerRunConfiguration.SharedMemoryBytes), nameof(ContainerRunConfiguration.StopSignal),
        nameof(ContainerRunConfiguration.StopTimeoutSeconds), nameof(ContainerRunConfiguration.Ulimits),
        nameof(ContainerRunConfiguration.Privileged),
        nameof(ContainerRunConfiguration.CapabilitiesToAdd), nameof(ContainerRunConfiguration.CapabilitiesToDrop)
    ];
    private static RuntimeCapabilityContext Known => new(
        "3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);
    private static ImageSummary Image => new(imageId, "synthetic/run", "latest", "1");
    private static RuntimeSession Target => new(7, "owned");

    [Fact]
    public void EveryUnsupportedPropertyFailsClosedWhenStructurallyNonDefault()
    {
        var properties = typeof(ContainerRunConfiguration)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .OrderBy(property => property.Name, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(
            allowedPropertyNames.Concat(rejectedPropertyNames).Order(StringComparer.Ordinal),
            properties.Select(property => property.Name));

        var defaults = new ContainerRunConfiguration();
        foreach (var property in properties.Where(property => !allowedPropertyNames.Contains(property.Name)))
        {
            var configuration = ValidConfiguration();
            property.SetValue(configuration, NonDefaultValue(property.Name));
            Assert.True(ValuesDiffer(
                property.GetValue(configuration),
                property.GetValue(defaults),
                property.PropertyType));

            var validation = Validate(configuration);
            Assert.Null(validation.Plan);
            Assert.Contains(validation.Errors, error =>
                error.Field == property.Name &&
                error.Message == "Field is not supported in this version");
        }
    }

    [Fact]
    public void DistinctEmptyCollectionsStillMatchInitializerDefaults()
    {
        var configuration = ValidConfiguration();
        var defaults = new ContainerRunConfiguration();
        foreach (var property in typeof(ContainerRunConfiguration)
                     .GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (allowedPropertyNames.Contains(property.Name) ||
                property.GetValue(defaults) is not IEnumerable defaultCollection ||
                defaultCollection is string)
                continue;

            var elementType = property.PropertyType.GetGenericArguments().Single();
            var value = Array.CreateInstance(elementType, 0);
            property.SetValue(configuration, value);
            Assert.NotSame(property.GetValue(defaults), value);
            Assert.False(ValuesDiffer(value, defaultCollection, property.PropertyType));
        }

        var validation = Validate(configuration);
        Assert.Empty(validation.Errors);
        Assert.NotNull(validation.Plan);
    }

    public static IEnumerable<object[]> InvalidPorts()
    {
        foreach (var address in new[] { "0.0.0.0", "", "::", "::1", "localhost", "192.168.1.5" })
            yield return [Port(address: address), "Ports[0].HostAddress"];
        yield return [Port(protocol: ContainerPortProtocol.Udp), "Ports[0].Protocol"];
        yield return [Port(hostEnd: 8081), "Ports[0].HostPortEnd"];
        yield return [Port(containerEnd: 81), "Ports[0].ContainerPortEnd"];
        yield return [Port(hostPort: null), "Ports[0].HostPort"];
        yield return [Port(hostPort: 0), "Ports[0].HostPort"];
        yield return [Port(hostPort: 65536), "Ports[0].HostPort"];
        yield return [Port(containerPort: 0), "Ports[0].ContainerPort"];
        yield return [Port(containerPort: 65536), "Ports[0].ContainerPort"];
        yield return [new[] { Port(), Port() }, "Ports[1].HostPort"];
        yield return [Enumerable.Range(0, 11).Select(offset => Port(hostPort: 8000 + offset)).ToArray(), "Ports"];
    }

    [Theory]
    [MemberData(nameof(InvalidPorts))]
    public void PortNarrowingRejectsUnsupportedMappings(object mapping, string field)
    {
        var ports = mapping is ContainerPortMapping port ? new[] { port } : (ContainerPortMapping[])mapping;
        AssertInvalid(Validate(ValidConfiguration(ports: ports)), field);
    }

    [Fact]
    public void LoopbackTcpMappingIsCopiedIntoPlan()
    {
        var ports = new[] { Port() };
        var plan = AssertPlan(ValidConfiguration(ports: ports));
        Assert.Equal(new OrdinaryRunPort("127.0.0.1", 8080, 80), plan.Port);
        ports[0] = Port(hostPort: 9090, containerPort: 90);
        Assert.Equal(new OrdinaryRunPort("127.0.0.1", 8080, 80), plan.Port);
    }

    [Fact]
    public void UpToTenPortsReachThePlanInTheOrderOfTheForm()
    {
        var ports = Enumerable.Range(0, 10)
            .Select(offset => Port(hostPort: 9000 - offset, containerPort: 80 + offset)).ToArray();

        var plan = AssertPlan(ValidConfiguration(ports: ports));

        Assert.Equal(
            ports.Select(port => new OrdinaryRunPort("127.0.0.1", port.HostPort!.Value, port.ContainerPort)),
            plan.Ports);
        Assert.Equal(new OrdinaryRunPort("127.0.0.1", 9000, 80), plan.Port);
        Assert.Equal(OrdinaryRunRoute.Sdk, plan.Route);
    }

    [Fact]
    public void ARepeatedHostPortIsFlaggedBesideTheLaterField()
    {
        var validation = Validate(ValidConfiguration(ports: [Port(), Port(containerPort: 81)]));

        var error = Assert.Single(validation.Errors);
        Assert.Equal("Ports[1].HostPort", error.Field);
        Assert.Equal(RunConfigurationErrorCode.PortHostPortDuplicate, error.Code);
        Assert.Equal(1, error.Index);
        Assert.Null(validation.Plan);
    }

    [Fact]
    public void AHostPortThatWindowsReportsInUseIsFlaggedBesideItsField()
    {
        var host = new OrdinaryRunHostFacts { Ports = new HostPortSnapshot([8081]) };

        var validation = Validate(ValidConfiguration(ports: [Port(), Port(hostPort: 8081)]), host: host);

        var error = Assert.Single(validation.Errors);
        Assert.Equal("Ports[1].HostPort", error.Field);
        Assert.Equal(RunConfigurationErrorCode.PortHostPortInUse, error.Code);
        Assert.Null(validation.Plan);
    }

    [Fact]
    public void AHostPortThatWindowsReservesIsFlaggedBesideItsFieldWithItsNumberAndNeverCalledInUse()
    {
        var host = new OrdinaryRunHostFacts
        {
            Ports = new HostPortSnapshot([], port => port == 50001 ? HostPortState.Reserved : HostPortState.Free)
        };

        var validation = Validate(ValidConfiguration(ports: [Port(), Port(hostPort: 50001)]), host: host);

        var error = Assert.Single(validation.Errors);
        Assert.Equal("Ports[1].HostPort", error.Field);
        Assert.Equal(RunConfigurationErrorCode.PortHostPortReserved, error.Code);
        Assert.Equal("50001", error.Subject);
        Assert.Equal(1, error.Index);
        Assert.Null(validation.Plan);
    }

    [Fact]
    public void APortThatCouldNotBeProbedIsNotFlaggedAndANormalOneReachesThePlan()
    {
        var host = new OrdinaryRunHostFacts
        {
            Ports = new HostPortSnapshot([], port => port == 8081 ? HostPortState.Unknown : HostPortState.Free)
        };

        var plan = AssertPlan(ValidConfiguration(ports: [Port(), Port(hostPort: 8081)]), host);

        Assert.Equal([8080, 8081], plan.Ports.Select(port => port.HostPort));
    }

    [Fact]
    public void APortListThatWindowsCouldNotReadFlagsNothingAndSaysNothingIsKnown()
    {
        var host = new OrdinaryRunHostFacts { Ports = HostPortSnapshot.Unknown };

        Assert.False(host.Ports.IsKnown);
        Assert.False(host.Ports.IsInUse(8080));
        Assert.NotNull(AssertPlan(ValidConfiguration(ports: [Port()]), host).Port);
    }

    [Fact]
    public void PortsBearingPreviewSnapshotMatchesBuilderPreviewAndPlan()
    {
        var original = ValidConfiguration(ports:
        [
            Port(address: "127.0.0.1", hostPort: 8080, containerPort: 80,
                protocol: ContainerPortProtocol.Tcp)
        ]);
        var expected = ContainerRunCommandBuilder.BuildPreview(
            original, Target, Known, ContainerCreationMode.Create);

        var validation = Validate(original);

        Assert.Empty(validation.Errors);
        Assert.True(validation.Preview.Errors.SequenceEqual(expected.Errors),
            "The policy preview did not preserve the builder preview errors.");
        Assert.True(CliArgumentsEqual(validation.Preview.CliArguments, expected.CliArguments),
            "The policy preview did not preserve the builder's published-port argv.");
        Assert.Equal(expected.RequiredMutationRoute, validation.Preview.RequiredMutationRoute);

        var arguments = Assert.IsAssignableFrom<IReadOnlyList<string>>(validation.Preview.CliArguments);
        var publishIndex = Array.FindIndex(arguments.ToArray(), argument => argument == "--publish");
        Assert.True(publishIndex >= 0, "The policy preview omitted the published-port argument.");
        Assert.Equal("127.0.0.1:8080:80/tcp", arguments[publishIndex + 1]);

        var plan = Assert.IsType<OrdinaryContainerRunPlan>(validation.Plan);
        Assert.Equal(new OrdinaryRunPort("127.0.0.1", 8080, 80), plan.Port);
    }

    [Fact]
    public void LiteralCommandRoundTripsAndCallerMutationDoesNotChangePlan()
    {
        var command = new List<string> { "sh", "-c", "echo $HOME; rm -rf /" };
        var plan = AssertPlan(ValidConfiguration(command: command));
        Assert.Equal(command, plan.Command.ToArray());
        command[0] = "changed";
        command.Add("later");
        Assert.Equal(["sh", "-c", "echo $HOME; rm -rf /"], plan.Command.ToArray());
    }

    [Fact]
    public void CallerOwnedCommandArrayMutationDoesNotChangePlan()
    {
        var command = new[] { "sh", "-c", "echo $HOME" };
        var plan = AssertPlan(ValidConfiguration(command: command));
        Assert.Equal(["sh", "-c", "echo $HOME"], plan.Command.ToArray());
        command[0] = "changed";
        Assert.Equal(["sh", "-c", "echo $HOME"], plan.Command.ToArray());
    }

    [Fact]
    public void CommandValidationAndPlanUseOneCallerReadSnapshot()
    {
        var command = new SequenceReadList<string>(
            ["sh", "-c", "echo validated"],
            ["sh", "", "echo unvalidated"],
            ["sh", "-c", "echo validated"]);
        var validation = Validate(ValidConfiguration(command: command));

        Assert.True(
            validation.Errors.Count == 0 &&
            validation.Plan?.Command.SequenceEqual(["sh", "-c", "echo validated"], StringComparer.Ordinal) == true,
            $"Read sequence: {string.Join(", ", command.Reads)}");
        Assert.Equal(["Enumerate:1"], command.Reads);
    }

    [Fact]
    public void PortValidationAndPlanUseOneCallerReadSnapshot()
    {
        var ports = new SequenceReadList<ContainerPortMapping>(
            [Port()],
            [Port(hostPort: 9090, containerPort: 90)]);
        var validation = Validate(ValidConfiguration(ports: ports));

        Assert.True(
            validation.Errors.Count == 0 &&
            validation.Plan?.Port == new OrdinaryRunPort("127.0.0.1", 8080, 80),
            $"Read sequence: {string.Join(", ", ports.Reads)}");
        Assert.Equal(["Enumerate:1"], ports.Reads);
    }

    [Fact]
    public void ExplicitEmptyEntrypointFailsClosed()
    {
        var configuration = ValidConfiguration(entrypoint: []);
        var validation = Validate(configuration);
        Assert.Null(validation.Plan);
        Assert.Contains(validation.Errors, error =>
            error.Field == nameof(ContainerRunConfiguration.Entrypoint) &&
            error.Message == "Field is not supported in this version");
    }

    [Fact]
    public void EmptyCommandElementsIncludingInteriorElementsFail()
    {
        var cases = new[] { (Command: new[] { "" }, Index: 0), (Command: new[] { "sh", "", "-c" }, Index: 1) };
        foreach (var (command, index) in cases)
        {
            var validation = Validate(ValidConfiguration(command: command));
            Assert.Null(validation.Plan);
            Assert.Contains(validation.Errors, error => error.Field == $"Command[{index}]");
        }
    }

    [Fact]
    public void WhitespaceInsideCommandElementsRemainsLiteral()
    {
        var plan = AssertPlan(ValidConfiguration(command: ["printf", "  two words  "]));
        Assert.Equal(["printf", "  two words  "], plan.Command.ToArray());
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/app")]
    [InlineData("/srv/my app")]
    [InlineData("/données/été")]
    public void AnAbsoluteLinuxWorkingDirectoryReachesThePlanAsTyped(string directory)
    {
        var plan = AssertPlan(ValidConfiguration(workingDirectory: directory));

        Assert.Equal(directory, plan.WorkingDirectory);
        Assert.Equal("", AssertPlan(ValidConfiguration()).WorkingDirectory);
    }

    [Theory]
    [InlineData("")]
    [InlineData("app")]
    [InlineData("./app")]
    [InlineData(@"\app")]
    [InlineData(@"C:\app")]
    [InlineData("/app ")]
    [InlineData("/app\n")]
    [InlineData("/ap\tp")]
    public void AWorkingDirectoryThatIsNotAnAbsoluteLinuxPathIsFlaggedBesideItsField(string directory) =>
        AssertWorkingDirectoryRefused(directory);

    [Fact]
    public void AWorkingDirectoryWithANulOrALoneSurrogateIsFlaggedBesideItsField()
    {
        AssertWorkingDirectoryRefused("/a\0b");
        AssertWorkingDirectoryRefused("/a\ud800b");
    }

    private static void AssertWorkingDirectoryRefused(string directory)
    {
        var validation = Validate(ValidConfiguration(workingDirectory: directory));

        var error = Assert.Single(validation.Errors);
        Assert.Equal(nameof(ContainerRunConfiguration.WorkingDirectory), error.Field);
        Assert.Equal(RunConfigurationErrorCode.WorkingDirectoryInvalid, error.Code);
        Assert.Null(validation.Plan);
    }

    [Fact]
    public void AWorkingDirectoryThatIsTooLongIsFlagged()
    {
        AssertInvalid(
            Validate(ValidConfiguration(workingDirectory: "/" + new string('a', RunInputRules.MaximumPathLength))),
            nameof(ContainerRunConfiguration.WorkingDirectory));
    }

    [Fact]
    public void EnvironmentValuesReachThePlanInTheOrderOfTheFormWithTheirHiddenFlag()
    {
        var plan = AssertPlan(ValidConfiguration(environment:
        [
            Variable("POSTGRES_USER", "app"),
            Variable("POSTGRES_PASSWORD", "p@ss=word", hidden: true),
            Variable("EMPTY")
        ]));

        Assert.Equal(["POSTGRES_USER", "POSTGRES_PASSWORD", "EMPTY"], plan.Environment.Select(item => item.Name));
        Assert.Equal(["app", "p@ss=word", ""], plan.Environment.Select(item => item.Value.Reveal()));
        Assert.Equal([false, true, false], plan.Environment.Select(item => item.Hidden));
        Assert.Empty(AssertPlan(ValidConfiguration()).Environment);
    }

    [Theory]
    [InlineData("line one\nline two")]
    [InlineData("tab\there")]
    [InlineData("quote \" and ' and $HOME and `tick`")]
    [InlineData("a=b=c")]
    [InlineData("héllo 日本語 😀")]
    [InlineData("  padded  ")]
    public void AValueIsCarriedAsTypedWithoutAnyShellMeaning(string value)
    {
        var plan = AssertPlan(ValidConfiguration(environment: [Variable("A", value)]));

        Assert.Equal(value, Assert.Single(plan.Environment).Value.Reveal());
    }

    [Fact]
    public void AValueOfTheLongestLengthIsAcceptedAndOneMoreCharacterIsNot()
    {
        AssertPlan(ValidConfiguration(environment: [Variable("A", new string('x', RunInputRules.MaximumEnvironmentValueLength))]));

        AssertEnvironmentError(
            Variable("A", new string('x', RunInputRules.MaximumEnvironmentValueLength + 1)),
            "Environment[0].Value", RunConfigurationErrorCode.EnvironmentValueInvalid);
    }

    [Theory]
    [InlineData("A", true)]
    [InlineData("_", true)]
    [InlineData("a_b_9", true)]
    [InlineData("Path", true)]
    [InlineData("", false)]
    [InlineData("9A", false)]
    [InlineData("A-B", false)]
    [InlineData("A.B", false)]
    [InlineData("A B", false)]
    [InlineData("A=B", false)]
    [InlineData("É", false)]
    [InlineData("A\n", false)]
    public void AnEnvironmentNameIsLettersDigitsAndUnderscoresAndNotADigitFirst(string name, bool valid)
    {
        var validation = Validate(ValidConfiguration(environment: [Variable(name)]));

        Assert.Equal(valid, validation.Plan is not null);
        if (!valid)
            Assert.Contains(validation.Errors, error => error.Field == "Environment[0].Name");
    }

    [Fact]
    public void ANameLongerThanTheLimitIsFlaggedBesideItsField() =>
        AssertEnvironmentError(
            Variable(new string('A', RunInputRules.MaximumEnvironmentNameLength + 1)),
            "Environment[0].Name", RunConfigurationErrorCode.EnvironmentNameInvalid);

    [Fact]
    public void ARepeatedNameIsFlaggedBesideTheLaterRowAndNamesAreCaseSensitiveLikeLinux()
    {
        var validation = Validate(ValidConfiguration(environment: [Variable("A"), Variable("B"), Variable("A")]));

        var error = Assert.Single(validation.Errors);
        Assert.Equal("Environment[2].Name", error.Field);
        Assert.Equal(RunConfigurationErrorCode.EnvironmentNameDuplicate, error.Code);
        Assert.Equal(2, error.Index);
        Assert.NotNull(AssertPlan(ValidConfiguration(environment: [Variable("Path", "1"), Variable("PATH", "2")])));
    }

    [Theory]
    [InlineData("a\0b")]
    public void AValueWithANulIsFlaggedBesideItsField(string value) =>
        AssertEnvironmentError(Variable("A", value), "Environment[0].Value", RunConfigurationErrorCode.EnvironmentValueInvalid);

    [Fact]
    public void AValueWithALoneSurrogateIsFlaggedBesideItsField()
    {
        // Built in code, because an attribute argument would turn a lone surrogate into U+FFFD.
        foreach (var value in new[] { "a\ud800b", "a\udc00", "a\ud800" })
            AssertEnvironmentError(Variable("A", value), "Environment[0].Value", RunConfigurationErrorCode.EnvironmentValueInvalid);
        Assert.NotNull(AssertPlan(ValidConfiguration(environment: [Variable("A", "pair \ud83d\ude00")])));
    }

    // WSLc 3.1.0 reads the environment file in text mode, where U+001A (Ctrl+Z) ends the file: that value would be cut and every
    // later one dropped without an error. Both routes refuse it, so a value stays valid when the restart policy changes.
    [Theory]
    [InlineData("a\u001Ab")]
    [InlineData("\u001A")]
    [InlineData("\u001Aend")]
    [InlineData("start\u001A")]
    public void AValueWithTheCtrlZCharacterIsFlaggedBesideItsFieldOnBothRoutes(string value)
    {
        var variables = new[] { Variable("A", "fine"), Variable("B", value) };

        var sdk = Validate(ValidConfiguration(environment: variables));
        var cli = Validate(ValidConfiguration(environment: variables, restartPolicy: "always"), capabilities: Wslc310);

        foreach (var validation in new[] { sdk, cli })
        {
            var error = Assert.Single(validation.Errors);
            Assert.Equal("Environment[1].Value", error.Field);
            Assert.Equal(RunConfigurationErrorCode.EnvironmentValueControlZ, error.Code);
            Assert.Equal(1, error.Index);
            Assert.Null(validation.Plan);
        }
    }

    [Fact]
    public void OnlyTheCtrlZCharacterIsRefusedAndNeverEchoedWhileItsNeighborsAndOtherControlCharactersStayFine()
    {
        const string marker = "pw-marker-3c1f9a-never-print";
        var refused = Validate(ValidConfiguration(environment: [Variable("A", marker + "\u001A" + marker)]));

        var error = Assert.Single(refused.Errors);
        Assert.DoesNotContain(marker, error.Message + error.Field + error.Subject, StringComparison.Ordinal);
        Assert.NotNull(AssertPlan(ValidConfiguration(environment: [Variable("A", "tab\there \u0019 \u001B escape \u007F")])));
    }

    [Fact]
    public void AValueWithCtrlZAndALineBreakOnTheCommandLineRouteIsFlaggedOnceForTheCtrlZ()
    {
        var validation = Validate(
            ValidConfiguration(environment: [Variable("A", "one\ntwo\u001Athree")], restartPolicy: "always"),
            capabilities: Wslc310);

        Assert.Equal(RunConfigurationErrorCode.EnvironmentValueControlZ, Assert.Single(validation.Errors).Code);
    }

    [Fact]
    public void ARequiredValueIsNamedWhenItIsEmpty()
    {
        var validation = Validate(ValidConfiguration(environment: [Variable("POSTGRES_PASSWORD", required: true, hidden: true)]));

        var error = Assert.Single(validation.Errors);
        Assert.Equal("Environment[0].Value", error.Field);
        Assert.Equal(RunConfigurationErrorCode.EnvironmentValueRequired, error.Code);
        Assert.Equal("POSTGRES_PASSWORD", error.Subject);
        AssertPlan(ValidConfiguration(environment: [Variable("POSTGRES_PASSWORD", "x", required: true, hidden: true)]));
        AssertPlan(ValidConfiguration(environment: [Variable("OPTIONAL", "")]));
    }

    [Fact]
    public void ALicenseThatIsNotAcceptedIsNamedAndAnAcceptedOneIsCarriedToTheReview()
    {
        var validation = Validate(ValidConfiguration(environment: [Variable("ACCEPT_EULA", "Y", license: "Contoso EULA")]));

        var error = Assert.Single(validation.Errors);
        Assert.Equal("Environment[0].License", error.Field);
        Assert.Equal(RunConfigurationErrorCode.EnvironmentLicenseNotAccepted, error.Code);
        Assert.Equal("Contoso EULA", error.Subject);

        var plan = AssertPlan(ValidConfiguration(environment:
        [
            Variable("ACCEPT_EULA", "Y", license: "Contoso EULA", licenseAccepted: true),
            Variable("PLAIN", "x")
        ]));
        Assert.Equal(["Contoso EULA", null], plan.Environment.Select(item => item.AcceptedLicense));
    }

    [Fact]
    public void ARequiredValueAndALicenseAreBothReportedForTheSameRow()
    {
        var validation = Validate(ValidConfiguration(environment:
            [Variable("ACCEPT_EULA", required: true, license: "Contoso EULA")]));

        Assert.Equal(
            [RunConfigurationErrorCode.EnvironmentValueRequired, RunConfigurationErrorCode.EnvironmentLicenseNotAccepted],
            validation.Errors.Select(error => error.Code));
    }

    [Fact]
    public void ANullRowAndABlankNameAreFlaggedAndNeverDropped()
    {
        var validation = Validate(ValidConfiguration(environment: [null!, Variable("")]));

        Assert.Equal(["Environment[0].Name", "Environment[1].Name"], validation.Errors.Select(error => error.Field));
        Assert.All(validation.Errors, error => Assert.Equal(RunConfigurationErrorCode.EnvironmentNameRequired, error.Code));
    }

    [Fact]
    public void FiftyEnvironmentValuesAreAcceptedAndFiftyOneAreFlagged()
    {
        AssertPlan(ValidConfiguration(environment: Enumerable.Range(0, 50).Select(offset => Variable("N" + offset)).ToArray()));

        var validation = Validate(ValidConfiguration(environment: Enumerable.Range(0, 51).Select(offset => Variable("N" + offset)).ToArray()));

        Assert.Equal(RunConfigurationErrorCode.EnvironmentTooMany, Assert.Single(validation.Errors).Code);
    }

    [Fact]
    public void ANullEnvironmentListStaysRefusedByTheBuilder()
    {
        var configuration = new ContainerRunConfiguration
        {
            Image = "synthetic/run:latest",
            Name = "run-261",
            Environment = null!
        };

        AssertInvalid(Validate(configuration), nameof(ContainerRunConfiguration.Environment));
    }

    [Fact]
    public void ThePreviewNeverHoldsAnEnvironmentValue()
    {
        var validation = Validate(ValidConfiguration(environment:
            [Variable("TOKEN", "synthetic-secret-token", hidden: true), Variable("MODE", "synthetic-visible-mode")]));

        Assert.NotNull(validation.Plan);
        Assert.DoesNotContain("synthetic-secret-token", string.Join('\n', validation.Preview.CliArguments!), StringComparison.Ordinal);
        Assert.DoesNotContain("synthetic-visible-mode", string.Join('\n', validation.Preview.CliArguments!), StringComparison.Ordinal);
    }

    private static void AssertEnvironmentError(ContainerEnvironmentVariable variable, string field, RunConfigurationErrorCode code)
    {
        var validation = Validate(ValidConfiguration(environment: [variable]));

        var error = Assert.Single(validation.Errors);
        Assert.Equal(field, error.Field);
        Assert.Equal(code, error.Code);
        Assert.Null(validation.Plan);
    }

    [Fact]
    public void FoldersAndVolumesReachThePlanInTheOrderOfTheFormWithTheirAccess()
    {
        var plan = AssertPlan(
            ValidConfiguration(mounts:
            [
                Folder(@"C:\Projects\app", "/srv/app"),
                Volume("pgdata", "/var/lib/postgresql/data"),
                Folder(@"D:\Shared", "/shared", readOnly: false)
            ]),
            Facts());

        Assert.Equal(
            [
                (OrdinaryRunMountKind.WindowsFolder, @"C:\Projects\app", "/srv/app", true),
                (OrdinaryRunMountKind.Volume, "pgdata", "/var/lib/postgresql/data", false),
                (OrdinaryRunMountKind.WindowsFolder, @"D:\Shared", "/shared", false)
            ],
            plan.Mounts.Select(mount => (mount.Kind, mount.Source, mount.ContainerPath, mount.ReadOnly)));
        Assert.Empty(AssertPlan(ValidConfiguration()).Mounts);
    }

    [Fact]
    public void AFolderReachesThePlanUnderTheRealPathThatTheCheckerGaveAndNeverAsTyped()
    {
        var folders = new FakeFolders(realPath: path => path switch
        {
            @"C:\PROGRA~1\app" => @"C:\Program Files\app",
            "S:/proj/" => @"C:\Users\me\proj",
            _ => path
        });

        var plan = AssertPlan(
            ValidConfiguration(mounts:
            [
                Folder(@"C:\PROGRA~1\app", "/one"),
                Folder("S:/proj/", "/two"),
                Folder(@"D:\Shared", "/three")
            ]),
            new OrdinaryRunHostFacts { Folders = folders });

        Assert.Equal([@"C:\Program Files\app", @"C:\Users\me\proj", @"D:\Shared"], plan.Mounts.Select(mount => mount.Source));
        Assert.Equal([@"C:\PROGRA~1\app", "S:/proj/", @"D:\Shared"], folders.Checked);
    }

    [Theory]
    [InlineData(RunFolderProblem.NotLocal, RunConfigurationErrorCode.MountFolderNotLocal)]
    [InlineData(RunFolderProblem.DriveRoot, RunConfigurationErrorCode.MountFolderDriveRoot)]
    [InlineData(RunFolderProblem.Protected, RunConfigurationErrorCode.MountFolderProtected)]
    [InlineData(RunFolderProblem.Link, RunConfigurationErrorCode.MountFolderLink)]
    [InlineData(RunFolderProblem.Missing, RunConfigurationErrorCode.MountFolderMissing)]
    [InlineData(RunFolderProblem.Unreadable, RunConfigurationErrorCode.MountFolderUnreadable)]
    [InlineData(RunFolderProblem.RealPathUnknown, RunConfigurationErrorCode.MountFolderRealPathUnknown)]
    public void EachFolderProblemIsFlaggedBesideTheSourceWithItsOwnCode(RunFolderProblem problem, RunConfigurationErrorCode code)
    {
        var validation = Validate(
            ValidConfiguration(mounts: [Folder(@"C:\Projects\app", "/srv/app")]),
            host: Facts(problem));

        var error = Assert.Single(validation.Errors);
        Assert.Equal("Mounts[0].Source", error.Field);
        Assert.Equal(code, error.Code);
        Assert.Null(validation.Plan);
    }

    [Fact]
    public void AFolderIsNeverSharedWhenNothingCanCheckIt()
    {
        var validation = Validate(ValidConfiguration(mounts: [Folder(@"C:\Projects\app", "/srv/app")]));

        Assert.Equal(RunConfigurationErrorCode.MountFolderUnreadable, Assert.Single(validation.Errors).Code);
        Assert.Null(validation.Plan);
    }

    [Fact]
    public void EveryFolderIsAskedAboutAndOnlyFolders()
    {
        var folders = new FakeFolders();

        AssertPlan(
            ValidConfiguration(mounts: [Folder(@"C:\one", "/one"), Volume("data", "/data"), Folder(@"C:\two", "/two")]),
            new OrdinaryRunHostFacts { Folders = folders, Volumes = new HostVolumeSnapshot(["data"]) });

        Assert.Equal([@"C:\one", @"C:\two"], folders.Checked);
    }

    [Fact]
    public void AVolumeThatTheCurrentListDoesNotHoldIsRefusedAndNoListMeansNoVolume()
    {
        var absent = Validate(ValidConfiguration(mounts: [Volume("other", "/data")]), host: Facts());
        var unknown = Validate(
            ValidConfiguration(mounts: [Volume("data", "/data")]),
            host: new OrdinaryRunHostFacts { Folders = new FakeFolders() });

        Assert.Equal(RunConfigurationErrorCode.MountVolumeUnknown, Assert.Single(absent.Errors).Code);
        Assert.Equal("Mounts[0].Source", Assert.Single(absent.Errors).Field);
        Assert.Equal(RunConfigurationErrorCode.MountVolumeUnknown, Assert.Single(unknown.Errors).Code);
        Assert.Null(absent.Plan);
        Assert.Null(unknown.Plan);
        AssertPlan(ValidConfiguration(mounts: [Volume("data", "/data")]), Facts());
    }

    [Theory]
    [InlineData("")]
    [InlineData("/")]
    [InlineData("data")]
    [InlineData("./data")]
    [InlineData("//")]
    [InlineData("/data//")]
    [InlineData("/../")]
    [InlineData("/a /")]
    [InlineData("//data")]
    [InlineData("/a//b")]
    [InlineData("/a/./b")]
    [InlineData("/a/../b")]
    [InlineData("/ a")]
    [InlineData("/a ")]
    [InlineData("/a\tb")]
    [InlineData(@"C:\data")]
    public void AContainerPathThatIsNotAnAbsolutePathBelowTheRootIsFlaggedBesideItsField(string target)
    {
        var validation = Validate(ValidConfiguration(mounts: [Volume("data", target)]), host: Facts());

        var error = Assert.Single(validation.Errors);
        Assert.Equal("Mounts[0].Target", error.Field);
        Assert.Equal(RunConfigurationErrorCode.MountTargetInvalid, error.Code);
    }

    [Theory]
    [InlineData("/data")]
    [InlineData("/var/lib/postgresql/data")]
    [InlineData("/my data")]
    [InlineData("/données")]
    public void AnAbsoluteContainerPathBelowTheRootIsAccepted(string target) =>
        Assert.Equal(target, Assert.Single(AssertPlan(ValidConfiguration(mounts: [Volume("data", target)]), Facts()).Mounts).ContainerPath);

    [Fact]
    public void OneSlashAtTheEndOfAContainerPathIsTakenAwayForAFolderAndAVolume()
    {
        var plan = AssertPlan(ValidConfiguration(mounts:
            [Folder(@"C:\one", "/usr/local/apache2/htdocs/"), Volume("data", "/d/")]), Facts());

        Assert.Equal(["/usr/local/apache2/htdocs", "/d"], plan.Mounts.Select(mount => mount.ContainerPath));
    }

    [Theory]
    [InlineData("/data", "/data/")]
    [InlineData("/data/", "/data")]
    [InlineData("/data/", "/data/")]
    public void ASlashAtTheEndMakesNoOtherContainerPath(string first, string second)
    {
        var validation = Validate(
            ValidConfiguration(mounts: [Folder(@"C:\one", first), Volume("data", second)]), host: Facts());

        var error = Assert.Single(validation.Errors);
        Assert.Equal("Mounts[1].Target", error.Field);
        Assert.Equal(RunConfigurationErrorCode.MountTargetDuplicate, error.Code);
    }

    [Fact]
    public void AContainerPathUsedTwiceIsFlaggedBesideTheLaterMountAndNestedPathsAreFine()
    {
        var validation = Validate(
            ValidConfiguration(mounts: [Folder(@"C:\one", "/data"), Volume("data", "/other"), Volume("data", "/data")]),
            host: Facts());

        var error = Assert.Single(validation.Errors);
        Assert.Equal("Mounts[2].Target", error.Field);
        Assert.Equal(RunConfigurationErrorCode.MountTargetDuplicate, error.Code);
        Assert.Equal(2, error.Index);
        AssertPlan(ValidConfiguration(mounts: [Volume("data", "/data"), Volume("data", "/data/sub")]), Facts());
    }

    [Fact]
    public void TenMountsAreAcceptedAndElevenAreFlagged()
    {
        AssertPlan(ValidConfiguration(mounts: Enumerable.Range(0, 10).Select(offset => Volume("data", "/m" + offset)).ToArray()), Facts());

        var validation = Validate(
            ValidConfiguration(mounts: Enumerable.Range(0, 11).Select(offset => Volume("data", "/m" + offset)).ToArray()),
            host: Facts());

        var error = Assert.Single(validation.Errors);
        Assert.Equal("Mounts", error.Field);
        Assert.Equal(RunConfigurationErrorCode.MountsTooMany, error.Code);
    }

    [Fact]
    public void KindsAndOptionsThatTheRunCanNotCarryAreRefusedNeverDropped()
    {
        var cases = new (ContainerMount Mount, string Field)[]
        {
            (new() { Kind = ContainerMountKind.Tmpfs, Target = "/t" }, "Mounts[0].Kind"),
            (new() { Kind = ContainerMountKind.AnonymousVolume, Target = "/t" }, "Mounts[0].Kind"),
            (new() { Kind = ContainerMountKind.Bind, Source = @"C:\one", Target = "/t", CreateSourceIfMissing = true },
                "Mounts[0].CreateSourceIfMissing"),
            (new() { Kind = ContainerMountKind.Bind, Source = @"C:\one", Target = "/t", BindRecursive = "enabled" },
                "Mounts[0].BindRecursive"),
            (new() { Kind = ContainerMountKind.NamedVolume, Source = "data", Target = "/t", VolumeDriver = "local" },
                "Mounts[0].VolumeDriver"),
            (new() { Kind = ContainerMountKind.NamedVolume, Source = "data", Target = "/t", VolumeLabels = [new() { Key = "a", Value = "b" }] },
                "Mounts[0].VolumeLabels"),
            (new() { Kind = ContainerMountKind.NamedVolume, Source = "data", Target = "/t", Consistency = "cached" },
                "Mounts[0].Consistency")
        };

        foreach (var (mount, field) in cases)
        {
            var validation = Validate(ValidConfiguration(mounts: [mount]), host: Facts());

            Assert.Null(validation.Plan);
            var error = Assert.Single(validation.Errors);
            Assert.Equal(field, error.Field);
            Assert.Equal(RunConfigurationErrorCode.FieldNotSupported, error.Code);
        }
    }

    [Fact]
    public void ANullMountAndAnEmptySourceAreFlaggedBesideTheSource()
    {
        var validation = Validate(
            ValidConfiguration(mounts: [null!, Volume("", "/data"), Folder("", "/other")]),
            host: Facts());

        Assert.Equal(["Mounts[0].Source", "Mounts[1].Source", "Mounts[2].Source"], validation.Errors.Select(error => error.Field));
        Assert.All(validation.Errors, error => Assert.Equal(RunConfigurationErrorCode.MountSourceRequired, error.Code));
    }

    [Fact]
    public void ANullMountListStaysRefused()
    {
        var configuration = new ContainerRunConfiguration { Image = "synthetic/run:latest", Name = "run-261", Mounts = null! };

        AssertInvalid(Validate(configuration), nameof(ContainerRunConfiguration.Mounts));
    }

    [Fact]
    public void APlanWithAnotherMountIsAnotherPlanSoAChangeAfterTheReviewIsStale()
    {
        var first = AssertPlan(ValidConfiguration(mounts: [Folder(@"C:\one", "/one")]), Facts());

        Assert.Equal(first, AssertPlan(ValidConfiguration(mounts: [Folder(@"C:\one", "/one")]), Facts()));
        Assert.NotEqual(first, AssertPlan(ValidConfiguration(mounts: [Folder(@"C:\two", "/one")]), Facts()));
        Assert.NotEqual(first, AssertPlan(ValidConfiguration(mounts: [Folder(@"C:\one", "/two")]), Facts()));
        Assert.NotEqual(first, AssertPlan(ValidConfiguration(mounts: [Folder(@"C:\one", "/one", readOnly: false)]), Facts()));
        Assert.NotEqual(first, AssertPlan(ValidConfiguration(), Facts()));
    }

    [Fact]
    public void ThePreviewNeverHoldsAMount()
    {
        var validation = Validate(ValidConfiguration(mounts: [Folder(@"C:\Projects\app", "/srv/app")]), host: Facts());

        Assert.NotNull(validation.Plan);
        Assert.DoesNotContain("--mount", validation.Preview.CliArguments!);
        Assert.DoesNotContain(validation.Preview.CliArguments!, argument => argument.Contains("Projects", StringComparison.Ordinal));
    }

    private static ContainerMount Folder(string source, string target, bool readOnly = true) =>
        new() { Kind = ContainerMountKind.Bind, Source = source, Target = target, ReadOnly = readOnly };

    [Theory]
    [InlineData(null)]
    [InlineData("no")]
    public void ARunWithoutARestartPolicyTakesTheSdkRouteEvenOnOlderWslc(string? name)
    {
        var plan = AssertPlan(ValidConfiguration(restartPolicy: name));

        Assert.Equal(OrdinaryRunRoute.Sdk, plan.Route);
        Assert.Equal(OrdinaryRestartPolicy.No, plan.Restart);
    }

    [Theory]
    [InlineData("on-failure", OrdinaryRestartPolicy.OnFailure)]
    [InlineData("always", OrdinaryRestartPolicy.Always)]
    [InlineData("unless-stopped", OrdinaryRestartPolicy.UnlessStopped)]
    public void ARestartPolicyMovesTheRunToTheCommandLineRoute(string name, OrdinaryRestartPolicy policy)
    {
        var validation = Validate(ValidConfiguration(restartPolicy: name), capabilities: Wslc310);

        Assert.Empty(validation.Errors);
        Assert.Equal(OrdinaryRunRoute.Cli, validation.Plan!.Route);
        Assert.Equal(policy, validation.Plan.Restart);
    }

    [Theory]
    [InlineData("3.0.4", "3.0.4")]
    [InlineData("3.0.5", "3.0.5")]
    [InlineData("3.1.0", "3.0.5")]
    [InlineData("3.0.5", "3.1.0")]
    public void ARestartPolicyIsRefusedBesideItsFieldWhenWslcIsOlderThan310(string client, string runtime)
    {
        var validation = Validate(
            ValidConfiguration(restartPolicy: "always"),
            capabilities: Known with { ClientVersion = client, InstalledRuntimeVersion = runtime });

        var error = Assert.Single(validation.Errors);
        Assert.Equal("RestartPolicy", error.Field);
        Assert.Equal(RunConfigurationErrorCode.RestartPolicyUnavailable, error.Code);
        Assert.Null(validation.Plan);
    }

    [Theory]
    [InlineData("never")]
    [InlineData("No")]
    [InlineData("ALWAYS")]
    [InlineData("on-failure:3")]
    [InlineData("")]
    public void ARestartPolicyThatWslcDoesNotKnowIsRefusedNeverDropped(string name)
    {
        var validation = Validate(ValidConfiguration(restartPolicy: name), capabilities: Wslc310);

        var error = Assert.Single(validation.Errors);
        Assert.Equal("RestartPolicy", error.Field);
        Assert.Equal(RunConfigurationErrorCode.FieldNotSupported, error.Code);
        Assert.Null(validation.Plan);
    }

    [Fact]
    public void ALineBreakInAValueIsRefusedBesideItsFieldOnlyOnTheCommandLineRoute()
    {
        var variables = new[] { Variable("A", "line one\nline two"), Variable("B", "a\rb"), Variable("C", "tab\there") };

        var sdk = Validate(ValidConfiguration(environment: variables));
        var cli = Validate(ValidConfiguration(environment: variables, restartPolicy: "always"), capabilities: Wslc310);

        Assert.NotNull(sdk.Plan);
        Assert.Null(cli.Plan);
        Assert.Equal(["Environment[0].Value", "Environment[1].Value"], cli.Errors.Select(error => error.Field));
        Assert.All(cli.Errors, error => Assert.Equal(RunConfigurationErrorCode.EnvironmentValueLineBreak, error.Code));
    }

    [Fact]
    public void AnUnavailableRestartPolicyDoesNotAlsoFlagTheLineBreaksItWouldHaveCaused()
    {
        var validation = Validate(
            ValidConfiguration(environment: [Variable("A", "line one\nline two")], restartPolicy: "always"));

        Assert.Equal(RunConfigurationErrorCode.RestartPolicyUnavailable, Assert.Single(validation.Errors).Code);
    }

    [Fact]
    public void APlanCanNotCarryARestartPolicyOnTheSdkRouteOrTheCommandLineRouteWithoutOne()
    {
        var session = new RuntimeSession(7, "owned");

        Assert.Throws<ArgumentException>(() => new OrdinaryContainerRunPlan(
            session, "synthetic/run:latest", imageId, "run", ImmutableArray<string>.Empty, ImmutableArray<OrdinaryRunPort>.Empty,
            OrdinaryRunRoute.Sdk, restart: OrdinaryRestartPolicy.Always));
        Assert.Throws<ArgumentException>(() => new OrdinaryContainerRunPlan(
            session, "synthetic/run:latest", imageId, "run", ImmutableArray<string>.Empty, ImmutableArray<OrdinaryRunPort>.Empty,
            OrdinaryRunRoute.Cli, restart: OrdinaryRestartPolicy.No));
    }

    [Fact]
    public void APlanWithAnotherRestartPolicyIsAnotherPlanSoAChangeAfterTheReviewIsStale()
    {
        var always = Validate(ValidConfiguration(restartPolicy: "always"), capabilities: Wslc310).Plan!;

        Assert.Equal(always, Validate(ValidConfiguration(restartPolicy: "always"), capabilities: Wslc310).Plan);
        Assert.NotEqual(always, Validate(ValidConfiguration(restartPolicy: "on-failure"), capabilities: Wslc310).Plan);
        Assert.NotEqual(always, Validate(ValidConfiguration(), capabilities: Wslc310).Plan);
    }

    private static ContainerMount Volume(string name, string target, bool readOnly = false) =>
        new() { Kind = ContainerMountKind.NamedVolume, Source = name, Target = target, ReadOnly = readOnly };

    private static OrdinaryRunHostFacts Facts(RunFolderProblem problem = RunFolderProblem.None) =>
        new() { Folders = new FakeFolders(_ => problem), Volumes = new HostVolumeSnapshot(["data", "pgdata"]) };

    private sealed class FakeFolders(Func<string, RunFolderProblem>? answer = null, Func<string, string>? realPath = null) : IRunFolderChecker
    {
        public List<string> Checked { get; } = [];

        public RunFolderCheck Check(string path)
        {
            Checked.Add(path);
            var problem = answer?.Invoke(path) ?? RunFolderProblem.None;
            return problem == RunFolderProblem.None && realPath is not null
                ? RunFolderCheck.Shareable(realPath(path))
                : RunFormFixtures.FolderAnswer(problem, path);
        }
    }

    [Fact]
    public void ExactImageBindingRejectsDanglingShortAndMismatchedRows()
    {
        var cases = new[]
        {
            (Image: new ImageSummary(imageId, "<none>", "<none>", "1"),
                Message: "Use a non-dangling image row."),
            (Image: new ImageSummary("sha256:abc", "synthetic/run", "latest", "1"),
                Message: "Use an image row with a full digest."),
            (Image: Image with { Repository = "other/run" },
                Message: "Use the exact image row reference.")
        };
        foreach (var (image, message) in cases)
        {
            var validation = Validate(ValidConfiguration(), image: image);
            Assert.Null(validation.Plan);
            Assert.Contains(validation.Errors, error =>
                error.Field == nameof(ContainerRunConfiguration.Image) && error.Message == message);
        }

        var caseMismatch = Validate(new ContainerRunConfiguration
        {
            Image = "synthetic/run:LATEST",
            Name = "run-261"
        });
        AssertInvalid(caseMismatch, nameof(ContainerRunConfiguration.Image));
    }

    [Fact]
    public void BuildPreviewErrorsAreAllPreserved()
    {
        var cases = new[]
        {
            (ValidConfiguration(command: ["sh", "bad\0argument"]), Known),
            (ValidConfiguration(name: "-invalid"), Known),
            (ValidConfiguration(), Known with { SdkPackageVersion = "3.0.4" }),
            (new ContainerRunConfiguration { Image = "synthetic/run:latest", Name = "run-261", Detach = true }, Known)
        };
        foreach (var (configuration, capabilities) in cases)
        {
            var preview = ContainerRunCommandBuilder.BuildPreview(
                configuration, Target, capabilities, ContainerCreationMode.Create);
            var validation = Validate(configuration, capabilities: capabilities);
            Assert.NotEmpty(preview.Errors);
            Assert.All(preview.Errors, expected => Assert.Contains(validation.Errors, actual => actual == expected));
            Assert.Null(validation.Plan);
        }
    }

    [Fact]
    public void PreviewMatchesBuilderPreviewOfCallerConfigurationForEveryProperty()
    {
        var properties = typeof(ContainerRunConfiguration)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance);

        foreach (var property in properties)
        {
            if (allowedPropertyNames.Contains(property.Name))
                continue;

            var configuration = new ContainerRunConfiguration
            {
                Image = "synthetic/run:latest",
                Name = "probe"
            };
            var value = property.Name == nameof(ContainerRunConfiguration.HealthCheck)
                ? new ContainerHealthCheck { Disable = true }
                : NonDefaultValue(property.Name);
            property.SetValue(configuration, value);

            var defaultPreview = ContainerRunCommandBuilder.BuildPreview(
                new ContainerRunConfiguration
                {
                    Image = "synthetic/run:latest",
                    Name = "probe"
                },
                Target,
                Known,
                ContainerCreationMode.Create);
            var expectedPreview = ContainerRunCommandBuilder.BuildPreview(
                configuration,
                Target,
                Known,
                ContainerCreationMode.Create);

            Assert.True(
                !defaultPreview.Errors.SequenceEqual(expectedPreview.Errors) ||
                !CliArgumentsEqual(defaultPreview.CliArguments, expectedPreview.CliArguments),
                $"Property '{property.Name}' used a preview-neutral value.");

            var preview = Validate(configuration).Preview;
            Assert.True(
                preview.Errors.SequenceEqual(expectedPreview.Errors),
                $"Property '{property.Name}' did not preserve BuildPreview errors.");
            Assert.True(
                CliArgumentsEqual(preview.CliArguments, expectedPreview.CliArguments),
                $"Property '{property.Name}' did not preserve BuildPreview CLI arguments.");
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void NameIsRequired(string? name) =>
        AssertInvalid(Validate(ValidConfiguration(name: name)), nameof(ContainerRunConfiguration.Name));

    [Fact]
    public void ExactNonemptyTargetIsRequired() =>
        AssertInvalid(Validate(ValidConfiguration(), target: new(7, "")), "Target");

    [Fact]
    public void PlansUseOrdinalMemberAndCommandSequenceEquality()
    {
        var firstCommand = ImmutableArray.Create("sh", "-c", "literal");
        var secondCommand = ImmutableArray.CreateRange<string>(["sh", "-c", "literal"]);
        Assert.NotEqual(firstCommand, secondCommand);

        var first = Plan(firstCommand);
        var second = Plan(secondCommand);
        var differentCommand = Plan(["sh", "-c", "different"]);
        var differentCase = new OrdinaryContainerRunPlan(
            Target, "synthetic/run:latest", imageId, "RUN-261", secondCommand, null);

        Assert.Equal(first, second);
        Assert.NotEqual(first, differentCommand);
        Assert.NotEqual(first, differentCase);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
        Assert.True(first == second);
        Assert.True(first != differentCommand);
    }

    [Fact]
    public void APlanWithAnotherEnvironmentValueIsAnotherPlanSoAChangeAfterTheReviewIsStale()
    {
        var first = AssertPlan(ValidConfiguration(environment: [Variable("A", "1")]));

        Assert.Equal(first, AssertPlan(ValidConfiguration(environment: [Variable("A", "1")])));
        Assert.Equal(first.GetHashCode(), AssertPlan(ValidConfiguration(environment: [Variable("A", "1")])).GetHashCode());
        Assert.NotEqual(first, AssertPlan(ValidConfiguration(environment: [Variable("A", "2")])));
        Assert.NotEqual(first, AssertPlan(ValidConfiguration(environment: [Variable("B", "1")])));
        Assert.NotEqual(first, AssertPlan(ValidConfiguration(environment: [Variable("A", "1", hidden: true)])));
        Assert.NotEqual(first, AssertPlan(ValidConfiguration()));
    }

    [Fact]
    public void CliReviewWindowRemainsPartOfAdmission()
    {
        var unreviewed = Validate(ValidConfiguration(), capabilities: Known with { ClientVersion = "3.0.2" });
        AssertInvalid(unreviewed, "ClientVersion");
        foreach (var v in new[] { "3.0.5", "3.1.0" })
        {
            var reviewed = Validate(ValidConfiguration(), capabilities: Known with { ClientVersion = v });
            Assert.Empty(reviewed.Errors);
            Assert.NotNull(reviewed.Plan);
        }

        var validation = Validate(ValidConfiguration());
        Assert.Empty(validation.Errors);
        Assert.NotNull(validation.Preview.CliArguments);
        Assert.NotNull(validation.Plan);
    }

    [Fact]
    public void DiagnosticsDoNotEchoAdmissionValues()
    {
        const string sensitive = "synthetic-private-value";
        var validation = Validate(new ContainerRunConfiguration
        {
            Image = sensitive,
            Name = sensitive + "!",
            Ports = [Port(address: sensitive + ".invalid")]
        });
        Assert.Null(validation.Plan);
        Assert.DoesNotContain(sensitive, string.Join(" ", validation.Errors), StringComparison.Ordinal);
    }

    private static OrdinaryContainerRunPlan AssertPlan(
        ContainerRunConfiguration configuration, OrdinaryRunHostFacts? host = null)
    {
        var validation = Validate(configuration, host: host);
        Assert.Empty(validation.Errors);
        return Assert.IsType<OrdinaryContainerRunPlan>(validation.Plan);
    }

    private static OrdinaryContainerRunPlan Plan(ImmutableArray<string> command) =>
        new(Target, "synthetic/run:latest", imageId, "run-261", command, null);

    private static ContainerRunConfiguration ValidConfiguration(
        string? name = "run-261",
        IReadOnlyList<string>? command = null,
        IReadOnlyList<ContainerPortMapping>? ports = null,
        IReadOnlyList<string>? entrypoint = null,
        string? workingDirectory = null,
        IReadOnlyList<ContainerEnvironmentVariable>? environment = null,
        IReadOnlyList<ContainerMount>? mounts = null,
        string? restartPolicy = null) =>
        new()
        {
            Image = "synthetic/run:latest",
            Name = name,
            Command = command ?? [],
            Ports = ports ?? [],
            Entrypoint = entrypoint,
            WorkingDirectory = workingDirectory,
            Environment = environment ?? [],
            Mounts = mounts ?? [],
            RestartPolicy = restartPolicy
        };

    private static RuntimeCapabilityContext Wslc310 => Known with { ClientVersion = "3.1.0", InstalledRuntimeVersion = "3.1.0" };

    private static ContainerEnvironmentVariable Variable(
        string name, string value = "", bool hidden = false, bool required = false,
        string? license = null, bool licenseAccepted = false) =>
        new()
        {
            Name = name,
            Value = value,
            Hidden = hidden,
            Required = required,
            License = license,
            LicenseAccepted = licenseAccepted
        };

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

    private static OrdinaryContainerRunValidation Validate(
        ContainerRunConfiguration configuration,
        ImageSummary? image = null,
        RuntimeSession? target = null,
        RuntimeCapabilityContext? capabilities = null,
        OrdinaryRunHostFacts? host = null) =>
        OrdinaryContainerRunPolicy.Validate(configuration, image ?? Image, target ?? Target, capabilities ?? Known, host);

    private static void AssertInvalid(OrdinaryContainerRunValidation validation, string field)
    {
        Assert.Null(validation.Plan);
        Assert.Contains(validation.Errors, error => error.Field == field);
    }

    private static bool CliArgumentsEqual(IReadOnlyList<string>? first, IReadOnlyList<string>? second) =>
        first is null
            ? second is null
            : second is not null && first.SequenceEqual(second, StringComparer.Ordinal);

    private static object NonDefaultValue(string property) => property switch
    {
        nameof(ContainerRunConfiguration.AutoRemove) => true,
        nameof(ContainerRunConfiguration.Detach) => true,
        nameof(ContainerRunConfiguration.Environment) =>
            new[] { new ContainerEnvironmentVariable { Name = "VALUE", Value = "literal" } },
        nameof(ContainerRunConfiguration.EnvironmentFiles) => new[] { @"C:\synthetic.env" },
        nameof(ContainerRunConfiguration.Mounts) =>
            new[] { new ContainerMount { Kind = ContainerMountKind.NamedVolume, Source = "data", Target = "/data" } },
        nameof(ContainerRunConfiguration.Networks) => new[] { new ContainerNetworkAttachment { Name = "front" } },
        nameof(ContainerRunConfiguration.Entrypoint) => new[] { "/bin/true" },
        nameof(ContainerRunConfiguration.WorkingDirectory) => "/work",
        nameof(ContainerRunConfiguration.User) => "1000",
        nameof(ContainerRunConfiguration.Labels) => new[] { new ContainerLabel { Key = "key", Value = "value" } },
        nameof(ContainerRunConfiguration.Cpus) => 0.5m,
        nameof(ContainerRunConfiguration.MemoryBytes) => 1L,
        nameof(ContainerRunConfiguration.Gpus) => "all",
        nameof(ContainerRunConfiguration.HealthCheck) => new ContainerHealthCheck(),
        nameof(ContainerRunConfiguration.Hostname) => "host",
        nameof(ContainerRunConfiguration.Domainname) => "example.test",
        nameof(ContainerRunConfiguration.DnsServers) => new[] { "127.0.0.1" },
        nameof(ContainerRunConfiguration.DnsSearchDomains) => new[] { "example.test" },
        nameof(ContainerRunConfiguration.DnsOptions) => new[] { "debug" },
        nameof(ContainerRunConfiguration.PrimaryIpAddress) => "192.168.1.2",
        nameof(ContainerRunConfiguration.NetworkContainerId) => "container",
        nameof(ContainerRunConfiguration.Interactive) => true,
        nameof(ContainerRunConfiguration.Tty) => true,
        nameof(ContainerRunConfiguration.PublishAll) => true,
        nameof(ContainerRunConfiguration.PullPolicy) => ContainerPullPolicy.Never,
        nameof(ContainerRunConfiguration.ContainerIdFile) => @"C:\synthetic.cid",
        nameof(ContainerRunConfiguration.SharedMemoryBytes) => 1L,
        nameof(ContainerRunConfiguration.StopSignal) => 1,
        nameof(ContainerRunConfiguration.StopTimeoutSeconds) => 0,
        nameof(ContainerRunConfiguration.Ulimits) => new[] { new ContainerUlimit { Name = "nofile", Soft = 1 } },
        nameof(ContainerRunConfiguration.RestartPolicy) => "never",
        nameof(ContainerRunConfiguration.Privileged) => false,
        nameof(ContainerRunConfiguration.CapabilitiesToAdd) => new[] { "NET_ADMIN" },
        nameof(ContainerRunConfiguration.CapabilitiesToDrop) => new[] { "CHOWN" },
        _ => throw new InvalidOperationException($"No non-default value is defined for {property}.")
    };

    private static bool ValuesDiffer(object? value, object? defaultValue, Type type)
    {
        if (type == typeof(string))
            return !string.Equals((string?)value, (string?)defaultValue, StringComparison.Ordinal);
        var values = value as IEnumerable;
        var defaults = defaultValue as IEnumerable;
        if (values is not null || defaults is not null)
        {
            if (values is null || defaults is null)
                return true;
            var valueEnumerator = values.GetEnumerator();
            var defaultEnumerator = defaults.GetEnumerator();
            while (true)
            {
                var hasValue = valueEnumerator.MoveNext();
                var hasDefault = defaultEnumerator.MoveNext();
                if (hasValue != hasDefault)
                    return true;
                if (!hasValue)
                    return false;
                if (!Equals(valueEnumerator.Current, defaultEnumerator.Current))
                    return true;
            }
        }
        return !Equals(value, defaultValue);
    }

    private sealed class SequenceReadList<T>(
        IReadOnlyList<T> firstRead,
        IReadOnlyList<T> laterReads,
        IReadOnlyList<T>? indexReads = null)
        : IReadOnlyList<T>
    {
        private int enumerationCount;

        public List<string> Reads { get; } = [];
        public int Count
        {
            get
            {
                Reads.Add("Count");
                return firstRead.Count;
            }
        }

        public T this[int index]
        {
            get
            {
                Reads.Add($"Index:{index}");
                return (indexReads ?? laterReads)[index];
            }
        }

        public IEnumerator<T> GetEnumerator()
        {
            enumerationCount++;
            Reads.Add($"Enumerate:{enumerationCount}");
            return enumerator();

            IEnumerator<T> enumerator()
            {
                var values = enumerationCount == 1 ? firstRead : laterReads;
                for (var index = 0; index < values.Count; index++)
                    yield return values[index];
            }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}

using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class VolumeCreateTests
{
    private static readonly RuntimeSession session = new(7, "Dev & Test");
    private static readonly RuntimeCapabilityContext capable = new(
        "3.1.0", "3.1.0", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Store);

    [Fact]
    public void GuestVolumeSendsTheDriverAndTheNameOnly()
    {
        var argv = VolumeMutationCommandBuilder.BuildCreate(session, new("data"), capable);

        Assert.Equal(["--session", "Dev & Test", "volume", "create", "--driver", "guest", "data"], argv);
    }

    [Theory]
    [InlineData(1, "1073741824")]
    [InlineData(10, "10737418240")]
    [InlineData(1024, "1099511627776")]
    public void VhdVolumeSendsTheExactNumberOfBytes(int gigabytes, string bytes)
    {
        var argv = VolumeMutationCommandBuilder.BuildCreate(
            session, new("data", VolumeType.Vhd, gigabytes), capable);

        Assert.Equal(
            ["--session", "Dev & Test", "volume", "create", "--driver", "vhd", "--opt", "SizeBytes=" + bytes, "data"],
            argv);
    }

    [Fact]
    public void AGuestVolumeNeverSendsALeftoverSize()
    {
        var argv = VolumeMutationCommandBuilder.BuildCreate(
            session, new("data", VolumeType.Guest, 5), capable);

        Assert.DoesNotContain("--opt", argv);
        Assert.Equal(7, argv.Count);
    }

    [Theory]
    [InlineData(VolumeType.Guest, 0)]
    [InlineData(VolumeType.Vhd, 8)]
    public void CreateNeverSendsPruneForceRemoveOrASecondTarget(VolumeType type, int gigabytes)
    {
        var argv = VolumeMutationCommandBuilder.BuildCreate(session, new("a.b_c-9", type, gigabytes), capable);

        string[] forbidden = ["prune", "--force", "-f", "rm", "remove", "delete", "--all", "--label", "--volumes"];
        Assert.All(forbidden, token => Assert.DoesNotContain(token, argv));
        Assert.Equal(1, argv.Count(value => value == "a.b_c-9"));
        Assert.Equal(1, argv.Count(value => value == "create"));
        Assert.Equal("a.b_c-9", argv[^1]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("-data")]
    [InlineData("--force")]
    [InlineData("_data")]
    [InlineData(".data")]
    [InlineData("da ta")]
    [InlineData("data\n")]
    [InlineData("données")]
    [InlineData("a/b")]
    [InlineData("a=b")]
    [InlineData(" data")]
    [InlineData("data ")]
    [InlineData("data\t")]
    public void BuilderRefusesNamesThatWslcOrPodWinRefuse(string name)
    {
        Assert.Throws<ArgumentException>(() =>
            VolumeMutationCommandBuilder.BuildCreate(session, new(name), capable));
    }

    [Fact]
    public void EveryCharacterBesideTheAcceptedOnesIsRefusedInTheMiddleOfAName()
    {
        // One character at a time, with no space beside it: the first 590 code points, then letters and digits of
        // other scripts that char.IsLetterOrDigit would accept.
        var others = new[] { '\u0663', '\u0967', '\uFF21', '\uFF41', '\uFF10', '\u0430', '\u03B1', '\u2028', '\u0085', '\u00A0' };
        foreach (var c in Enumerable.Range(0, 0x250).Select(code => (char)code).Concat(others))
        {
            var accepted = c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '-' or '_' or '.';

            var error = ResourceNames.Check("a" + c + "b", isNetwork: false);

            Assert.True(accepted == (error is null), $"U+{(int)c:X4} was {(error is null ? "accepted" : "refused")}.");
        }

        var surrogatePair = "a\U0001D49Cb";
        Assert.Equal(ResourceCreateErrorCode.NameInvalidCharacter, ResourceNames.Check(surrogatePair, isNetwork: false));
    }

    [Theory]
    [InlineData(VolumeType.Vhd, 0)]
    [InlineData(VolumeType.Vhd, -1)]
    [InlineData(VolumeType.Vhd, 1025)]
    [InlineData((VolumeType)7, 0)]
    public void BuilderRefusesAnInvalidSizeOrType(VolumeType type, int gigabytes)
    {
        Assert.Throws<ArgumentException>(() =>
            VolumeMutationCommandBuilder.BuildCreate(session, new("data", type, gigabytes), capable));
    }

    [Theory]
    [InlineData(-1, "x")]
    [InlineData(1, "")]
    [InlineData(1, "-s")]
    [InlineData(1, "a\nb")]
    public void BuilderRefusesAnInexactSession(long id, string name)
    {
        Assert.Throws<ArgumentException>(() =>
            VolumeMutationCommandBuilder.BuildCreate(new(id, name), new("data"), capable));
    }

    [Theory]
    [InlineData("a", null)]
    [InlineData("A-b_c.d9", null)]
    [InlineData("bridge", null)]
    [InlineData("default", null)]
    [InlineData("", ResourceCreateErrorCode.NameRequired)]
    [InlineData("   ", ResourceCreateErrorCode.NameRequired)]
    [InlineData("-a", ResourceCreateErrorCode.NameInvalidStart)]
    [InlineData("_a", ResourceCreateErrorCode.NameInvalidStart)]
    [InlineData(".a", ResourceCreateErrorCode.NameInvalidStart)]
    [InlineData("a b", ResourceCreateErrorCode.NameInvalidCharacter)]
    [InlineData("é", ResourceCreateErrorCode.NameInvalidCharacter)]
    [InlineData("a\u0000b", ResourceCreateErrorCode.NameInvalidCharacter)]
    public void VolumeNamesFollowTheWslcRulesAndStartWithALetterOrDigit(string name, ResourceCreateErrorCode? expected)
    {
        var errors = VolumeCreateValidator.Validate(new(name));

        ResourceCreateErrorCode[] codes = expected is { } code ? [code] : [];
        Assert.Equal(codes, errors.Select(error => error.Code));
    }

    [Fact]
    public void ANameMayHave255CharactersButNotMore()
    {
        Assert.Empty(VolumeCreateValidator.Validate(new(new string('a', 255))));
        Assert.Equal([ResourceCreateErrorCode.NameTooLong],
            VolumeCreateValidator.Validate(new(new string('a', 256))).Select(error => error.Code));
    }

    [Theory]
    [InlineData(VolumeType.Vhd, 0, ResourceCreateErrorCode.SizeRequired)]
    [InlineData(VolumeType.Vhd, -5, ResourceCreateErrorCode.SizeOutOfRange)]
    [InlineData(VolumeType.Vhd, 1025, ResourceCreateErrorCode.SizeOutOfRange)]
    [InlineData(VolumeType.Vhd, int.MaxValue, ResourceCreateErrorCode.SizeOutOfRange)]
    [InlineData((VolumeType)3, 4, ResourceCreateErrorCode.TypeInvalid)]
    public void VhdSizesRunFromOneToOneThousandTwentyFourGigabytes(
        VolumeType type, int gigabytes, ResourceCreateErrorCode expected)
    {
        Assert.Equal([expected],
            VolumeCreateValidator.Validate(new("data", type, gigabytes)).Select(error => error.Code));
        Assert.Empty(VolumeCreateValidator.Validate(new("data", VolumeType.Vhd, 1)));
        Assert.Empty(VolumeCreateValidator.Validate(new("data", VolumeType.Vhd, 1024)));
        Assert.Empty(VolumeCreateValidator.Validate(new("data", VolumeType.Guest, 0)));
    }

    [Theory]
    [InlineData("3.1.0", true)]
    [InlineData("3.1.0.0", true)]
    [InlineData("3.1.1", true)]
    [InlineData("3.2.0", true)]
    [InlineData("4.0.0", true)]
    [InlineData("3.0.5", false)]
    [InlineData("3.0.4", false)]
    [InlineData("3.0.3", false)]
    [InlineData("3.0.2", false)]
    [InlineData("malformed", false)]
    [InlineData(null, false)]
    public void OnlyWslc310OrLaterMayCreate(string? version, bool available)
    {
        var capability = ResourceCreationCapability.Evaluate(capable with { ClientVersion = version });

        Assert.Equal(available, capability.IsAvailable);
        Assert.Equal(version is "3.0.3" or "3.0.4" or "3.0.5", capability.ClientTooOld);
    }

    [Theory]
    [InlineData(22000)]
    [InlineData(null)]
    public void AnUnsupportedWindowsBuildBlocksCreationWithoutBlamingTheClient(int? build)
    {
        var capability = ResourceCreationCapability.Evaluate(capable with { WindowsBuild = build });

        Assert.False(capability.IsAvailable);
        Assert.False(capability.ClientTooOld);
    }

    [Fact]
    public async Task ARuntimeOlderThan310NeverReachesTheProcessRunner()
    {
        var runner = new FakeRunner(new CommandResult(0, "data\n", ""));
        var old = capable with { ClientVersion = "3.0.5" };

        await Assert.ThrowsAsync<NotSupportedException>(() => new WslcClient(runner).CreateVolumeAsync(
            session, new("data"), old, CancellationToken.None));

        Assert.Empty(runner.Arguments);
        var plan = VolumeMutationPlanner.PlanCreate(Inventory(), new("data"), old);
        Assert.False(plan.IsExecutable);
        Assert.True(plan.Capability.ClientTooOld);
        Assert.Empty(plan.Errors);
        await Assert.ThrowsAsync<InvalidOperationException>(() => new VolumeMutationService(new FakePort())
            .CreateAsync(plan, new(session, new("data")), old, CancellationToken.None));
    }

    [Fact]
    public void PlannerRefusesAnExistingNameAndANameThatDiffersOnlyByCase()
    {
        var inventory = Inventory("Data", "other");

        Assert.Equal([ResourceCreateErrorCode.NameExists],
            VolumeMutationPlanner.PlanCreate(inventory, new("Data"), capable).Errors.Select(error => error.Code));
        Assert.Equal([ResourceCreateErrorCode.NameExistsDifferingCase],
            VolumeMutationPlanner.PlanCreate(inventory, new("data"), capable).Errors.Select(error => error.Code));
        Assert.True(VolumeMutationPlanner.PlanCreate(inventory, new("fresh"), capable).IsExecutable);
    }

    [Fact]
    public void PlannerChecksTheNameFormatBeforeTheList()
    {
        var plan = VolumeMutationPlanner.PlanCreate(Inventory("a b"), new("a b"), capable);

        Assert.Equal([ResourceCreateErrorCode.NameInvalidCharacter], plan.Errors.Select(error => error.Code));
    }

    [Fact]
    public async Task ServiceNeedsConsentForTheExactSessionAndEveryOptionBeforeReading()
    {
        var request = new VolumeCreateRequest("data", VolumeType.Vhd, 10);
        var plan = VolumeMutationPlanner.PlanCreate(Inventory(), request, capable);
        var port = new FakePort();
        var service = new VolumeMutationService(port);

        await Assert.ThrowsAsync<VolumeMutationConsentRequiredException>(() =>
            service.CreateAsync(plan, null, capable, CancellationToken.None));
        await Assert.ThrowsAsync<VolumeMutationConsentRequiredException>(() => service.CreateAsync(
            plan, new(new RuntimeSession(8, "Other"), request), capable, CancellationToken.None));
        await Assert.ThrowsAsync<VolumeMutationConsentRequiredException>(() => service.CreateAsync(
            plan, new(session, request with { SizeGigabytes = 11 }), capable, CancellationToken.None));
        await Assert.ThrowsAsync<VolumeMutationConsentRequiredException>(() => service.CreateAsync(
            plan, new(session, request with { Type = VolumeType.Guest }), capable, CancellationToken.None));
        await Assert.ThrowsAsync<VolumeMutationConsentRequiredException>(() => service.CreateAsync(
            plan, new(session, request with { Name = "Data" }), capable, CancellationToken.None));

        Assert.Empty(port.Events);
        Assert.Throws<ArgumentException>(() => new VolumeCreateConsent(session, new("-data")));
    }

    [Fact]
    public async Task ServiceReadsAgainThenRunsExactlyOneCommandForTheExactRequest()
    {
        var request = new VolumeCreateRequest("data", VolumeType.Vhd, 10);
        var port = new FakePort(Inventory("other"));
        var plan = VolumeMutationPlanner.PlanCreate(Inventory("other"), request, capable);

        var result = await new VolumeMutationService(port).CreateAsync(
            plan, new(session, request), capable, CancellationToken.None);

        Assert.Equal(ResourceCreateStatus.Succeeded, result.Status);
        Assert.False(result.WasCanceled);
        Assert.Equal(["read", "create:data"], port.Events);
        Assert.Equal([request], port.Created);
        Assert.Equal([session], port.Sessions);
        Assert.Equal([capable, capable], port.Contexts);
    }

    [Theory]
    [InlineData("data")]
    [InlineData("DATA")]
    public async Task AnExistingNameFoundAtTheSecondCheckEndsBeforeTheCommand(string existing)
    {
        var request = new VolumeCreateRequest("data");
        var plan = VolumeMutationPlanner.PlanCreate(Inventory(), request, capable);
        var port = new FakePort(Inventory(existing));

        var result = await new VolumeMutationService(port).CreateAsync(
            plan, new(session, request), capable, CancellationToken.None);

        Assert.Equal(ResourceCreateStatus.AlreadyExists, result.Status);
        Assert.Equal(["read"], port.Events);
    }

    [Fact]
    public async Task ANameThatAppearsAfterTheSecondCheckBecomesAlreadyExistsNotFailed()
    {
        var request = new VolumeCreateRequest("data");
        var plan = VolumeMutationPlanner.PlanCreate(Inventory(), request, capable);
        var port = new FakePort(Inventory()) { CreateStatus = ResourceCreatePortStatus.AlreadyExists };

        var result = await new VolumeMutationService(port).CreateAsync(
            plan, new(session, request), capable, CancellationToken.None);

        Assert.Equal(ResourceCreateStatus.AlreadyExists, result.Status);
        Assert.Equal(["read", "create:data"], port.Events);
    }

    [Fact]
    public async Task AChangedSessionOrAFailedReadEndsBeforeTheCommand()
    {
        var request = new VolumeCreateRequest("data");
        var plan = VolumeMutationPlanner.PlanCreate(Inventory(), request, capable);
        var changed = Inventory() with { Session = new RuntimeSession(8, "Other") };

        var other = new FakePort(changed);
        var otherResult = await new VolumeMutationService(other).CreateAsync(
            plan, new(session, request), capable, CancellationToken.None);
        var broken = new FakePort { ReadError = new IOException("private") };
        var brokenResult = await new VolumeMutationService(broken).CreateAsync(
            plan, new(session, request), capable, CancellationToken.None);

        Assert.Equal(ResourceCreateStatus.NotAttempted, otherResult.Status);
        Assert.Equal(ResourceCreateStatus.NotAttempted, brokenResult.Status);
        Assert.False(otherResult.WasCanceled);
        Assert.False(brokenResult.WasCanceled);
        Assert.DoesNotContain("private", brokenResult.Message, StringComparison.Ordinal);
        Assert.Equal(["read"], other.Events);
        Assert.Equal(["read"], broken.Events);
    }

    [Theory]
    [InlineData(ResourceCreatePortStatus.Failed, ResourceCreateStatus.Failed)]
    [InlineData(ResourceCreatePortStatus.Unknown, ResourceCreateStatus.Unknown)]
    [InlineData(ResourceCreatePortStatus.Succeeded, ResourceCreateStatus.Succeeded)]
    public async Task ServiceMapsTheOutcomeOfTheOneCommand(
        ResourceCreatePortStatus portStatus, ResourceCreateStatus expected)
    {
        var request = new VolumeCreateRequest("data");
        var port = new FakePort(Inventory()) { CreateStatus = portStatus };

        var result = await new VolumeMutationService(port).CreateAsync(
            VolumeMutationPlanner.PlanCreate(Inventory(), request, capable),
            new(session, request), capable, CancellationToken.None);

        Assert.Equal(expected, result.Status);
        Assert.Equal(1, port.Events.Count(value => value.StartsWith("create:", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task ATimeoutAndALostProcessAreUnknownAndNeverRunTwice()
    {
        var request = new VolumeCreateRequest("data");
        var plan = VolumeMutationPlanner.PlanCreate(Inventory(), request, capable);
        foreach (Exception error in new Exception[] { new TimeoutException("private"), new IOException("private") })
        {
            var port = new FakePort(Inventory()) { CreateError = error };

            var result = await new VolumeMutationService(port).CreateAsync(
                plan, new(session, request), capable, CancellationToken.None);

            Assert.Equal(ResourceCreateStatus.Unknown, result.Status);
            Assert.DoesNotContain("private", result.Message, StringComparison.Ordinal);
            Assert.Equal(["read", "create:data"], port.Events);
        }
    }

    [Fact]
    public async Task CancellationBeforeTheCommandChangesNothingAndAfterItStaysUnknown()
    {
        var request = new VolumeCreateRequest("data");
        var plan = VolumeMutationPlanner.PlanCreate(Inventory(), request, capable);
        using var before = new CancellationTokenSource();
        before.Cancel();
        var idle = new FakePort(Inventory());

        var notAttempted = await new VolumeMutationService(idle).CreateAsync(
            plan, new(session, request), capable, before.Token);

        Assert.Equal(ResourceCreateStatus.NotAttempted, notAttempted.Status);
        Assert.True(notAttempted.WasCanceled);
        Assert.Empty(idle.Events);

        using var during = new CancellationTokenSource();
        var running = new FakePort(Inventory())
        {
            OnCreate = () => during.Cancel(),
            CreateError = new OperationCanceledException()
        };
        var unknown = await new VolumeMutationService(running).CreateAsync(
            plan, new(session, request), capable, during.Token);

        Assert.Equal(ResourceCreateStatus.Unknown, unknown.Status);
        Assert.True(unknown.WasCanceled);
    }

    [Theory]
    [InlineData(0, "data\n", "", ResourceCreatePortStatus.Succeeded)]
    [InlineData(0, "data\r\n", "", ResourceCreatePortStatus.Succeeded)]
    [InlineData(0, "data\n", "wsl: a warning\n", ResourceCreatePortStatus.Succeeded)]
    [InlineData(0, "", "", ResourceCreatePortStatus.Unknown)]
    [InlineData(0, "other\n", "", ResourceCreatePortStatus.Unknown)]
    [InlineData(0, "data\ndata\n", "", ResourceCreatePortStatus.Unknown)]
    [InlineData(1, "", "Error code: ERROR_ALREADY_EXISTS", ResourceCreatePortStatus.AlreadyExists)]
    [InlineData(1, "", "Error code: ERROR_ALREADY_EXISTS\n", ResourceCreatePortStatus.AlreadyExists)]
    [InlineData(1, "", "Error code: ERROR_ALREADY_EXISTS_LATER", ResourceCreatePortStatus.Failed)]
    [InlineData(1, "", "The name ERROR_ALREADY_EXISTS is not valid.\nError code: E_INVALIDARG", ResourceCreatePortStatus.Failed)]
    [InlineData(1, "", "Error code: E_INVALIDARG", ResourceCreatePortStatus.Failed)]
    [InlineData(1, "", "", ResourceCreatePortStatus.Failed)]
    [InlineData(1, "data\n", "", ResourceCreatePortStatus.Failed)]
    public async Task ClientTrustsOnlyAnExactEchoOfTheName(
        int exitCode, string output, string error, ResourceCreatePortStatus expected)
    {
        var runner = new FakeRunner(new CommandResult(exitCode, output, error));

        var status = await new WslcClient(runner).CreateVolumeAsync(
            session, new("data", VolumeType.Vhd, 2), capable, CancellationToken.None);

        Assert.Equal(expected, status);
        Assert.Equal([["--session", "Dev & Test", "volume", "create", "--driver", "vhd", "--opt",
            "SizeBytes=2147483648", "data"]], runner.Arguments);
    }

    // "already exists" is read only from the code line that WSLc prints after its message and before its hint: the
    // label of the line is localized ("Fehlercode:" in German, "Code d’erreur :" in French, "エラー コード:" in
    // Japanese) and the code is a bare name that no language changes. The message can repeat a name that is the code
    // itself, and it comes first, so the last line with the shape of the code line is the code.
    private const string hint =
        "If this error was unexpected, please consider searching for existing issues or filing a new issue at https://github.com/microsoft/WSL/issues";

    [Theory]
    [InlineData("A volume with this name already exists.\r\nError code: ERROR_ALREADY_EXISTS\r\n" + hint,
        ResourceCreatePortStatus.AlreadyExists)]
    [InlineData("Fehlercode: ERROR_ALREADY_EXISTS\n" + hint, ResourceCreatePortStatus.AlreadyExists)]
    [InlineData("Code d’erreur : ERROR_ALREADY_EXISTS\n" + hint, ResourceCreatePortStatus.AlreadyExists)]
    [InlineData("エラー コード: ERROR_ALREADY_EXISTS\n" + hint, ResourceCreatePortStatus.AlreadyExists)]
    [InlineData("Cannot create a file when that file already exists. Name: data\r\nError code: ERROR_ALREADY_EXISTS\r\n" + hint,
        ResourceCreatePortStatus.AlreadyExists)]
    [InlineData("The name ERROR_ALREADY_EXISTS is not valid.\r\nError code: E_INVALIDARG\r\n" + hint,
        ResourceCreatePortStatus.Failed)]
    [InlineData("Volume name: ERROR_ALREADY_EXISTS\r\nError code: E_INVALIDARG\r\n" + hint,
        ResourceCreatePortStatus.Failed)]
    [InlineData("Invalid value: x/ERROR_ALREADY_EXISTS\r\nError code: E_INVALIDARG\r\n" + hint,
        ResourceCreatePortStatus.Failed)]
    [InlineData("Invalid value: x/ERROR_ALREADY_EXISTS\r\n", ResourceCreatePortStatus.Failed)]
    [InlineData("A volume named ERROR_ALREADY_EXISTS could not be created.", ResourceCreatePortStatus.Failed)]
    public void TheAlreadyExistsCodeIsReadOnlyFromTheLineThatWslcPrintsItOn(
        string error, ResourceCreatePortStatus expected) =>
        Assert.Equal(expected, ResourceCreateOutcome.Classify(new CommandResult(1, "", error), "data"));

    [Fact]
    public async Task ClientDoesNotRunTheCommandAgainAfterATimeout()
    {
        var runner = new FakeRunner(new TimeoutException("WSLc did not finish within 60 seconds."));

        await Assert.ThrowsAsync<TimeoutException>(() => new WslcClient(runner).CreateVolumeAsync(
            session, new("data"), capable, CancellationToken.None));

        Assert.Single(runner.Arguments);
    }

    private static VolumeInventory Inventory(params string[] names) =>
        new(session, names.Select(name => new VolumeInventoryItem(new VolumeSummary
        {
            Availability = "", Driver = "guest", Group = "", Labels = "", Links = "", Mountpoint = "",
            Name = name, Scope = "local", Size = "", Status = ""
        }, 0)).ToArray(), DateTimeOffset.UtcNow, null);

    private sealed class FakePort(params VolumeInventory[] inventories) : IVolumeMutationPort
    {
        private readonly Queue<VolumeInventory> reads = new(inventories);
        public List<string> Events { get; } = [];
        public List<VolumeCreateRequest> Created { get; } = [];
        public List<RuntimeSession> Sessions { get; } = [];
        public List<RuntimeCapabilityContext> Contexts { get; } = [];
        public ResourceCreatePortStatus CreateStatus { get; init; } = ResourceCreatePortStatus.Succeeded;
        public Exception? CreateError { get; init; }
        public Exception? ReadError { get; init; }
        public Action? OnCreate { get; init; }

        public Task<VolumeInventory> ReadVolumeInventoryAsync(
            RuntimeSession target, RuntimeCapabilityContext context, CancellationToken cancellationToken)
        {
            Events.Add("read");
            Contexts.Add(context);
            return ReadError is { } error
                ? Task.FromException<VolumeInventory>(error)
                : Task.FromResult(reads.Dequeue());
        }

        public Task<bool> RemoveVolumeAsync(
            RuntimeSession target, string exactVolumeName, RuntimeCapabilityContext context,
            CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Creating a volume must never remove one.");

        public Task<ResourceCreatePortStatus> CreateVolumeAsync(
            RuntimeSession target, VolumeCreateRequest request, RuntimeCapabilityContext context,
            CancellationToken cancellationToken)
        {
            Events.Add("create:" + request.Name);
            Created.Add(request);
            Sessions.Add(target);
            Contexts.Add(context);
            OnCreate?.Invoke();
            return CreateError is { } error
                ? Task.FromException<ResourceCreatePortStatus>(error)
                : Task.FromResult(CreateStatus);
        }
    }

    private sealed class FakeRunner : ICommandRunner
    {
        private readonly CommandResult? result;
        private readonly Exception? error;

        public FakeRunner(CommandResult result) => this.result = result;
        public FakeRunner(Exception error) => this.error = error;

        public List<IReadOnlyList<string>> Arguments { get; } = [];

        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            Arguments.Add(arguments.ToArray());
            return error is not null ? Task.FromException<CommandResult>(error) : Task.FromResult(result!);
        }
    }
}

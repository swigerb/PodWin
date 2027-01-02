using System.Collections.Immutable;
using System.Runtime.Versioning;
using PodWin.Core;

namespace PodWin.Core.Tests;

// The command line route, with a fake command line and the real private folder for environment files under the temp directory.
// The fake reads the file while the command "runs", the way WSLc does, and every test proves that the file is gone afterwards.
[SupportedOSPlatform("windows")]
public sealed class CliOrdinaryRunNativeSessionTests : IDisposable
{
    private const string secret = "pw-marker-2b8c4f61-never-print";
    private const string containerId = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private const string imageName = "synthetic/run:latest";
    private static readonly string digest = new('a', 64);
    private static readonly RuntimeSession target = new(7, "owned");
    private static readonly RuntimeCapabilityContext wslc310 = new(
        "3.1.0", "3.1.0", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);
    private readonly string root = Path.Combine(Path.GetTempPath(), "podwin-cli-run-" + Guid.NewGuid().ToString("N"));
    private string Folder => Path.Combine(root, "run-files");

    public void Dispose()
    {
        if (Directory.Exists(root))
            Directory.Delete(root, recursive: true);
    }

    [Fact]
    public void EveryFieldGoesToTheCommandLineAndNoValueDoes()
    {
        var runner = new FakeRunner();

        var container = Session(runner).Create(Spec(
        [
            new("POSTGRES_USER", new("app"), false),
            new("POSTGRES_PASSWORD", new(secret), true)
        ]));

        var arguments = Assert.Single(runner.Calls);
        var envFile = arguments[arguments.ToList().IndexOf("--env-file") + 1];
        Assert.Equal(
            [
                "--session", "owned", "container", "create",
                "--name", "run-337",
                "--publish", "127.0.0.1:8080:80/tcp",
                "--publish", "127.0.0.1:5432:5432/tcp",
                "--env-file", envFile,
                "--mount", @"type=bind,source=C:\Projects\app,target=/srv/app,readonly=true",
                "--mount", "type=volume,source=pgdata,target=/var/lib/postgresql/data,readonly=false",
                "--workdir", "/srv",
                "--pull", "never",
                "--restart", "always",
                imageName, "sh", "-c", "echo ok"
            ],
            arguments);
        Assert.Equal(Folder, Path.GetDirectoryName(envFile));
        Assert.DoesNotContain(arguments, argument => argument.Contains(secret, StringComparison.Ordinal));
        Assert.Equal(containerId, container.Id);
        Assert.Equal("POSTGRES_USER=app\nPOSTGRES_PASSWORD=" + secret + "\n", runner.EnvironmentFileAtRun);
        AssertNoFileLeft();
    }

    [Fact]
    public void ARunWithoutEnvironmentValuesHasNoFileAndNoFlagForIt()
    {
        var runner = new FakeRunner();

        Session(runner).Create(Spec([]));

        Assert.DoesNotContain("--env-file", Assert.Single(runner.Calls));
        Assert.False(Directory.Exists(Folder));
    }

    [Fact]
    public void TheCommandLineRouteSendsTheSameNormalizedMountTargetAsTheReview()
    {
        var runner = new FakeRunner();
        var spec = Spec([]) with
        {
            Mounts = [new(OrdinaryRunMountKind.Volume, "pgdata", "/data/", false)]
        };
        var validation = OrdinaryContainerRunPolicy.Validate(new ContainerRunConfiguration
        {
            Image = imageName, Name = spec.Name, RestartPolicy = "always",
            Mounts = [new() { Kind = ContainerMountKind.NamedVolume, Source = "pgdata", Target = "/data/" }]
        }, new ImageSummary("sha256:" + digest, "synthetic/run", "latest", "1"), target, wslc310,
            new OrdinaryRunHostFacts { Volumes = new(["pgdata"]) });
        Assert.Empty(validation.Errors);
        var plan = validation.Plan!;
        var review = PodWin.Presentation.ContainerRunConsentText.Review(LocalizationTests.English, plan);

        Session(runner).Create(spec);

        Assert.Equal("Volume “pgdata” → /data (read-write)",
            review.Fields.Single(field => field.Label == "Folders and volumes").Value);
        Assert.Contains("type=volume,source=pgdata,target=/data,readonly=false", Assert.Single(runner.Calls));
    }

    [Fact]
    public void ARunWithoutAWorkingDirectoryOrMountsSendsNeitherFlag()
    {
        var runner = new FakeRunner();

        Session(runner).Create(new OrdinaryNativeCreateSpec(
            imageName, "run-337", ImmutableArray<string>.Empty, ImmutableArray<OrdinaryRunPort>.Empty)
        {
            Route = OrdinaryRunRoute.Cli,
            Restart = OrdinaryRestartPolicy.UnlessStopped
        });

        Assert.Equal(
            [
                "--session", "owned", "container", "create", "--name", "run-337",
                "--pull", "never", "--restart", "unless-stopped", imageName
            ],
            Assert.Single(runner.Calls));
    }

    [Theory]
    [InlineData(OrdinaryRestartPolicy.OnFailure, "on-failure")]
    [InlineData(OrdinaryRestartPolicy.Always, "always")]
    [InlineData(OrdinaryRestartPolicy.UnlessStopped, "unless-stopped")]
    public void EveryRestartPolicyIsSentByItsWslcName(OrdinaryRestartPolicy policy, string name)
    {
        var runner = new FakeRunner();

        Session(runner).Create(Spec([], policy));

        var arguments = Assert.Single(runner.Calls);
        Assert.Equal(name, arguments[arguments.ToList().IndexOf("--restart") + 1]);
    }

    [Fact]
    public void TheFileIsDeletedAfterSuccess()
    {
        var runner = new FakeRunner();

        using (Session(runner).Create(Spec()))
            AssertNoFileLeft();

        Assert.NotNull(runner.EnvironmentFileAtRun);
    }

    [Fact]
    public void TheFileIsDeletedAfterAFailedCommandAndItsTextIsNeverKept()
    {
        var runner = new FakeRunner
        {
            Answer = _ => new CommandResult(1, "stdout " + secret, "invalid line " + secret + "\nError code: WSLC_E_UNKNOWN_THING")
        };

        var error = Assert.Throws<OrdinaryRunNativeException>(() => Session(runner).Create(Spec()));

        Assert.Equal(OrdinaryContainerRunFailure.Unclassified, error.Failure);
        Assert.Equal(OrdinaryRunFailureCodes.NoCode, error.HResult);
        Assert.DoesNotContain(secret, error.ToString(), StringComparison.Ordinal);
        AssertNoFileLeft();
    }

    // WSLc translates the label of the line and never the name of the code.
    [Theory]
    [InlineData("Error code: ERROR_ALREADY_EXISTS", OrdinaryContainerRunFailure.NameConflict, 0x800700B7L)]
    [InlineData("Fehlercode: ERROR_ALREADY_EXISTS", OrdinaryContainerRunFailure.NameConflict, 0x800700B7L)]
    [InlineData("Error code: WSLC_E_IMAGE_NOT_FOUND", OrdinaryContainerRunFailure.ImageMissing, 0x80040601L)]
    [InlineData("Error code: E_ACCESSDENIED", OrdinaryContainerRunFailure.Unclassified, 0x80070005L)]
    [InlineData("ERROR_ALREADY_EXISTS " + secret, OrdinaryContainerRunFailure.Unclassified, 0L)]
    [InlineData("Error code: 0x8004060b", OrdinaryContainerRunFailure.Unclassified, 0x8004060BL)]
    [InlineData("Error code: RPC_E_DISCONNECTED", OrdinaryContainerRunFailure.SessionLost, 0x80010108L)]
    public void AFailedCreateIsNamedOnlyFromTheCodeLineAndKeepsNoValue(string line, OrdinaryContainerRunFailure failure, long hresult)
    {
        var runner = new FakeRunner { Answer = _ => new CommandResult(1, secret, "message " + secret + "\r\n" + line + "\r\nhint") };

        var error = Assert.Throws<OrdinaryRunNativeException>(() => Session(runner).Create(Spec()));

        Assert.Equal(failure, error.Failure);
        Assert.Equal(unchecked((int)hresult), error.HResult);
        Assert.DoesNotContain(secret, error.ToString(), StringComparison.Ordinal);
        AssertNoFileLeft();
    }

    [Fact]
    public void AContainersPolicyErrorCodeBecomesTheSdkCodeThatTheResultDialogKnows()
    {
        var runner = new FakeRunner { Answer = _ => new CommandResult(1, "", "Error code: WSLC_E_CONTAINER_DISABLED") };

        var error = Assert.Throws<OrdinaryRunNativeException>(() => Session(runner).Create(Spec()));

        Assert.Equal(WslcSdkFailure.ContainersBlockedByPolicy, WslcSdkFailures.Classify(error.HResult));
        AssertNoFileLeft();
    }

    [Theory]
    [InlineData("timeout")]
    [InlineData("cancel")]
    [InlineData("io")]
    public void TheFileIsDeletedWhenTheCommandThrows(string kind)
    {
        var runner = new FakeRunner
        {
            Answer = _ => throw (kind switch
            {
                "timeout" => new TimeoutException("WSLc did not finish. " + secret),
                "cancel" => new OperationCanceledException("canceled " + secret),
                _ => new IOException("io " + secret)
            })
        };

        var error = Assert.ThrowsAny<Exception>(() => Session(runner).Create(Spec()));

        Assert.IsNotType<OrdinaryRunNativeException>(error);
        AssertNoFileLeft();
    }

    [Fact]
    public void ACommandThatSucceedsWithoutAContainerIdIsNotAFailedCreateAndTheFileIsGone()
    {
        var runner = new FakeRunner { Answer = _ => new CommandResult(0, "created something\n", "") };

        Assert.Throws<InvalidDataException>(() => Session(runner).Create(Spec()));

        AssertNoFileLeft();
    }

    [Theory]
    [InlineData(containerId + "\n")]
    [InlineData(containerId)]
    [InlineData("a warning\n" + containerId + "\r\n")]
    public void TheContainerIdIsTheLastLineOfTheOutput(string output)
    {
        var runner = new FakeRunner { Answer = _ => new CommandResult(0, output, "") };

        Assert.Equal(containerId, Session(runner).Create(Spec()).Id);
    }

    [Theory]
    [InlineData("")]
    [InlineData("short")]
    [InlineData("0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF")]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdeg")]
    public void AnOutputThatIsNotAContainerIdIsRefused(string output)
    {
        var runner = new FakeRunner { Answer = _ => new CommandResult(0, output, "") };

        Assert.Throws<InvalidDataException>(() => Session(runner).Create(Spec()));
    }

    [Fact]
    public void WhenThePrivateFileCanNotBeMadeNothingRunsAndTheFailureSaysSo()
    {
        var runner = new FakeRunner();
        Directory.CreateDirectory(Folder);

        var error = Assert.Throws<OrdinaryRunNativeException>(() => Session(runner).Create(Spec()));

        Assert.Equal(OrdinaryContainerRunFailure.PrivateFileUnavailable, error.Failure);
        Assert.Empty(runner.Calls);
        Assert.DoesNotContain(secret, error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void ACommandLineThatTheBuilderRefusesNeverRunsAndLeavesNoFile()
    {
        var runner = new FakeRunner();

        Assert.Throws<OrdinaryRunNativeException>(() => Session(runner).Create(Spec() with { Name = "-bad name" }));

        Assert.Empty(runner.Calls);
        AssertNoFileLeft();
    }

    [Fact]
    public void TheContainerIsOpenedOnlyToStartItAndThenWatchedThroughTheOpenedHandle()
    {
        var opened = new List<string>();
        var native = new FakeContainer();
        using var container = Session(new FakeRunner(), open: id => { opened.Add(id); return native; }).Create(Spec());

        Assert.Empty(opened);
        Assert.Throws<InvalidOperationException>(container.Observe);

        container.Start();
        var observation = container.Observe();

        Assert.Equal([containerId], opened);
        Assert.Equal(1, native.StartCalls);
        Assert.Equal(OrdinaryNativeState.Running, observation.State);
    }

    [Fact]
    public void AContainerThatCanNotBeOpenedFailsAtStartSoTheRunReportsThatItWasCreated()
    {
        var session = Session(
            new FakeRunner(),
            open: _ => throw new OrdinaryRunNativeException(OrdinaryContainerRunFailure.Unclassified, -2147467259));

        using var container = session.Create(Spec());

        Assert.Equal(containerId, container.Id);
        Assert.Throws<OrdinaryRunNativeException>(container.Start);
    }

    [Fact]
    public void DisposingTheContainerDisposesTheOpenedHandleOnce()
    {
        var native = new FakeContainer();
        var container = Session(new FakeRunner(), open: _ => native).Create(Spec());

        container.Start();
        container.Dispose();

        Assert.Equal(1, native.DisposeCalls);
    }

    [Fact]
    public void OnlyARunThatNeedsTheCommandLineIsCarried()
    {
        var session = Session(new FakeRunner());

        Assert.Throws<InvalidOperationException>(() => session.Create(Spec() with { Route = OrdinaryRunRoute.Sdk }));
        Assert.Throws<InvalidOperationException>(() => session.Create(Spec() with { Restart = OrdinaryRestartPolicy.No }));
    }

    [Theory]
    [InlineData("3.1.0", "3.1.0", true)]
    [InlineData("3.1.1", "3.2.0", true)]
    [InlineData("3.0.5", "3.1.0", false)]
    [InlineData("3.1.0", "3.0.5", false)]
    [InlineData(null, "3.1.0", false)]
    [InlineData("3.1.0", null, false)]
    public void TheRouteIsAvailableOnlyWhenTheClientAndTheRuntimeAreAtLeastWslc310(string? client, string? runtime, bool expected)
    {
        var session = Session(new FakeRunner(), readContext: () => wslc310 with { ClientVersion = client, InstalledRuntimeVersion = runtime });

        Assert.Equal(expected, session.IsCapabilityAvailable());
    }

    [Fact]
    public void TheRouteIsUnavailableWhenTheSdkSessionIsOrTheVersionsCanNotBeRead()
    {
        Assert.False(Session(new FakeRunner(), sdkCapability: false).IsCapabilityAvailable());
        Assert.False(Session(new FakeRunner(), readContext: () => throw new IOException("no wslc.exe")).IsCapabilityAvailable());
    }

    [Fact]
    public void TheImageListComesFromTheSdkSession()
    {
        var images = new[] { new OrdinaryNativeImage(imageName, digest) };

        Assert.Equal(images, Session(new FakeRunner(), images: images).ListImages());
    }

    [Fact]
    public async Task TheExecutorStartsAndWatchesACommandLineRunThroughTheOpenedContainerAndReportsAFailedCommand()
    {
        var runner = new FakeRunner();
        var plan = new OrdinaryContainerRunPlan(
            target, imageName, "sha256:" + digest, "run-337", [secret],
            ImmutableArray<OrdinaryRunPort>.Empty, OrdinaryRunRoute.Cli, restart: OrdinaryRestartPolicy.Always);
        var native = new FakeContainer { Observation = new(OrdinaryNativeState.Exited, 3) };
        var images = new[] { new OrdinaryNativeImage(imageName, digest) };

        var started = await OrdinaryContainerRunExecutor.RunAsync(
            plan, OrdinaryRunQualification.Qualified,
            () => Session(runner, open: _ => native, images: images),
            TimeProvider.System, CancellationToken.None);
        runner.Answer = _ => new CommandResult(1, "", "boom " + secret);
        var failed = await OrdinaryContainerRunExecutor.RunAsync(
            plan, OrdinaryRunQualification.Qualified,
            () => Session(runner, images: images),
            TimeProvider.System, CancellationToken.None);

        Assert.Equal(OrdinaryContainerRunOutcome.ExitedQuickly, started.Outcome);
        Assert.Equal(containerId, started.ContainerId);
        Assert.Equal(3, started.ExitCode);
        Assert.Equal(1, native.StartCalls);
        Assert.Equal(OrdinaryContainerRunOutcome.CreateFailed, failed.Outcome);
        Assert.Equal(OrdinaryContainerRunFailure.Unclassified, failed.Failure);
        Assert.DoesNotContain(secret, failed.ToString(), StringComparison.Ordinal);
        Assert.Equal("boom [argument]", failed.WslcMessage);
    }

    [Theory]
    [InlineData("the network web is missing\r\nError code: E_FAIL", "the network web is missing Error code: E_FAIL")]
    [InlineData(" \r\n", null)]
    [InlineData("", null)]
    public async Task OnlyTheWordsOfWslcAreShownAsItsWords(string output, string? said)
    {
        var runner = new FakeRunner { Answer = _ => new CommandResult(1, "", output) };
        var plan = new OrdinaryContainerRunPlan(
            target, imageName, "sha256:" + digest, "run-337", [],
            ImmutableArray<OrdinaryRunPort>.Empty, OrdinaryRunRoute.Cli, restart: OrdinaryRestartPolicy.Always);

        var failed = await OrdinaryContainerRunExecutor.RunAsync(
            plan, OrdinaryRunQualification.Qualified,
            () => Session(runner, images: [new OrdinaryNativeImage(imageName, digest)]),
            TimeProvider.System, CancellationToken.None);

        Assert.Equal(OrdinaryContainerRunOutcome.CreateFailed, failed.Outcome);
        Assert.Equal(said, failed.WslcMessage);
    }

    private void AssertNoFileLeft() =>
        Assert.Empty(Directory.Exists(Folder) ? Directory.GetFileSystemEntries(Folder) : []);

    private static OrdinaryNativeCreateSpec Spec(
        OrdinaryRunEnvironmentValue[]? environment = null,
        OrdinaryRestartPolicy restart = OrdinaryRestartPolicy.Always) =>
        new(imageName, "run-337", ImmutableArray.Create("sh", "-c", "echo ok"),
            [new("127.0.0.1", 8080, 80), new("127.0.0.1", 5432, 5432)])
        {
            Route = OrdinaryRunRoute.Cli,
            Restart = restart,
            WorkingDirectory = "/srv",
            Environment = [.. environment ?? [new("A", new(secret), true)]],
            Mounts =
            [
                new(OrdinaryRunMountKind.WindowsFolder, @"C:\Projects\app", "/srv/app", true),
                new(OrdinaryRunMountKind.Volume, "pgdata", "/var/lib/postgresql/data", false)
            ]
        };

    // Like the executor, it asks about the capability first, so the context is read before anything is created.
    private CliOrdinaryRunNativeSession Session(
        FakeRunner runner,
        Func<string, IOrdinaryRunNativeContainer>? open = null,
        bool sdkCapability = true,
        Func<RuntimeCapabilityContext>? readContext = null,
        OrdinaryNativeImage[]? images = null)
    {
        var session = new CliOrdinaryRunNativeSession(
            new FakeSdk { Capability = sdkCapability, Images = images ?? [] },
            open ?? (_ => new FakeContainer()),
            runner,
            new PrivateRunEnvironmentFiles(Folder),
            target,
            readContext ?? (() => wslc310));
        _ = session.IsCapabilityAvailable();
        return session;
    }

    private sealed class FakeSdk : IOrdinaryRunNativeSession
    {
        public bool Capability { get; init; } = true;
        public IReadOnlyList<OrdinaryNativeImage> Images { get; init; } = [];

        public bool IsCapabilityAvailable() => Capability;

        public IReadOnlyList<OrdinaryNativeImage> ListImages() => Images;

        public IOrdinaryRunNativeContainer Create(OrdinaryNativeCreateSpec spec) =>
            throw new InvalidOperationException("The command line route must never create through the SDK.");
    }

    private sealed class FakeContainer : IOrdinaryRunNativeContainer
    {
        public string Id => containerId;
        public int StartCalls { get; private set; }
        public int DisposeCalls { get; private set; }
        public OrdinaryNativeObservation Observation { get; init; } = new(OrdinaryNativeState.Running, null);

        public void Start() => StartCalls++;

        public OrdinaryNativeObservation Observe() => Observation;

        public void Dispose() => DisposeCalls++;
    }

    private sealed class FakeRunner : ICommandRunner
    {
        public List<IReadOnlyList<string>> Calls { get; } = [];
        public Func<IReadOnlyList<string>, CommandResult>? Answer { get; set; }
        public string? EnvironmentFileAtRun { get; private set; }

        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            Calls.Add(arguments);
            var index = arguments.ToList().IndexOf("--env-file");
            if (index >= 0)
                EnvironmentFileAtRun = File.ReadAllText(arguments[index + 1]);
            return Task.FromResult(Answer?.Invoke(arguments) ?? new CommandResult(0, containerId + "\n", ""));
        }
    }
}

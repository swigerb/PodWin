using System.Collections.Immutable;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Text.RegularExpressions;
using PodWin.App;
using PodWin.Core;

namespace PodWin.Core.Tests;

// A known marker goes into a hidden environment value. It may reach the request to WSLc and nothing else: not a review, a
// command line, a log, an exception, a diagnostic, a preset or a display text. Each test searches every surface that exists
// at this layer, on the success path and on the failure paths.
[SupportedOSPlatform("windows")]
public sealed class RunSecretTests : IDisposable
{
    private const string marker = "pw-marker-7c2e91d4-never-print";
    private const string imageId = "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string containerId = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private static readonly RuntimeSession target = new(7, "owned");
    private static readonly RuntimeCapabilityContext capabilities = new(
        "3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);
    private static readonly RuntimeCapabilityContext wslc310 = capabilities with { ClientVersion = "3.1.0", InstalledRuntimeVersion = "3.1.0" };
    private static readonly ImageSummary image = new(imageId, "synthetic/run", "latest", "1");
    private readonly string root = Path.Combine(Path.GetTempPath(), "podwin-secret-" + Guid.NewGuid().ToString("N"));

    // The only files that may call RunSecretText.Reveal. A new caller needs a reason, and a line here.
    // The consent text reveals only a value that the person left visible. The form rows put a value from a preset or a starter
    // back into the box that it came from.
    private static readonly string[] revealCallers =
    [
        @"src\PodWin.App\SdkOrdinaryContainerSettings.cs",
        @"src\PodWin.Core\RunEnvironmentFiles.cs",
        // It takes the values out of the error text of WSLc.
        @"src\PodWin.Core\WslcErrorText.cs",
        @"src\PodWin.Presentation\ContainerRunConsentText.cs",
        @"src\PodWin.Presentation\RunFormRows.cs",
        @"src\PodWin.Presentation\RunPresetStore.cs"
    ];

    public void Dispose()
    {
        if (Directory.Exists(root))
            Directory.Delete(root, recursive: true);
    }

    [Fact]
    public void TheMarkerReachesTheSdkRequestAndNoOtherText()
    {
        var validation = Validate(Configuration());
        var plan = Assert.IsType<OrdinaryContainerRunPlan>(validation.Plan);
        var spec = new OrdinaryNativeCreateSpec(plan.ImageReference, plan.Name, plan.Command, plan.Ports)
        {
            WorkingDirectory = plan.WorkingDirectory,
            Environment = plan.Environment
        };

        var request = SdkOrdinaryContainerSettings.Build(spec).InitProcess!.EnvironmentVariables;
        Assert.Equal(marker, request["DB_PASSWORD"]);
        Assert.Equal(marker + "-visible", request["MODE"]);

        foreach (var (name, text) in Surfaces(validation, plan, spec))
            Assert.False(text.Contains(marker, StringComparison.Ordinal), $"{name} shows the marker.");
    }

    [Fact]
    public void NoFailureTextEchoesAValueOrAMistypedName()
    {
        var configurations = new[]
        {
            Configuration(variables: [Variable("1" + marker, marker, hidden: true)]),
            Configuration(variables: [Variable("DB_PASSWORD", marker + "\0", hidden: true)]),
            Configuration(variables: [Variable(marker + " bad", "", required: true, hidden: true)]),
            Configuration(variables: [Variable("DB_PASSWORD", marker, hidden: true), Variable("DB_PASSWORD", marker)]),
            Configuration(variables: [Variable("DB_PASSWORD", marker, hidden: true, license: "Contoso EULA")]),
            Configuration(variables: [Variable("DB_PASSWORD", new string('x', RunInputRules.MaximumEnvironmentValueLength + 1) + marker)]),
            Configuration(variables: [Variable("", marker)]),
            Configuration(name: "-" + marker, variables: [Variable("DB_PASSWORD", marker, hidden: true)])
        };

        foreach (var configuration in configurations)
        {
            var validation = Validate(configuration);
            Assert.Null(validation.Plan);
            Assert.NotEmpty(validation.Errors);
            foreach (var (name, text) in Surfaces(validation, null, null))
                Assert.False(text.Contains(marker, StringComparison.Ordinal), $"{name} shows the marker.");
        }
    }

    [Theory]
    [InlineData("list")]
    [InlineData("create")]
    [InlineData("start")]
    [InlineData("observe")]
    public async Task AnExceptionThatCarriesTheMarkerNeverReachesTheResult(string stage)
    {
        var validation = Validate(Configuration());
        var plan = Assert.IsType<OrdinaryContainerRunPlan>(validation.Plan);
        var session = new ThrowingSession(stage);

        var result = await OrdinaryContainerRunExecutor.RunAsync(
            plan, OrdinaryRunQualification.Qualified, () => session, TimeProvider.System, CancellationToken.None);

        Assert.True(session.Thrown, "The fake did not throw, so the test proves nothing.");
        Assert.NotEqual(OrdinaryContainerRunOutcome.Running, result.Outcome);
        Assert.DoesNotContain(marker, result.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(marker, JsonSerializer.Serialize(result), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ok")]
    [InlineData("exit")]
    [InlineData("timeout")]
    [InlineData("cancel")]
    [InlineData("io")]
    [InlineData("noid")]
    public async Task OnTheCommandLineRouteTheMarkerIsOnlyInThePrivateFileAndTheFileIsGoneInEveryOutcome(string kind)
    {
        var validation = Validate(Configuration(restartPolicy: "always"), wslc310);
        var plan = Assert.IsType<OrdinaryContainerRunPlan>(validation.Plan);
        Assert.Equal(OrdinaryRunRoute.Cli, plan.Route);
        var runner = new MarkerRunner(kind);

        var result = await OrdinaryContainerRunExecutor.RunAsync(
            plan, OrdinaryRunQualification.Qualified,
            () => new CliOrdinaryRunNativeSession(
                new Sdk(), _ => new Container(), runner, new PrivateRunEnvironmentFiles(Path.Combine(root, "run-files")),
                target, () => wslc310),
            TimeProvider.System, CancellationToken.None);

        Assert.True(runner.Ran);
        Assert.Contains(marker, runner.FileAtRun, StringComparison.Ordinal);
        Assert.DoesNotContain(marker, string.Join('\n', runner.Arguments), StringComparison.Ordinal);
        Assert.DoesNotContain(marker, result.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(marker, JsonSerializer.Serialize(result), StringComparison.Ordinal);
        foreach (var (name, text) in Surfaces(validation, plan, null))
            Assert.False(text.Contains(marker, StringComparison.Ordinal), $"{name} shows the marker.");
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(root, "run-files")));
    }

    [Fact]
    public void ASecretTextNeverShowsItsValueInAnyFormat()
    {
        var secret = new RunSecretText(marker);

        Assert.Equal("(hidden)", secret.ToString());
        Assert.Equal("(hidden)", $"{secret}");
        Assert.Equal("(hidden)", string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0}", secret));
        Assert.Equal(marker.Length, secret.GetHashCode());
        Assert.DoesNotContain(marker, JsonSerializer.Serialize(secret), StringComparison.Ordinal);
        Assert.Equal("(hidden)", new RunSecretText("").ToString());
    }

    [Fact]
    public void OnlyTheListedFilesCallReveal()
    {
        var root = SourceTree.Root();
        var callers = Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains(@"\obj\", StringComparison.Ordinal) && !path.Contains(@"\bin\", StringComparison.Ordinal))
            .Where(path => Regex.IsMatch(SourceTree.StripCommentsAndLiterals(File.ReadAllText(path)), @"\.\s*Reveal\s*\("))
            .Select(path => Path.GetRelativePath(root, path))
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(revealCallers.Order(StringComparer.Ordinal), callers);
    }

    private static IEnumerable<(string Name, string Text)> Surfaces(
        OrdinaryContainerRunValidation validation, OrdinaryContainerRunPlan? plan, OrdinaryNativeCreateSpec? spec)
    {
        yield return ("validation", validation.ToString());
        yield return ("preview", validation.Preview.ToString()!);
        yield return ("preview arguments", string.Join('\n', validation.Preview.CliArguments ?? []));
        foreach (var error in validation.Errors)
        {
            yield return ("error", error.ToString());
            yield return ("error message", error.Message + error.Field + error.Subject);
        }
        if (plan is not null)
        {
            yield return ("plan", plan.ToString()!);
            yield return ("plan json", JsonSerializer.Serialize(plan));
            foreach (var variable in plan.Environment)
            {
                yield return ("plan value", variable.ToString());
                yield return ("plan value json", JsonSerializer.Serialize(variable));
            }
        }
        if (spec is not null)
        {
            yield return ("spec", spec.ToString());
            yield return ("spec json", JsonSerializer.Serialize(spec));
        }
    }

    private static ContainerRunConfiguration Configuration(
        string name = "run-337", ContainerEnvironmentVariable[]? variables = null, string? restartPolicy = null) =>
        new()
        {
            Image = "synthetic/run:latest",
            Name = name,
            Command = ["sh", "-c", "echo ok"],
            Ports = [new() { HostAddress = "127.0.0.1", HostPort = 8080, ContainerPort = 80 }],
            WorkingDirectory = "/srv",
            RestartPolicy = restartPolicy,
            Environment = variables ??
            [
                Variable("DB_PASSWORD", marker, hidden: true),
                Variable("MODE", marker + "-visible")
            ]
        };

    private static ContainerEnvironmentVariable Variable(
        string name, string value, bool hidden = false, bool required = false, string? license = null) =>
        new() { Name = name, Value = value, Hidden = hidden, Required = required, License = license };

    private static OrdinaryContainerRunValidation Validate(
        ContainerRunConfiguration configuration, RuntimeCapabilityContext? context = null) =>
        OrdinaryContainerRunPolicy.Validate(configuration, image, target, context ?? capabilities);

    private sealed class Sdk : IOrdinaryRunNativeSession
    {
        public bool IsCapabilityAvailable() => true;

        public IReadOnlyList<OrdinaryNativeImage> ListImages() => [new("synthetic/run:latest", new string('a', 64))];

        public IOrdinaryRunNativeContainer Create(OrdinaryNativeCreateSpec spec) =>
            throw new InvalidOperationException("The command line route must never create through the SDK.");
    }

    private sealed class Container : IOrdinaryRunNativeContainer
    {
        public string Id => containerId;

        public void Start()
        {
        }

        public OrdinaryNativeObservation Observe() => new(OrdinaryNativeState.Exited, 1);

        public void Dispose()
        {
        }
    }

    // Reads the file while the command "runs", the way WSLc does, then answers or throws with the marker in its text.
    private sealed class MarkerRunner(string kind) : ICommandRunner
    {
        public bool Ran { get; private set; }
        public IReadOnlyList<string> Arguments { get; private set; } = [];
        public string FileAtRun { get; private set; } = "";

        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            Ran = true;
            Arguments = arguments;
            FileAtRun = File.ReadAllText(arguments[arguments.ToList().IndexOf("--env-file") + 1]);
            return kind switch
            {
                "exit" => Task.FromResult(new CommandResult(1, "out " + marker, "bad line " + marker)),
                "timeout" => throw new TimeoutException("WSLc did not finish " + marker),
                "cancel" => throw new OperationCanceledException("canceled " + marker),
                "io" => throw new IOException("io " + marker),
                "noid" => Task.FromResult(new CommandResult(0, "created " + marker, "")),
                _ => Task.FromResult(new CommandResult(0, containerId + "\n", ""))
            };
        }
    }

    // Throws an exception whose message holds the marker, the way a native layer could.
    private sealed class ThrowingSession(string stage) : IOrdinaryRunNativeSession
    {
        public bool Thrown { get; private set; }

        public bool IsCapabilityAvailable() => true;

        public IReadOnlyList<OrdinaryNativeImage> ListImages()
        {
            Throw("list");
            return [new("synthetic/run:latest", new string('a', 64))];
        }

        public IOrdinaryRunNativeContainer Create(OrdinaryNativeCreateSpec spec)
        {
            Throw("create");
            return new ThrowingContainer(this);
        }

        private void Throw(string at)
        {
            if (at != stage)
                return;
            Thrown = true;
            throw new InvalidOperationException("native failure for " + marker) { HResult = unchecked((int)0x80004005) };
        }

        private sealed class ThrowingContainer(ThrowingSession owner) : IOrdinaryRunNativeContainer
        {
            public string Id => "created-337";

            public void Start() => owner.Throw("start");

            public OrdinaryNativeObservation Observe()
            {
                owner.Throw("observe");
                return new(OrdinaryNativeState.Running, null);
            }

            public void Dispose()
            {
            }
        }
    }
}

using System.Collections.Immutable;
using System.Text.Json;
using System.Text.RegularExpressions;
using PodWin.App;
using PodWin.Core;

namespace PodWin.Core.Tests;

// A known marker goes into a hidden environment value. It may reach the request to WSLc and nothing else: not a review, a
// command line, a log, an exception, a diagnostic, a preset or a display text. Each test searches every surface that exists
// at this layer, on the success path and on the failure paths.
public sealed class RunSecretTests
{
    private const string marker = "pw-marker-7c2e91d4-never-print";
    private const string imageId = "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private static readonly RuntimeSession target = new(7, "owned");
    private static readonly RuntimeCapabilityContext capabilities = new(
        "3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);
    private static readonly ImageSummary image = new(imageId, "synthetic/run", "latest", "1");

    // The only files that may call RunSecretText.Reveal. A new caller needs a reason, and a line here.
    private static readonly string[] revealCallers =
    [
        @"src\PodWin.App\SdkOrdinaryContainerSettings.cs"
    ];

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
        string name = "run-337", ContainerEnvironmentVariable[]? variables = null) =>
        new()
        {
            Image = "synthetic/run:latest",
            Name = name,
            Command = ["sh", "-c", "echo ok"],
            Ports = [new() { HostAddress = "127.0.0.1", HostPort = 8080, ContainerPort = 80 }],
            WorkingDirectory = "/srv",
            Environment = variables ??
            [
                Variable("DB_PASSWORD", marker, hidden: true),
                Variable("MODE", marker + "-visible")
            ]
        };

    private static ContainerEnvironmentVariable Variable(
        string name, string value, bool hidden = false, bool required = false, string? license = null) =>
        new() { Name = name, Value = value, Hidden = hidden, Required = required, License = license };

    private static OrdinaryContainerRunValidation Validate(ContainerRunConfiguration configuration) =>
        OrdinaryContainerRunPolicy.Validate(configuration, image, target, capabilities);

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

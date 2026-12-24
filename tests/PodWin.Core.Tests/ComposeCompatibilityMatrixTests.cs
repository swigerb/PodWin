using System.Text.RegularExpressions;
using PodWin.Compose;
using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class ComposeCompatibilityMatrixTests
{
    private static readonly RuntimeCapabilityContext capabilities =
        new("3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);
    private static readonly RuntimeSession session = new(7, "exact existing session");

    [Fact]
    public void PublishedMatrixMatchesTheCodeLevelSourceExactly()
    {
        var path = Path.Combine(RepositoryRoot(), "docs", "compose-compatibility-matrix.rst");
        Assert.Equal(ComposeCompatibilityMatrix.RenderRst(), File.ReadAllText(path));
    }

    [Fact]
    public void MatrixContainsEveryParserAndPlannerDiagnosticAndNoStaleCode()
    {
        var root = RepositoryRoot();
        var emittedParserCodes = new HashSet<string>(StringComparer.Ordinal);
        var parserCodePattern = new Regex(
            """ParseFailure\(\s*"(?<code>[A-Za-z][A-Za-z0-9]*)"|new\(\s*"(?<code>[A-Z][A-Za-z0-9]+)"|(?:=>|\?|:)\s*"(?<code>[A-Z][A-Za-z0-9]+)""",
            RegexOptions.CultureInvariant);
        foreach (var file in new[] { "ComposeParser.cs", "ComposeProjectParser.cs" })
        {
            var source = File.ReadAllText(Path.Combine(root, "src", "PodWin.Compose", file));
            foreach (Match match in parserCodePattern.Matches(source))
                emittedParserCodes.Add(match.Groups["code"].Value);
        }

        Assert.Equal(
            emittedParserCodes.Order(StringComparer.Ordinal),
            ComposeCompatibilityMatrix.ParserDiagnosticCodes.Order(StringComparer.Ordinal));

        var listedPlannerCodes = ComposeCompatibilityMatrix.Entries
            .SelectMany(entry => entry.DiagnosticCodes.Split(", ", StringSplitOptions.TrimEntries))
            .Where(code => Enum.TryParse<ComposePlanCode>(code, out _))
            .ToHashSet(StringComparer.Ordinal);
        Assert.Equal(
            Enum.GetNames<ComposePlanCode>().Order(StringComparer.Ordinal),
            listedPlannerCodes.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task AppliedAndIgnoredSettingsMatchARealResolvedPreview()
    {
        var yaml = """
            x-root: {future: inert}
            services:
              web:
                image: alpine:3
                container_name: sample-web
                network_mode: none
                user: app
                working_dir: /srv
                command: [echo, hello]
                depends_on: [db]
                env_file: values.env
                environment: {OVERRIDE: explicit}
                x-service: {future: inert}
              db: {image: postgres:17, container_name: sample-db, network_mode: none}
            networks: {front: {}}
            volumes: {data: {}}
            """;
        var parsed = await ComposeParser.ParseProjectAsync(yaml, new(
            Path.GetPathRoot(AppContext.BaseDirectory)!, new Files()));
        Assert.Null(parsed.Error);
        var document = Assert.IsType<ComposeDocument>(parsed.Document);
        Assert.Equal(5, document.Diagnostics.Count);
        Assert.All(document.Diagnostics, diagnostic => Assert.Equal("UnsupportedKey", diagnostic.Code));

        var plan = ComposePlanner.BuildPreview(document, session, capabilities);
        Assert.True(plan.CanPreview);
        Assert.False(plan.IsExecutionReady);
        Assert.Equal(["db", "web"], plan.Steps.Select(step => step.Service));
        Assert.Equal(2, plan.ResourceSteps.Count);
        Assert.Equal(["--session", session.Name, "container", "run", "--name", "sample-web",
            "--detach", "--env", "FILE_VALUE=resolved", "--env", "OVERRIDE=explicit",
            "--network", "name=none", "--workdir", "/srv", "--user", "app",
            "alpine:3", "echo", "hello"], plan.Steps[1].Arguments);

        var verified = new HashSet<string>(StringComparer.Ordinal)
        {
            "image", "container_name", "network_mode", "user, working_dir", "command",
            "environment", "env_file", "depends_on short list", "networks (top-level)",
            "volumes (top-level)", "x- extensions"
        };
        Assert.Equal(
            ComposeCompatibilityMatrix.Entries
                .Where(entry => entry.Disposition is ComposeCompatibilityDisposition.Applied or
                    ComposeCompatibilityDisposition.Ignored)
                .Select(entry => entry.Setting).Order(StringComparer.Ordinal),
            verified.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task UnknownSettingsWarnDuringParsingAndBlockPlanning()
    {
        var parsed = await ComposeParser.ParseProjectAsync(
            "services: {web: {image: alpine, container_name: web, network_mode: none, ports: []}}\nnetworks: {}\nname: project",
            new(Path.GetPathRoot(AppContext.BaseDirectory)!, new Files()));
        Assert.Null(parsed.Error);
        Assert.Equal(4, parsed.Document!.Diagnostics.Count(diagnostic => diagnostic.Code == "UnsupportedKey"));

        var plan = ComposePlanner.BuildPreview(parsed.Document, session, capabilities);
        Assert.Contains(plan.Diagnostics, diagnostic => diagnostic.Code == ComposePlanCode.UnsupportedRootKey);
        Assert.Contains(plan.Diagnostics, diagnostic => diagnostic.Code == ComposePlanCode.UnsupportedServiceKey);
        Assert.Empty(plan.Steps);
    }

    [Theory]
    [InlineData("image", "image: []", "ExpectedNonemptyText")]
    [InlineData("image", "image: null", "ExpectedNonemptyText")]
    [InlineData("image", "image: ''", "ExpectedNonemptyText")]
    [InlineData("container_name", "container_name: {}", "ExpectedNonemptyText")]
    [InlineData("user, working_dir", "user: []", "ExpectedNonemptyText")]
    [InlineData("user, working_dir", "working_dir: null", "ExpectedNonemptyText")]
    [InlineData("hostname, domainname, restart", "hostname: []", "ExpectedNonemptyText")]
    [InlineData("hostname, domainname, restart", "domainname: null", "ExpectedNonemptyText")]
    [InlineData("hostname, domainname, restart", "restart: ''", "ExpectedNonemptyText")]
    [InlineData("command", "command: {}", "ExpectedStringOrList")]
    [InlineData("command", "command: [echo, []]", "ExpectedStringList")]
    [InlineData("entrypoint", "entrypoint: {}", "ExpectedStringOrList")]
    [InlineData("entrypoint", "entrypoint: [echo, {}]", "ExpectedStringList")]
    [InlineData("environment", "environment: scalar", "ExpectedEnvironmentMappingOrList")]
    [InlineData("environment", "environment: {VALUE: []}", "ExpectedEnvironmentValue")]
    [InlineData("environment", "environment: [9VALUE=value]", "InvalidEnvironmentName")]
    [InlineData("environment", "environment: {bad-name: value}", "InvalidEnvironmentName")]
    [InlineData("environment", "environment: ['=value']", "InvalidEnvironmentName")]
    [InlineData("environment", "environment: {null: value}", "ExpectedNonemptyText")]
    [InlineData("environment", "environment: [[]]", "ExpectedNonemptyText")]
    [InlineData("env_file", "env_file: {required: true}", "ExpectedEnvironmentFilePath")]
    [InlineData("env_file", "env_file: {path: values.env, required: maybe}", "ExpectedBoolean")]
    [InlineData("env_file", "env_file: {path: values.env, required: []}", "ExpectedNonemptyText")]
    [InlineData("env_file", "env_file: {path: values.env, format: []}", "ExpectedNonemptyText")]
    [InlineData("env_file", "env_file: {path: []}", "ExpectedNonemptyText")]
    [InlineData("env_file", "env_file: null", "ExpectedNonemptyText")]
    [InlineData("env_file", "env_file: {path: values.env, format: json}", "UnsupportedEnvironmentFileFormat")]
    [InlineData("env_file", "env_file: {path: values.env, unknown: true}", "UnsupportedEnvironmentFileOption")]
    public async Task SettingSpecificParserFailuresAreListedInTheirMatrixRows(
        string setting, string field, string code)
    {
        var parsed = await ComposeParser.ParseProjectAsync($"services: {{web: {{{field}}}}}", new(
            Path.GetPathRoot(AppContext.BaseDirectory)!, new Files()));

        Assert.Null(parsed.Document);
        Assert.Equal(code, parsed.Error?.Code);
        Assert.Equal("compose.yaml", parsed.Error?.Source);
        var entry = Assert.Single(ComposeCompatibilityMatrix.Entries, item => item.Setting == setting);
        Assert.Contains(code, entry.DiagnosticCodes.Split(", ", StringSplitOptions.TrimEntries));
    }

    [Theory]
    [InlineData("9VALUE=value")]
    [InlineData("bad-name=value")]
    public async Task InvalidEnvironmentFileNamesMapToTheFileDiagnosticNotTheEnvironmentDiagnostic(string content)
    {
        var parsed = await ComposeParser.ParseProjectAsync("services: {web: {env_file: values.env}}", new(
            Path.GetPathRoot(AppContext.BaseDirectory)!, new Files(content)));

        Assert.Null(parsed.Document);
        Assert.Equal("InvalidEnvironmentFile", parsed.Error?.Code);
        Assert.Equal("services[0].env_file[0]", parsed.Error?.Source);
        var entry = Assert.Single(ComposeCompatibilityMatrix.Entries, item => item.Setting == "env_file");
        var codes = entry.DiagnosticCodes.Split(", ", StringSplitOptions.TrimEntries);
        Assert.Contains(parsed.Error!.Code, codes);
        Assert.DoesNotContain("InvalidEnvironmentName", codes);
    }

    [Theory]
    [InlineData("container_name", "services: {web: {image: alpine, container_name: bad/name, network_mode: none}}")]
    [InlineData("command", "services: {web: {image: alpine, container_name: web, network_mode: none, command: ['', arg]}}")]
    public async Task InvalidAppliedSettingMapsCoreValidationToItsMatrixRow(string setting, string yaml)
    {
        var parsed = await ComposeParser.ParseProjectAsync(yaml, new(
            Path.GetPathRoot(AppContext.BaseDirectory)!, new Files()));
        Assert.Null(parsed.Error);
        var document = Assert.IsType<ComposeDocument>(parsed.Document);

        var plan = ComposePlanner.BuildPreview(document, session, capabilities);
        Assert.False(plan.CanPreview);
        Assert.False(plan.IsExecutionReady);
        Assert.Empty(plan.Steps);
        Assert.Contains(plan.Diagnostics, diagnostic =>
            diagnostic.Code == ComposePlanCode.InvalidServiceConfiguration && diagnostic.ServiceIndex == 0);

        var entry = Assert.Single(ComposeCompatibilityMatrix.Entries, item => item.Setting == setting);
        Assert.Contains(nameof(ComposePlanCode.InvalidServiceConfiguration),
            entry.DiagnosticCodes.Split(", ", StringSplitOptions.TrimEntries));
    }

    [Fact]
    public async Task InvalidInterpolatedEnvironmentFileValueMapsCoreValidationToEnvironmentFileMatrixRow()
    {
        var parsed = await ComposeParser.ParseProjectAsync(
            "services: {web: {image: alpine, container_name: web, network_mode: none, env_file: values.env}}",
            new(Path.GetPathRoot(AppContext.BaseDirectory)!, new Files("VALUE=${NUL_VALUE}"))
            {
                Variables = new Dictionary<string, string?> { ["NUL_VALUE"] = "\0invalid" }
            });
        Assert.Null(parsed.Error);
        var document = Assert.IsType<ComposeDocument>(parsed.Document);

        var plan = ComposePlanner.BuildPreview(document, session, capabilities);
        Assert.False(plan.CanPreview);
        Assert.False(plan.IsExecutionReady);
        Assert.Empty(plan.Steps);
        Assert.Contains(plan.Diagnostics, diagnostic =>
            diagnostic.Code == ComposePlanCode.InvalidServiceConfiguration && diagnostic.ServiceIndex == 0);

        var entry = Assert.Single(ComposeCompatibilityMatrix.Entries, item => item.Setting == "env_file");
        Assert.Contains(nameof(ComposePlanCode.InvalidServiceConfiguration),
            entry.DiagnosticCodes.Split(", ", StringSplitOptions.TrimEntries));
    }

    [Fact]
    public async Task InvalidInterpolatedEnvironmentMapsCoreValidationToEnvironmentMatrixRow()
    {
        var parsed = await ComposeParser.ParseProjectAsync(
            "services: {web: {image: alpine, container_name: web, network_mode: none, environment: {VALUE: '${NUL_VALUE}'}}}",
            new(Path.GetPathRoot(AppContext.BaseDirectory)!, new Files())
            {
                Variables = new Dictionary<string, string?> { ["NUL_VALUE"] = "\0invalid" }
            });
        Assert.Null(parsed.Error);
        var document = Assert.IsType<ComposeDocument>(parsed.Document);

        var plan = ComposePlanner.BuildPreview(document, session, capabilities);
        Assert.False(plan.CanPreview);
        Assert.False(plan.IsExecutionReady);
        Assert.Empty(plan.Steps);
        Assert.Contains(plan.Diagnostics, diagnostic =>
            diagnostic.Code == ComposePlanCode.InvalidServiceConfiguration && diagnostic.ServiceIndex == 0);

        var entry = Assert.Single(ComposeCompatibilityMatrix.Entries, item => item.Setting == "environment");
        Assert.Contains(nameof(ComposePlanCode.InvalidServiceConfiguration),
            entry.DiagnosticCodes.Split(", ", StringSplitOptions.TrimEntries));
    }

    [Theory]
    [MemberData(nameof(PlannerDiagnosticCases))]
    public async Task EveryPlannerDiagnosticBlocksItsRealFixture(ComposePlanCode code, string yaml,
        bool unresolved = false, bool unavailable = false)
    {
        ComposeDocument document;
        if (unresolved)
        {
            document = Assert.IsType<ComposeDocument>(ComposeParser.Parse(yaml).Document);
        }
        else
        {
            var parsed = await ComposeParser.ParseProjectAsync(yaml, new(
                Path.GetPathRoot(AppContext.BaseDirectory)!, new Files()));
            Assert.Null(parsed.Error);
            document = Assert.IsType<ComposeDocument>(parsed.Document);
        }

        var context = unavailable ? capabilities with { SdkPackageVersion = "9.0.0" } : capabilities;
        var plan = ComposePlanner.BuildPreview(document, session, context);
        Assert.False(plan.CanPreview);
        Assert.False(plan.IsExecutionReady);
        Assert.Empty(plan.Steps);
        Assert.Contains(plan.Diagnostics, diagnostic => diagnostic.Code == code);
    }

    public static IEnumerable<object[]> PlannerDiagnosticCases =>
    [
        [ComposePlanCode.ProjectNotResolved, "services: {web: {image: alpine, container_name: web, network_mode: none}}", true, false],
        [ComposePlanCode.EmptyProject, "services: {}", false, false],
        [ComposePlanCode.UnavailableCapability, "services: {web: {image: alpine, container_name: web, network_mode: none}}", false, true],
        [ComposePlanCode.UnsupportedRootKey, "services: {web: {image: alpine, container_name: web, network_mode: none}}\nname: project", false, false],
        [ComposePlanCode.UnsupportedServiceKey, "services: {web: {image: alpine, container_name: web, network_mode: none, ports: []}}", false, false],
        [ComposePlanCode.UnsupportedNetworking, "services: {web: {image: alpine, container_name: web}}", false, false],
        [ComposePlanCode.UnsupportedServiceField, "services: {web: {image: alpine, container_name: web, network_mode: none, restart: always}}", false, false],
        [ComposePlanCode.UnsupportedCommand, "services: {web: {image: alpine, container_name: web, network_mode: none, command: echo hello}}", false, false],
        [ComposePlanCode.UnsupportedDependencySemantics, "services: {web: {image: alpine, container_name: web, network_mode: none, depends_on: {db: {condition: service_started}}}, db: {image: alpine, container_name: db, network_mode: none}}", false, false],
        [ComposePlanCode.InvalidDependencies, "services: {web: {image: alpine, container_name: web, network_mode: none, depends_on: false}}", false, false],
        [ComposePlanCode.MissingDependency, "services: {web: {image: alpine, container_name: web, network_mode: none, depends_on: [missing]}}", false, false],
        [ComposePlanCode.DependencyCycle, "services: {web: {image: alpine, container_name: web, network_mode: none, depends_on: [web]}}", false, false],
        [ComposePlanCode.MissingContainerName, "services: {web: {image: alpine, network_mode: none}}", false, false],
        [ComposePlanCode.DuplicateContainerName, "services: {a: {image: alpine, container_name: same, network_mode: none}, b: {image: alpine, container_name: same, network_mode: none}}", false, false],
        [ComposePlanCode.UnsetEnvironment, "services: {web: {image: alpine, container_name: web, network_mode: none, environment: {UNSET: null}}}", false, false],
        [ComposePlanCode.InvalidServiceConfiguration, "services: {web: {container_name: web, network_mode: none}}", false, false],
        [ComposePlanCode.UnsupportedNetworkResource, "services: {web: {image: alpine, container_name: web, network_mode: none}}\nnetworks: [bad]", false, false],
        [ComposePlanCode.UnsupportedNetworkExternal, "services: {web: {image: alpine, container_name: web, network_mode: none}}\nnetworks: {external: {external: true}}", false, false],
        [ComposePlanCode.UnsupportedNetworkDriverOptions, "services: {web: {image: alpine, container_name: web, network_mode: none}}\nnetworks: {options: {driver_opts: {key: value}}}", false, false],
        [ComposePlanCode.UnsupportedVolumeResource, "services: {web: {image: alpine, container_name: web, network_mode: none}}\nvolumes: [bad]", false, false],
        [ComposePlanCode.UnsupportedVolumeExternal, "services: {web: {image: alpine, container_name: web, network_mode: none}}\nvolumes: {external: {external: true}}", false, false],
        [ComposePlanCode.UnsupportedVolumeDriverOptions, "services: {web: {image: alpine, container_name: web, network_mode: none}}\nvolumes: {options: {driver_opts: {key: value}}}", false, false]
    ];

    private static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null;
             directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "src", "PodWin.Compose", "ComposeParser.cs")))
                return directory.FullName;
        throw new DirectoryNotFoundException("Could not locate the PodWin repository root for the Compose matrix contract.");
    }

    private sealed class Files(string content = "FILE_VALUE=resolved") : IComposeFileAccess
    {
        public Task<ComposeFileReadResult> ReadTextAsync(string projectRoot, string relativePath,
            int characterLimit, CancellationToken cancellationToken) =>
            Task.FromResult(new ComposeFileReadResult(content));
    }
}

using PodWin.Compose;
using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class ComposePlannerTests
{
    private static readonly RuntimeCapabilityContext capabilities =
        new("3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);
    private static readonly RuntimeSession session = new(7, "exact existing session");
    private const string service = "{image: alpine, container_name: sample, network_mode: none}";

    [Fact]
    public async Task DependencyOrderAndExactVectorsReuseCoreWithoutShellSplitting()
    {
        var plan = await Plan("""
            services:
              web:
                image: alpine:3
                container_name: sample-web
                network_mode: none
                depends_on: [db]
                user: '1000:1000'
                working_dir: /srv
                environment: {TOKEN: 'private value; & $()', EMPTY: ''}
                command: [echo, 'one argument', '--literal', '']
              db: {image: postgres:17, container_name: sample-db, network_mode: none}
            """);
        Assert.True(plan.CanPreview);
        Assert.False(plan.IsExecutionReady);
        Assert.Equal(["db", "web"], plan.Steps.Select(step => step.Service));
        Assert.Equal(session, plan.TargetSession);
        Assert.Equal(new ComposePlanDependency("db", ComposeDependencyCondition.Started),
            Assert.Single(plan.Steps[1].Dependencies));
        Assert.Equal(["--session", session.Name, "container", "run", "--name", "sample-db",
            "--detach", "--network", "name=none", "postgres:17"], plan.Steps[0].Arguments);
        Assert.Equal(["--session", session.Name, "container", "run", "--name", "sample-web",
            "--detach", "--env", "EMPTY=", "--env", "TOKEN=private value; & $()",
            "--network", "name=none", "--workdir", "/srv", "--user", "1000:1000",
            "alpine:3", "echo", "one argument", "--literal", ""], plan.Steps[1].Arguments);
        Assert.DoesNotContain("private", plan.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task IndependentServicesAndDependencyTiesUseOrdinalOrder()
    {
        var plan = await Plan($$"""
            services:
              z: {image: alpine, container_name: z, network_mode: none, depends_on: [a]}
              b: {image: alpine, container_name: b, network_mode: none}
              a: {{service}}
            """);
        Assert.True(plan.CanPreview);
        Assert.Equal(["a", "b", "z"], plan.Steps.Select(step => step.Service));
    }

    [Theory]
    [InlineData("[web]", ComposePlanCode.DependencyCycle)]
    [InlineData("[missing]", ComposePlanCode.MissingDependency)]
    [InlineData("[missing, missing]", ComposePlanCode.InvalidDependencies)]
    [InlineData("false", ComposePlanCode.InvalidDependencies)]
    [InlineData("[{}]", ComposePlanCode.InvalidDependencies)]
    [InlineData("{db: {condition: service_healthy}}", ComposePlanCode.UnsupportedDependencySemantics)]
    [InlineData("{db: {condition: service_started}}", ComposePlanCode.UnsupportedDependencySemantics)]
    [InlineData("{db: {restart: true, required: false}}", ComposePlanCode.UnsupportedDependencySemantics)]
    public async Task DependencyFailuresSuppressAllSteps(string value, ComposePlanCode code)
    {
        var document = await Parse($"services: {{web: {{image: alpine, container_name: web, network_mode: none, depends_on: {value}}}}}");
        AssertBlocked(ComposePlanner.BuildPreview(document, session, capabilities), code);
    }

    [Fact]
    public async Task MultiServiceCycleBlocksEvenUnrelatedValidServices()
    {
        AssertBlocked(await Plan($$"""
            services:
              a: {image: alpine, container_name: a, network_mode: none, depends_on: [b]}
              b: {image: alpine, container_name: b, network_mode: none, depends_on: [a]}
              independent: {{service}}
            """), ComposePlanCode.DependencyCycle);
    }

    [Theory]
    [InlineData("deploy: {replicas: 2}")]
    [InlineData("profiles: [debug]")]
    [InlineData("secrets: [password]")]
    [InlineData("configs: [config]")]
    [InlineData("extends: base")]
    [InlineData("platform: linux/amd64")]
    [InlineData("networks: [default]")]
    [InlineData("volumes: ['data:/data']")]
    [InlineData("ports: ['8080:80']")]
    [InlineData("healthcheck: {test: [CMD, true]}")]
    [InlineData("build: .")]
    [InlineData("future_key: private-value")]
    public async Task UnsupportedServiceMatrixBlocksRatherThanDrops(string field)
    {
        AssertBlocked(await Plan($"""
            services:
              web:
                image: alpine
                container_name: web
                network_mode: none
                {field}
            """), ComposePlanCode.UnsupportedServiceKey);
    }

    [Fact]
    public async Task RepeatedUnsupportedKeysReportOneDiagnosticPerCodeInFirstSeenOrder()
    {
        var plan = await Plan("""
            services:
              a: {image: alpine, container_name: a, network_mode: none, build: ., deploy: {replicas: 2}}
              b: {image: alpine, container_name: b, network_mode: none, build: ., deploy: {replicas: 2}}
            """);
        Assert.Equal(new ComposePlanDiagnostic[]
        {
            new(ComposePlanCode.UnsupportedServiceKey, 0),
            new(ComposePlanCode.UnsupportedServiceKey, 1)
        }, plan.Diagnostics);
    }

    [Theory]
    [InlineData("include: other.yaml")]
    [InlineData("secrets: {}")]
    [InlineData("configs: {}")]
    [InlineData("name: project")]
    public async Task UnsupportedRootMatrixBlocks(string field)
    {
        AssertBlocked(await Plan($"services: {{web: {service}}}\n{field}"), ComposePlanCode.UnsupportedRootKey);
    }

    [Theory]
    [InlineData("", ComposePlanCode.UnsupportedNetworking)]
    [InlineData("network_mode: host", ComposePlanCode.UnsupportedNetworking)]
    [InlineData("network_mode: bridge", ComposePlanCode.UnsupportedNetworking)]
    [InlineData("network_mode: none\n    restart: 'no'", ComposePlanCode.UnsupportedServiceField)]
    [InlineData("network_mode: none\n    restart: always", ComposePlanCode.UnsupportedServiceField)]
    [InlineData("network_mode: none\n    hostname: web", ComposePlanCode.UnsupportedServiceField)]
    [InlineData("network_mode: none\n    domainname: example.test", ComposePlanCode.UnsupportedServiceField)]
    [InlineData("network_mode: none\n    entrypoint: []", ComposePlanCode.UnsupportedServiceField)]
    [InlineData("network_mode: none\n    command: echo hello", ComposePlanCode.UnsupportedCommand)]
    [InlineData("network_mode: none\n    command: []", ComposePlanCode.UnsupportedCommand)]
    [InlineData("network_mode: none\n    command: ''", ComposePlanCode.UnsupportedCommand)]
    [InlineData("network_mode: none\n    environment: {UNSET: null}", ComposePlanCode.UnsetEnvironment)]
    public async Task UnsupportedTypedSemanticsBlock(string field, ComposePlanCode code)
    {
        AssertBlocked(await Plan($"services:\n  web:\n    image: alpine\n    container_name: web\n    {field}"), code);
    }

    [Fact]
    public async Task NamesImageValidationResolutionAndCapabilitiesFailClosed()
    {
        AssertBlocked(await Plan("services: {}"), ComposePlanCode.EmptyProject);
        AssertBlocked(await Plan("services: {web: {image: alpine, network_mode: none}}"), ComposePlanCode.MissingContainerName);
        AssertBlocked(await Plan($"services: {{a: {service}, b: {service}}}"), ComposePlanCode.DuplicateContainerName);
        AssertBlocked(await Plan("services: {web: {container_name: web, network_mode: none}}"), ComposePlanCode.InvalidServiceConfiguration);
        var document = await Parse($"services: {{web: {service}}}");
        AssertBlocked(ComposePlanner.BuildPreview(document, new(-1, "--bad"), capabilities), ComposePlanCode.InvalidServiceConfiguration);
        AssertBlocked(ComposePlanner.BuildPreview(document, session, capabilities with { SdkPackageVersion = "9.0.0" }),
            ComposePlanCode.UnavailableCapability);
        AssertBlocked(ComposePlanner.BuildPreview(ComposeParser.Parse($"services: {{web: {service}}}").Document!,
            session, capabilities), ComposePlanCode.ProjectNotResolved);
    }

    [Fact]
    public async Task ProjectResolutionFeedsExactEnvironmentAndExtensionsAreInert()
    {
        var document = await Parse("""
            x-root: {include: ignored}
            services:
              web:
                image: "${IMAGE}"
                container_name: sample
                network_mode: none
                x-service: {volumes: ignored}
                env_file: values.env
                environment: {VALUE: override}
            """, new Files(), new Dictionary<string, string?> { ["IMAGE"] = "alpine" });
        var plan = ComposePlanner.BuildPreview(document, session, capabilities);
        Assert.True(plan.CanPreview);
        Assert.Contains("VALUE=override", Assert.Single(plan.Steps).Arguments);
        Assert.Equal("alpine", plan.Steps[0].Arguments[^1]);
        Assert.DoesNotContain("values.env", plan.Steps[0].Arguments);
    }

    [Fact]
    public async Task ExplicitResourcesUseStableProjectScopedNamesAndExactArgumentVectors()
    {
        const string yaml = """
            services:
              web: {image: alpine, container_name: web, network_mode: none}
            networks:
              backend: {driver: bridge}
              frontend: {}
            volumes:
              data: {driver: local}
              cache: {}
            """;
        var root = Path.Combine(Path.GetTempPath(), "podwin-compose-project-a");
        var plan = await ParseAndPlan(yaml, root);
        var repeated = await ParseAndPlan(yaml, root);
        var normalizedProject = await ParseAndPlan(yaml, root.ToUpperInvariant() + Path.DirectorySeparatorChar);
        var otherProject = await ParseAndPlan(yaml, Path.Combine(Path.GetTempPath(), "podwin-compose-project-b"));

        Assert.True(plan.CanPreview);
        Assert.False(plan.IsExecutionReady);
        Assert.Equal(2, plan.ResourceSteps.Count(step => step.Kind == ComposePlanResourceKind.Network));
        Assert.Equal(2, plan.ResourceSteps.Count(step => step.Kind == ComposePlanResourceKind.Volume));
        Assert.Equal(plan.ResourceSteps.Select(step => step.Name), repeated.ResourceSteps.Select(step => step.Name));
        Assert.Equal(plan.ResourceSteps.Select(step => step.Name), normalizedProject.ResourceSteps.Select(step => step.Name));
        Assert.Empty(plan.ResourceSteps.Select(step => step.Name)
            .Intersect(otherProject.ResourceSteps.Select(step => step.Name), StringComparer.Ordinal));
        Assert.Equal(plan.ResourceSteps.Count,
            plan.ResourceSteps.Select(step => step.Name).Distinct(StringComparer.Ordinal).Count());
        Assert.All(plan.ResourceSteps, step => Assert.Matches("^podwin-compose-[0-9a-f]{64}$", step.Name));

        var networks = plan.ResourceSteps.Where(step => step.Kind == ComposePlanResourceKind.Network).ToArray();
        Assert.Equal(["--session", session.Name, "network", "create", "--driver", "bridge", networks[0].Name],
            networks[0].Arguments);
        Assert.Equal(["--session", session.Name, "network", "create", "--driver", "bridge", networks[1].Name],
            networks[1].Arguments);
        var volumes = plan.ResourceSteps.Where(step => step.Kind == ComposePlanResourceKind.Volume).ToArray();
        Assert.All(volumes, volume =>
            Assert.Equal(["--session", session.Name, "volume", "create", "--driver", "guest", volume.Name],
                volume.Arguments));
        Assert.Equal("web", Assert.Single(plan.Steps).Service);
    }

    [Fact]
    public async Task ResourceAndResourceFailuresSuppressBothStepKinds()
    {
        var plan = await Plan("""
            services: {web: {image: alpine, container_name: web, network_mode: none}}
            networks:
              backend: {}
              external: {external: {name: private-network}}
            """);

        AssertBlocked(plan, ComposePlanCode.UnsupportedNetworkExternal);
    }

    [Fact]
    public async Task ResourceAndServiceFailuresSuppressBothStepKinds()
    {
        var withPorts = await Plan("""
            services:
              web: {image: alpine, container_name: web, network_mode: none, ports: ['private-port:80']}
            networks: {backend: {}}
            """);
        AssertBlocked(withPorts, ComposePlanCode.UnsupportedServiceKey);

        var withoutNetworkMode = await Plan("""
            services: {web: {image: alpine, container_name: web}}
            volumes: {private-volume: {}}
            """);
        AssertBlocked(withoutNetworkMode, ComposePlanCode.UnsupportedNetworking);
    }

    [Fact]
    public async Task ResourceAndRootKeyFailuresSuppressBothStepKinds()
    {
        var plan = await Plan("""
            services: {web: {image: alpine, container_name: web, network_mode: none}}
            volumes: {private-volume: {}}
            name: private-project
            """);

        AssertBlocked(plan, ComposePlanCode.UnsupportedRootKey);
    }

    [Fact]
    public async Task ResourceAndCapabilityFailuresSuppressBothStepKinds()
    {
        var document = await Parse("""
            services: {web: {image: alpine, container_name: web, network_mode: none}}
            networks: {private-network: {}}
            """);

        AssertBlocked(ComposePlanner.BuildPreview(document, session,
            capabilities with { SdkPackageVersion = "9.0.0" }), ComposePlanCode.UnavailableCapability);
    }

    [Theory]
    [InlineData("networks", "'-bad'", ComposePlanCode.UnsupportedNetworkResource)]
    [InlineData("networks", "'bad key'", ComposePlanCode.UnsupportedNetworkResource)]
    [InlineData("volumes", "'a/b'", ComposePlanCode.UnsupportedVolumeResource)]
    [InlineData("volumes", "'bad key'", ComposePlanCode.UnsupportedVolumeResource)]
    public async Task InvalidResourceKeysBlockWithoutEchoingTheKey(
        string rootKey, string resourceKey, ComposePlanCode code)
    {
        var plan = await Plan($"services: {{web: {service}}}\n{rootKey}: {{{resourceKey}: {{}}}}");

        AssertBlocked(plan, code);
        Assert.All(plan.Diagnostics, diagnostic =>
            Assert.DoesNotContain(resourceKey.Trim('\''), diagnostic.ToString(), StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("networks: {external: {external: true}}", ComposePlanCode.UnsupportedNetworkExternal)]
    [InlineData("networks: {options: {driver_opts: {private-option: private-value}}}", ComposePlanCode.UnsupportedNetworkDriverOptions)]
    [InlineData("networks: [private-value]", ComposePlanCode.UnsupportedNetworkResource)]
    [InlineData("networks: {unsupported: {driver: overlay}}", ComposePlanCode.UnsupportedNetworkResource)]
    [InlineData("volumes: {external: {external: {name: private-value}}}", ComposePlanCode.UnsupportedVolumeExternal)]
    [InlineData("volumes: {options: {driver_opts: {device: private-value}}}", ComposePlanCode.UnsupportedVolumeDriverOptions)]
    [InlineData("volumes: {unsupported: {driver: nfs}}", ComposePlanCode.UnsupportedVolumeResource)]
    public async Task UnsupportedResourceShapesBlockWithoutEchoingYamlValues(string resource, ComposePlanCode code)
    {
        var plan = await Plan($"services: {{web: {service}}}\n{resource}");
        AssertBlocked(plan, code);
        Assert.All(plan.Diagnostics, diagnostic =>
            Assert.DoesNotContain("private-value", diagnostic.ToString(), StringComparison.Ordinal));
    }

    private static void AssertBlocked(ComposePlan plan, ComposePlanCode code)
    {
        Assert.False(plan.CanPreview);
        Assert.False(plan.IsExecutionReady);
        Assert.Empty(plan.ResourceSteps);
        Assert.Empty(plan.Steps);
        Assert.Contains(plan.Diagnostics, diagnostic => diagnostic.Code == code);
        Assert.All(plan.Diagnostics, diagnostic => Assert.DoesNotContain("private", diagnostic.ToString()));
    }

    private static async Task<ComposePlan> Plan(string yaml) =>
        ComposePlanner.BuildPreview(await Parse(yaml), session, capabilities);

    private static async Task<ComposePlan> ParseAndPlan(string yaml, string projectRoot) =>
        ComposePlanner.BuildPreview(await Parse(yaml, projectRoot: projectRoot), session, capabilities);

    private static async Task<ComposeDocument> Parse(string yaml, IComposeFileAccess? files = null,
        IReadOnlyDictionary<string, string?>? variables = null, string? projectRoot = null)
    {
        var result = await ComposeParser.ParseProjectAsync(yaml, new(projectRoot ?? Path.GetPathRoot(AppContext.BaseDirectory)!,
            files ?? new Files()) { Variables = variables ?? new Dictionary<string, string?>() });
        Assert.Null(result.Error);
        return Assert.IsType<ComposeDocument>(result.Document);
    }

    private sealed class Files : IComposeFileAccess
    {
        public Task<ComposeFileReadResult> ReadTextAsync(string projectRoot, string relativePath,
            int characterLimit, CancellationToken cancellationToken) =>
            Task.FromResult(new ComposeFileReadResult("VALUE=from-file"));
    }
}

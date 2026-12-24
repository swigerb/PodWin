using System.Globalization;
using System.Net;
using System.Reflection;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using PodWin.App;
using PodWin.App.AgentSandboxes;
using PodWin.Core;
using PodWin.Core.Contracts;
using PodWin.Core.Egress;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class NetworkPolicyEnforcerTests
{
    [Fact]
    public async Task ParameterlessConstructorKeepsNonEmptyPolicyUnavailable()
    {
        var enforcer = new NetworkPolicyEnforcer();
        var policy = new NetworkPolicy(["example.test"]);

        Assert.True(enforcer.CanEnforce(new NetworkPolicy([])));
        Assert.False(enforcer.CanEnforce(policy));
        await Assert.ThrowsAsync<SandboxCapabilityUnavailableException>(
            () => enforcer.EnforceAsync(policy, CancellationToken.None));
    }

    [Fact]
    public void CanEnforceUsesOnlyTheInjectedAvailabilityPredicateForNonEmptyPolicies()
    {
        bool available = false;
        var enforcer = new NetworkPolicyEnforcer(() => available);

        Assert.True(enforcer.CanEnforce(new NetworkPolicy([])));
        Assert.False(enforcer.CanEnforce(new NetworkPolicy(["example.test"])));

        available = true;
        Assert.True(enforcer.CanEnforce(new NetworkPolicy(["example.test"])));
    }

    [Fact]
    public async Task UnavailableNonEmptyPolicyIsRefusedBeforeLeaseAcquisition()
    {
        int acquired = 0;
        var enforcer = new NetworkPolicyEnforcer(
            static () => false,
            _ =>
            {
                acquired++;
                return new RecordingLease();
            });

        await Assert.ThrowsAsync<SandboxCapabilityUnavailableException>(
            () => enforcer.EnforceAsync(
                new NetworkPolicy(["example.test"]),
                CancellationToken.None));
        Assert.Equal(0, acquired);
    }

    [Fact]
    public async Task EmptyPolicyRemainsDenyAllWithoutAcquiringAnAllowlistLease()
    {
        int acquired = 0;
        var enforcer = new NetworkPolicyEnforcer(
            static () => true,
            _ =>
            {
                acquired++;
                return new RecordingLease();
            });

        ISandboxNetworkEnforcementLease? lease = await enforcer.EnforceAsync(
            new NetworkPolicy([]),
            CancellationToken.None);

        Assert.NotNull(lease);
        Assert.Equal(0, acquired);
        Assert.IsNotType<SandboxEgressLease>(lease);
        await lease.DisposeAsync();
    }

    [Fact]
    public async Task AvailableNonEmptyPolicyAcquiresLeaseForExactlyTheRequestedEntries()
    {
        var policy = new NetworkPolicy(["api.example.test", "*.cdn.example.test"]);
        var enforcer = new NetworkPolicyEnforcer(
            static () => true,
            CreateEgressLease);

        ISandboxNetworkEnforcementLease? lease = await enforcer.EnforceAsync(
            policy,
            CancellationToken.None);

        var egress = Assert.IsType<SandboxEgressLease>(lease);
        Assert.Equal(policy, egress.EffectivePolicy);
        Assert.Equal(policy.AllowedHosts, egress.EffectivePolicy.AllowedHosts);
        await egress.DisposeAsync();
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task ProductionCompositionBindsAvailabilityToTheEgressFeatureGate()
    {
        var sources = ReadAppCompositionSources();
        Assert.Empty(FindUnexpectedNetworkEnforcerReferences(sources));

        var paths = new ChannelStoragePaths(
            @"C:\fake\settings",
            @"C:\fake\diagnostics",
            @"C:\fake\sessions",
            @"C:\fake\cache",
            @"C:\fake\export")
        {
            SandboxDirectory = @"C:\fake\sandboxes",
            PrivateStoreDirectory = @"C:\fake\private"
        };
        var services = new ServiceCollection()
            .AddSingleton<IUiStrings>(LocalizationTests.English)
            .AddSingleton(PodWinChannelCapabilities.Store);
        services.AddSandboxServices(paths);
        services.AddSingleton<ISandboxAuthorizer>(new RefusingCompositionAuthorizer());
        services.AddSingleton<ISandboxTokenMeter>(new AbsentCompositionTokenMeter());
        services.AddSingleton<ISandboxReclaimer>(new UnavailableCompositionReclaimer());
        // The manager factory also resolves LocalDiagnostics and WslcClient; register
        // inert fakes so the real consumer can be resolved inside the guard.
        services.AddSingleton<LocalDiagnostics>(new LocalDiagnostics(null));
        services.AddSingleton<WslcClient>(new WslcClient(new RefusingCommandRunner()));
        await using var provider = services.BuildServiceProvider();
        var descriptor = Assert.Single(
            services,
            service => service.ServiceType == typeof(ISandboxNetworkEnforcer));
        var enforcers = provider.GetServices<ISandboxNetworkEnforcer>().ToArray();
        var runtime = provider.GetRequiredService<SandboxRuntimeServices>();
        var enforcer = Assert.Single(enforcers);

        Assert.Equal(ServiceLifetime.Singleton, descriptor.Lifetime);
        Assert.IsType<NetworkPolicyEnforcer>(enforcer);
        Assert.Same(enforcer, runtime.NetworkEnforcer);
        Assert.False(SandboxEgressFeature.IsEnabled);
        Assert.False(enforcer.CanEnforce(new NetworkPolicy(["example.test"])));

        // F01 kill: the real consumer must use the same gated SandboxRuntimeServices
        // singleton, never an inline instance with an always-on enforcer. The manager
        // captures the bundle in a private field; observe it via reflection.
        var manager = provider.GetRequiredService<ISandboxManager>();
        var wslcManager = Assert.IsType<WslcSandboxManager>(manager);
        var servicesField = typeof(WslcSandboxManager).GetFields(
            BindingFlags.NonPublic | BindingFlags.Instance)
            .Single(field => field.FieldType == typeof(SandboxRuntimeServices));
        var managerServices =
            (SandboxRuntimeServices)servicesField.GetValue(wslcManager)!;
        Assert.Same(runtime, managerServices);
        Assert.Same(enforcer, managerServices.NetworkEnforcer);
        Assert.False(
            managerServices.NetworkEnforcer.CanEnforce(new NetworkPolicy(["example.test"])));
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public void WholeAppSourceAllowsOnlyTheGatedEnforcerConstruction()
    {
        Assert.Empty(FindUnexpectedTokenUsages(
            ReadAppCompositionSources(), ReadAppXamlSources()));
    }

    // Applied evasions: each is spliced into the real App sources and must be rejected.
    public static TheoryData<string> GuardEvasions => new()
    {
        "G01-target-typed-new",
        "G03-activator-utilities",
        "H01-using-alias",
        "H02-global-using-alias",
        "H03-generic-factory",
        "H04-partial-class-other-file",
        "H05-dynamic",
        "H06-var-factory",
        "H07-interpolation-hole",
        "H08-unicode-escape-identifier",
        "H09-type-get-type",
        "H10-assembly-create-instance",
        "H11-soft-hyphen-identifier",
        "H12-xaml-instance",
        "H13-nameof",
        "H14-activator-create-instance",
        "H15-verbatim-identifier",
        "M1-interpolated-raw-string",
        "M2-interpolated-raw-string-double-dollar",
        "M3-module-find-types"
    };

    [Theory]
    [MemberData(nameof(GuardEvasions))]
    [SupportedOSPlatform("windows")]
    public void WholeAppSourceGuardRejectsEvasion(string evasion)
    {
        var sources = ReadAppCompositionSources();
        var xaml = ReadAppXamlSources();
        const string appServices = @"src\PodWin.App\AppServices.cs";
        const string after = "        services.AddSandboxServices(storagePaths);";
        const string always = "static () => true";
        string injected = evasion switch
        {
            "G01-target-typed-new" =>
                "        services.AddSingleton<PodWin.Core.SandboxRuntimeServices>(p => {\n" +
                $"            PodWin.App.AgentSandboxes.NetworkPolicyEnforcer e = new({always});\n" +
                "            return new(p.GetRequiredService<ISandboxAuthorizer>(), e,\n" +
                "                p.GetRequiredService<ISandboxTokenMeter>(),\n" +
                "                p.GetRequiredService<ISandboxReclaimer>()); });",
            "G03-activator-utilities" =>
                "        services.AddSingleton(p => ActivatorUtilities.CreateInstance<" +
                "PodWin.Core.SandboxRuntimeServices>(p, ActivatorUtilities.CreateInstance<" +
                $"PodWin.App.AgentSandboxes.NetworkPolicyEnforcer>(p, (Func<bool>)({always}))));",
            "H03-generic-factory" =>
                "        var e = Make<PodWin.App.AgentSandboxes.NetworkPolicyEnforcer>();",
            "H05-dynamic" =>
                "        dynamic e = Make();",
            "H07-interpolation-hole" =>
                "        var text = $\"{ActivatorUtilities.CreateInstance(null!, typeof(object))}\";",
            "H08-unicode-escape-identifier" =>
                "        var e = new Network\\u0050olicyEnforcer(" + always + ");",
            "H09-type-get-type" =>
                "        var t = Type.GetType(\"PodWin.App.AgentSandboxes.NetworkPolicyEnforcer\");",
            "H10-assembly-create-instance" =>
                "        var o = typeof(object).Assembly.CreateInstance(\"X\");",
            "H11-soft-hyphen-identifier" =>
                "        var e = new Network\u00ADPolicyEnforcer(" + always + ");",
            "H13-nameof" =>
                "        var n = nameof(PodWin.App.AgentSandboxes.NetworkPolicyEnforcer);",
            "H14-activator-create-instance" =>
                "        var o = Activator.CreateInstance(typeof(object));",
            "H15-verbatim-identifier" =>
                "        var e = new @NetworkPolicyEnforcer(" + always + ");",
            "M1-interpolated-raw-string" =>
                "        _ = $\"\"\"{new PodWin.App.AgentSandboxes.NetworkPolicyEnforcer(" + always + ")}\"\"\";",
            "M2-interpolated-raw-string-double-dollar" =>
                "        _ = $$\"\"\"\n{{new PodWin.App.AgentSandboxes.NetworkPolicyEnforcer(" + always + ")}}\n\"\"\";",
            "M3-module-find-types" =>
                "        var t = typeof(object).Module.FindTypes((x, _) => x.Name == \"X\", null);",
            "H01-using-alias" or "H02-global-using-alias" or "H04-partial-class-other-file" or
                "H06-var-factory" or "H12-xaml-instance" => "",
            _ => throw new ArgumentOutOfRangeException(nameof(evasion), evasion, null)
        };

        if (evasion is "H01-using-alias" or "H02-global-using-alias")
        {
            string prefix = evasion == "H01-using-alias" ? "" : "global ";
            sources[appServices] = prefix +
                "using GAlias = PodWin.App.AgentSandboxes.NetworkPolicyEnforcer;\n" +
                sources[appServices];
        }
        else if (evasion == "H06-var-factory")
        {
            sources[@"src\PodWin.App\Factory.cs"] =
                "internal static class Factory { public static " +
                "PodWin.App.AgentSandboxes.NetworkPolicyEnforcer Create() => new(static () => true); }";
        }
        else if (evasion == "H04-partial-class-other-file")
        {
            sources[@"src\PodWin.App\AgentSandboxes\Extra.cs"] =
                "namespace PodWin.App.AgentSandboxes;\n" +
                "internal sealed partial class NetworkPolicyEnforcer { }\n";
        }
        else if (evasion == "H12-xaml-instance")
        {
            xaml[@"src\PodWin.App\Extra.xaml"] =
                "<Page xmlns:a=\"using:PodWin.App.AgentSandboxes\"><Page.Resources>" +
                "<a:NetworkPolicyEnforcer x:Key=\"e\"/></Page.Resources></Page>";
        }
        else
        {
            ReplaceOnce(sources, appServices, after, after + "\n" + injected);
        }

        Assert.NotEmpty(FindUnexpectedTokenUsages(sources, xaml));
    }

    [Fact]
    public void StrippingKeepsInterpolationCodeVisibleToGuards()
    {
        string code = SourceTree.StripCommentsAndLiterals(
            "var a = $\"x {NetworkPolicyEnforcer} {\"SandboxRuntimeServices\"} // c\"; // NetworkPolicyEnforcer",
            keepInterpolatedCode: true);
        Assert.Equal(1, Regex.Count(code, @"\bNetworkPolicyEnforcer\b"));
        Assert.Equal(0, Regex.Count(code, @"\bSandboxRuntimeServices\b"));

        string single = SourceTree.StripCommentsAndLiterals(
            "var a = $\"\"\"raw NetworkPolicyEnforcer {SandboxRuntimeServices} \"x\" \"\"\";",
            keepInterpolatedCode: true);
        Assert.Equal(0, Regex.Count(single, @"\bNetworkPolicyEnforcer\b"));
        Assert.Equal(1, Regex.Count(single, @"\bSandboxRuntimeServices\b"));

        string doubled = SourceTree.StripCommentsAndLiterals(
            "var a = $$\"\"\"{x} {{ActivatorUtilities}} {{{Activator}}} \"\"\"; var b = Real;",
            keepInterpolatedCode: true);
        Assert.Equal(1, Regex.Count(doubled, @"\bActivatorUtilities\b"));
        Assert.Equal(1, Regex.Count(doubled, @"\bActivator\b"));
        Assert.Equal(0, Regex.Count(doubled, @"\bx\b"));
        Assert.Equal(1, Regex.Count(doubled, @"\bReal\b"));
    }

    [Fact]
    public void AppProjectCompilesOnlySourcesInsideTheAppFolder()
    {
        string root = SourceTree.Root();
        string[] files =
        [
            Path.Combine(root, "src", "PodWin.App", "PodWin.App.csproj"),
            Path.Combine(root, "Directory.Build.props"),
            Path.Combine(root, "Directory.Build.targets"),
            Path.Combine(root, "src", "Directory.Build.props"),
            Path.Combine(root, "src", "Directory.Build.targets"),
            Path.Combine(root, "src", "PodWin.App", "Directory.Build.props"),
            Path.Combine(root, "src", "PodWin.App", "Directory.Build.targets")
        ];
        Assert.Contains(files, File.Exists);
        var offenders = new List<string>();
        foreach (string file in files.Where(File.Exists))
            foreach (Match match in Regex.Matches(
                File.ReadAllText(file), @"<Compile\s+(?:Include|Update)\s*=\s*""([^""]*)"""))
            {
                string value = match.Groups[1].Value;
                if (value.Contains("..") || value.Contains("$(") || Path.IsPathRooted(value) ||
                    value.StartsWith("obj", StringComparison.OrdinalIgnoreCase) ||
                    value.StartsWith("bin", StringComparison.OrdinalIgnoreCase))
                    offenders.Add($"{Path.GetRelativePath(root, file)}: {value}");
            }
        Assert.Empty(offenders);
    }

    public static TheoryData<string> UnsafeNetworkPolicyEnforcerCompositionMutations => new()
    {
        "R03-qualified-generic",
        "R04-replace-descriptor",
        "R05-add-descriptor",
        "R06-add-transient",
        "R07c-try-add-before-and-in-extension",
        "R09-other-composition-file",
        "R10-alias-receiver",
        "R13-wrapped-registration",
        "R14-interpolated-registration"
    };

    [Theory]
    [MemberData(nameof(UnsafeNetworkPolicyEnforcerCompositionMutations))]
    public void ProductionCompositionRejectsUnsafeNetworkEnforcerMutation(string mutation)
    {
        var sources = ReadAppCompositionSources();
        ApplyNetworkEnforcerMutation(sources, mutation);

        Assert.NotEmpty(FindUnexpectedNetworkEnforcerReferences(sources));
    }

    private static Dictionary<string, string> ReadAppCompositionSources()
    {
        string root = SourceTree.Root();
        string app = Path.Combine(root, "src", "PodWin.App");
        // obj and bin hold generated build output, not committed source.
        return Directory.EnumerateFiles(app, "*.cs", SearchOption.AllDirectories)
            .Where(path => !IsBuildOutput(Path.GetRelativePath(app, path)))
            .ToDictionary(
                path => Path.GetRelativePath(root, path),
                File.ReadAllText,
                StringComparer.OrdinalIgnoreCase);
    }

    private static void ApplyNetworkEnforcerMutation(
        Dictionary<string, string> sources, string mutation)
    {
        const string sandboxes = @"src\PodWin.App\AppServices.Sandboxes.cs";
        const string appServices = @"src\PodWin.App\AppServices.cs";
        const string extension = @"src\PodWin.App\AgentSandboxes\NetworkPolicyEnforcer.cs";
        const string insertBefore = "        services.AddSingleton<ISandboxTokenMeter, AbsentSandboxTokenMeter>();";
        string registration = mutation switch
        {
            "R03-qualified-generic" =>
                "        services.AddSingleton<PodWin.Core.ISandboxNetworkEnforcer>(_ => null!);",
            "R04-replace-descriptor" =>
                "        ServiceCollectionDescriptorExtensions.Replace(services, " +
                    "ServiceDescriptor.Singleton<ISandboxNetworkEnforcer>(_ => null!));",
            "R05-add-descriptor" =>
                "        services.Add(ServiceDescriptor.Singleton<ISandboxNetworkEnforcer>(_ => null!));",
            "R06-add-transient" =>
                "        services.AddTransient<ISandboxNetworkEnforcer>(_ => null!);",
            "R10-alias-receiver" =>
                "        var registrations = services;\n" +
                "        registrations.AddSingleton<ISandboxNetworkEnforcer>(_ => null!);",
            "R14-interpolated-registration" =>
                "        _ = $\"{services.AddSingleton<ISandboxNetworkEnforcer>(_ => null!)}\";",
            "R13-wrapped-registration" =>
                "        services\n" +
                "            .AddSingleton<ISandboxNetworkEnforcer>(_ => null!);",
            "R07c-try-add-before-and-in-extension" or "R09-other-composition-file" => "",
            _ => throw new ArgumentOutOfRangeException(nameof(mutation), mutation, null)
        };

        if (mutation == "R07c-try-add-before-and-in-extension")
        {
            ReplaceOnce(
                sources, sandboxes, insertBefore,
                "        services.TryAddSingleton<ISandboxNetworkEnforcer>(_ => null!);\n" +
                insertBefore);
            ReplaceOnce(
                sources, extension, "services.AddSingleton<ISandboxNetworkEnforcer>",
                "services.TryAddSingleton<ISandboxNetworkEnforcer>");
            return;
        }

        if (mutation == "R09-other-composition-file")
        {
            const string after = "        services.AddSandboxServices(storagePaths);";
            ReplaceOnce(
                sources, appServices, after,
                after + "\n        services.AddSingleton<ISandboxNetworkEnforcer>(_ => null!);");
            return;
        }

        ReplaceOnce(sources, sandboxes, insertBefore, registration + "\n" + insertBefore);
    }

    private static void ReplaceOnce(
        Dictionary<string, string> sources, string path, string oldValue, string newValue)
    {
        Assert.True(sources.TryGetValue(path, out string? source), $"Missing app source: {path}");
        int first = source.IndexOf(oldValue, StringComparison.Ordinal);
        Assert.True(first >= 0, $"{path}: mutation anchor was not found: {oldValue}");
        Assert.Equal(-1, source.IndexOf(oldValue, first + oldValue.Length, StringComparison.Ordinal));
        sources[path] = source[..first] + newValue + source[(first + oldValue.Length)..];
    }

    private static List<string> FindUnexpectedNetworkEnforcerReferences(
        Dictionary<string, string> sources)
    {
        const string extensionPath = @"src\PodWin.App\AgentSandboxes\NetworkPolicyEnforcer.cs";
        var allowed = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase)
        {
            [extensionPath] = [
                "internal sealed class NetworkPolicyEnforcer : ISandboxNetworkEnforcer",
                "return services.AddSingleton<ISandboxNetworkEnforcer>("
            ]
        };
        var unexpected = new List<string>();
        var allowedOccurrences = new Dictionary<string, int>(StringComparer.Ordinal);
        var extensionCalls = 0;
        foreach (var (path, raw) in sources)
        {
            string code = SourceTree.StripCommentsAndLiterals(raw, keepInterpolatedCode: true);
            extensionCalls += Regex.Count(
                code, @"\bservices\s*\.\s*AddSandboxNetworkPolicyEnforcer\s*\(");
            string[] lines = code.ReplaceLineEndings("\n").Split('\n');
            for (var index = 0; index < lines.Length; index++)
            {
                if (Regex.Count(lines[index], @"\bISandboxNetworkEnforcer\b") == 0)
                    continue;

                string line = Regex.Replace(lines[index].Trim(), @"\s+", " ");
                if (allowed.TryGetValue(path, out var allowedLines) &&
                    allowedLines.Contains(line))
                {
                    string key = $"{path}|{line}";
                    allowedOccurrences.TryGetValue(key, out var count);
                    allowedOccurrences[key] = count + 1;
                    continue;
                }

                unexpected.Add($"{path}:{index + 1}: {line}");
            }
        }

        foreach (var (path, lines) in allowed)
            foreach (string line in lines)
                if (!allowedOccurrences.TryGetValue($"{path}|{line}", out var count) || count != 1)
                    unexpected.Add($"{path}: expected one allowed reference: {line}");
        if (extensionCalls != 1)
            unexpected.Add($"Expected one gated extension call; found {extensionCalls}.");

        return unexpected;
    }

    private const string enforcerPath = @"src\PodWin.App\AgentSandboxes\NetworkPolicyEnforcer.cs";

    // Exact per-file allowlist of identifier tokens, counted after comments and literals are
    // stripped (interpolation-hole code is kept). A token not listed for a file must appear
    // zero times there, so every construction syntax (new T(), target-typed new, aliases,
    // generic arguments, typeof, nameof, ActivatorUtilities) needs the type name and fails.
    // Reflection routes that build a type without naming it are banned the same way.
    // Residual risk (a ban list cannot be complete): instance-based reflection that never
    // names the type (for example swapping a descriptor found by its ServiceType, or
    // rewriting a private field of a resolved instance through APIs outside the list) and
    // by-literal-name lookups, since literals are stripped before counting. The banned list
    // closes the known routes only; the behavioral test that the production composition
    // binds availability to the egress gate protects AddSandboxServices, but the full
    // AppServices composition is not behaviorally exercised. Any new System.Reflection or
    // Activator-style use in the App needs a manual review.
    // The compile-item check below limits the scan to the sources MSBuild compiles.
    private static readonly Dictionary<string, Dictionary<string, int>> allowedTokens = new()
    {
        ["NetworkPolicyEnforcer"] = new(StringComparer.OrdinalIgnoreCase) { [enforcerPath] = 4 },
        ["SandboxRuntimeServices"] = new(StringComparer.OrdinalIgnoreCase)
        {
            [@"src\PodWin.App\AppServices.Sandboxes.cs"] = 2
        },
        ["ActivatorUtilities"] = new(),
        ["Activator"] = new(),
        ["CreateInstance"] = new(),
        ["GetUninitializedObject"] = new(),
        ["GetConstructor"] = new(),
        ["GetConstructors"] = new(),
        ["ConstructorInfo"] = new(),
        ["MakeGenericType"] = new(),
        ["GetTypes"] = new(),
        ["GetExportedTypes"] = new(),
        ["GetAssemblies"] = new(),
        ["GetEntryAssembly"] = new(),
        ["GetExecutingAssembly"] = new(),
        ["GetCallingAssembly"] = new(),
        ["FindTypes"] = new(),
        ["InvokeMember"] = new(),
        ["GetMember"] = new(),
        ["GetMembers"] = new(),
        ["DefinedTypes"] = new(),
        ["DeclaredConstructors"] = new(),
        ["AssemblyLoadContext"] = new(),
        ["Module"] = new(),
        ["BindingFlags"] = new(),
        ["DispatchProxy"] = new(),
        ["GetTypeArray"] = new(),
        ["GetRuntimeFields"] = new(),
        ["GetRuntimeMethods"] = new(),
        ["GetRuntimeProperties"] = new(),
        ["GetField"] = new(),
        ["GetFields"] = new(),
        ["TypeBuilder"] = new(),
        ["AssemblyBuilder"] = new(),
        ["UnsafeAccessor"] = new(),
        ["dynamic"] = new(),
        ["GetType"] = new(StringComparer.OrdinalIgnoreCase)
        {
            [@"src\PodWin.App\Program.cs"] = 2,
            // The crash record of the UI smoke build reads the name of an exception's type. The product doesn't compile it.
            [@"src\PodWin.App\NativeSmokeCrashRecord.cs"] = 2
        },
        ["Assembly"] = new(StringComparer.OrdinalIgnoreCase)
        {
            [@"src\PodWin.App\AboutSection.xaml.cs"] = 1,
            [@"src\PodWin.App\MainWindow.xaml.cs"] = 1,
            // The unpackaged UI smoke build reports its assembly version instead of calling Package.Current.
            [@"src\PodWin.App\StorePackage.cs"] = 1,
            [@"src\PodWin.App\DirectUpdates\VelopackUpdateBackend.cs"] = 2
        },
        ["AppDomain"] = new(StringComparer.OrdinalIgnoreCase) { [@"src\PodWin.App\Program.cs"] = 1 }
    };

    private static List<string> FindUnexpectedTokenUsages(
        Dictionary<string, string> sources, Dictionary<string, string> xamlSources)
    {
        var unexpected = new List<string>();
        foreach (var (path, raw) in sources)
        {
            string code = SourceTree.StripCommentsAndLiterals(raw, keepInterpolatedCode: true);
            if (code.Any(c => c > 127 || char.GetUnicodeCategory(c) == UnicodeCategory.Format))
                unexpected.Add($"{path}: non-ASCII or format character in code; identifiers could be disguised.");
            if (code.Contains('\\'))
                unexpected.Add($"{path}: backslash in code; a unicode-escaped identifier could be disguised.");
            foreach (var (token, perFile) in allowedTokens)
            {
                int found = Regex.Count(code, $@"\b{token}\b");
                perFile.TryGetValue(path, out int allowed);
                if (found != allowed)
                    unexpected.Add($"{path}: token '{token}' expected {allowed} time(s), found {found}.");
            }
        }

        foreach (var (token, perFile) in allowedTokens)
            foreach (var (path, count) in perFile)
                if (count > 0 && !sources.ContainsKey(path))
                    unexpected.Add($"{path}: allowlisted file for '{token}' is missing.");

        foreach (var (path, xaml) in xamlSources)
            foreach (string token in new[] { "NetworkPolicyEnforcer", "SandboxRuntimeServices" })
                if (Regex.IsMatch(xaml, $@"\b{token}\b"))
                    unexpected.Add($"{path}: XAML must not reference '{token}'.");
        return unexpected;
    }

    private static bool IsBuildOutput(string relativeToApp) =>
        relativeToApp.Split(Path.DirectorySeparatorChar)[0] is "obj" or "bin";

    private static Dictionary<string, string> ReadAppXamlSources()
    {
        string root = SourceTree.Root();
        string app = Path.Combine(root, "src", "PodWin.App");
        // obj and bin hold generated build output, not committed source.
        return Directory.EnumerateFiles(app, "*.xaml", SearchOption.AllDirectories)
            .Where(path => !IsBuildOutput(Path.GetRelativePath(app, path)))
            .ToDictionary(
                path => Path.GetRelativePath(root, path),
                File.ReadAllText,
                StringComparer.OrdinalIgnoreCase);
    }
    private static SandboxEgressLease CreateEgressLease(NetworkPolicy policy) =>
        new(policy, new EgressServices(
            new RecordingResolver(),
            new RecordingConnector(),
            new RecordingLocalAddresses(),
            TimeProvider.System));

    private sealed class RecordingLease : ISandboxNetworkEnforcementLease
    {
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class RefusingCompositionAuthorizer : ISandboxAuthorizer
    {
        public Task<ISandboxAuthorizationLease?> AuthorizeAsync(
            SandboxOperation operation,
            SandboxConfig config,
            Guid id,
            System.Collections.Immutable.ImmutableArray<string> argv,
            CancellationToken token) => Task.FromResult<ISandboxAuthorizationLease?>(null);
    }

    private sealed class AbsentCompositionTokenMeter : ISandboxTokenMeter
    {
        public Task<long?> MeasureAsync(Guid id, CancellationToken token) =>
            Task.FromResult<long?>(null);
    }

    private sealed class UnavailableCompositionReclaimer : ISandboxReclaimer
    {
        public Task<ReclamationOutcome> ReclaimAsync(Guid id, CancellationToken token) =>
            Task.FromResult(new ReclamationOutcome(
                false, null, ReclamationOutcome.CapabilityUnavailable));
    }

    private sealed class RecordingResolver : IEgressResolver
    {
        public Task<IReadOnlyList<IPAddress>> ResolveAsync(
            string host,
            CancellationToken token) =>
            throw new NotSupportedException();
    }

    private sealed class RecordingConnector : IEgressConnector
    {
        public Task<Stream> ConnectAsync(
            IPEndPoint endpoint,
            CancellationToken token) =>
            throw new NotSupportedException();
    }

    private sealed class RecordingLocalAddresses : ILocalAddressSource
    {
        public IReadOnlyCollection<IPAddress> GetLocalAddresses() =>
            throw new NotSupportedException();
    }

    private sealed class RefusingCommandRunner : ICommandRunner
    {
        public Task<CommandResult> RunAsync(
            IReadOnlyList<string> arguments, CancellationToken token) =>
            Task.FromException<CommandResult>(
                new InvalidOperationException("The composition guard must not run a command."));
    }
}

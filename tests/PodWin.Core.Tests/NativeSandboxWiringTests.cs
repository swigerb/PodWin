using PodWin.App.AgentSandboxes;
using PodWin.Core;
using PodWin.Core.Contracts;

namespace PodWin.Core.Tests;

public class NativeSandboxWiringTests
{
    [Fact]
    public void Step4LegacyRefusalKindsStayInsideTheNonPreStorageBranchSourceOnly()
    {
        var text = ReadRepoFile(
            "src", "PodWin.App", "AgentSandboxes", "SdkSandboxOwner.cs");
        var throwIndex = text.IndexOf("private static void ThrowUnavailable(", StringComparison.Ordinal);
        Assert.True(throwIndex >= 0, "Missing ThrowUnavailable.");
        var nonPreStorageIndex = text.IndexOf("if (!preStorage)", throwIndex, StringComparison.Ordinal);
        Assert.True(nonPreStorageIndex >= 0, "Missing the non-pre-storage branch.");
        var flaggedIndex = text.IndexOf(
            "throw new SandboxCapabilityUnavailableException(message)",
            nonPreStorageIndex, StringComparison.Ordinal);
        Assert.True(flaggedIndex >= 0, "Missing the flagged refusal construction.");
        var notSupportedIndex = text.IndexOf("new NotSupportedException(message)", nonPreStorageIndex, StringComparison.Ordinal);
        var invalidOperationIndex = text.IndexOf("new InvalidOperationException(message)", nonPreStorageIndex, StringComparison.Ordinal);
        Assert.True(notSupportedIndex >= 0 && notSupportedIndex < flaggedIndex,
            "NotSupportedException must stay inside the non-pre-storage branch.");
        Assert.True(invalidOperationIndex >= 0 && invalidOperationIndex < flaggedIndex,
            "InvalidOperationException must stay inside the non-pre-storage branch.");
        Assert.True(flaggedIndex > invalidOperationIndex,
            "SandboxCapabilityUnavailableException must appear only after the legacy branch.");
    }

    [Fact]
    public void SdkRelayProcessNeverUsesPartialOrAsStreamForRead()
    {
        string text = ReadRepoFile(
            "src", "PodWin.App", "AgentSandboxes", "SdkRelayProcess.cs");

        Assert.Contains("InputStreamOptions.None", text);
        Assert.DoesNotContain("InputStreamOptions.Partial", text);
        Assert.DoesNotContain("ReadAhead", text);
        Assert.DoesNotContain("AsStreamForRead", text);
        Assert.Contains(".WriteAsync(", text);
        Assert.Contains(".FlushAsync(", text);
    }

    [Fact]
    public void SdkAdapterRelayProcessUsesStreamModeAndStdin()
    {
        string text = ReadRepoFile(
            "src", "PodWin.App", "AgentSandboxes", "SdkNativeSandbox.cs")
            .ReplaceLineEndings("\n");
        string compact = text.Replace(" ", "", StringComparison.Ordinal);

        Assert.Equal(
            1, text.Split("ProcessOutputMode.Stream", StringSplitOptions.None).Length - 1);
        Assert.Equal(
            1, compact.Split(
                "EnableStandardInput=true", StringSplitOptions.None).Length - 1);
        Assert.Contains("CreateRelayProcess(", text);
        Assert.DoesNotContain("process.Signal(", text);
        Assert.DoesNotContain("new List<string> { \"kill\" }", text);
        Assert.DoesNotContain("[\"pkill\"", text);
    }

    [Fact]
    public void NetworkDisabledIsAlwaysTrue()
    {
        foreach (string file in Directory.EnumerateFiles(
                     RepoDirectory("src"), "*.cs", SearchOption.AllDirectories))
        {
            string text = File.ReadAllText(file);
            Assert.DoesNotContain(
                "networkDisabled: false", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void EgressAdaptersAreDeniedByTheNativeSmokePayloadGate()
    {
        string direct = ReadRepoFile(
            "tools", "Test-UiSmokePayload.ps1");
        string mutation = ReadRepoFile(
            "tools", "Test-UiSmokePayloadGate.ps1");
        foreach (string name in new[]
                 {
                     "SdkRelayProcess", "SystemEgressResolver",
                     "SocketEgressConnector", "SystemLocalAddressSource"
                 })
        {
            Assert.Contains($"'{name}'", direct);
            Assert.Contains($"'{name}'", mutation);
        }
    }

    [Fact]
    public void NativeSmokePayloadGateInventoryMatchesDirectDenylistAndRequiredMinimum()
    {
        string direct = ReadRepoFile(
            "tools", "Test-UiSmokePayload.ps1").ReplaceLineEndings("\n");
        string mutation = ReadRepoFile(
            "tools", "Test-UiSmokePayloadGate.ps1").ReplaceLineEndings("\n");
        var directList = Assert.Single(System.Text.RegularExpressions.Regex.Matches(
            direct,
            @"(?s)foreach\s*\(\$type\s+in\s+(?<list>'CommandRunner'.*?)\)\s*\{\s*if\s*\(\$types -ccontains \$type\)"));
        var mutationList = Assert.Single(System.Text.RegularExpressions.Regex.Matches(
            mutation,
            @"(?ms)^\s*\$requiredAdapters\s*=\s*(?<list>.*?)(?=^\s*\$independentRequiredAdapters\s*=)"));
        var independentList = Assert.Single(System.Text.RegularExpressions.Regex.Matches(
            mutation,
            @"(?ms)^\s*\$independentRequiredAdapters\s*=\s*(?<list>.*?)(?=^\s*\$adapters\s*=)"));

        Assert.Equal(
            QuotedNames(directList.Groups["list"].Value),
            QuotedNames(mutationList.Groups["list"].Value));
        Assert.Equal(
            QuotedNames(directList.Groups["list"].Value),
            QuotedNames(independentList.Groups["list"].Value));
        var required = new[]
        {
            "CommandRunner", "SdkSessionOwnerFactory", "SdkOrdinaryRunNativeSession",
            "SdkOrdinaryRunNativeContainer", "PrivateSessionStorage",
            "JsonSettingsStore", "VelopackUpdateBackend", "VerifiedUpdateSource",
            "VerifiedUpdateManager", "VelopackApp", "SdkPrerequisiteProbe",
            "RuntimePrerequisites", "WslcService", "AgentMcpHost",
            "AgentMcpController", "WslcSandboxManager", "SdkSandboxOwnerFactory", "SdkRelayProcess",
            "SystemEgressResolver", "SocketEgressConnector", "SystemLocalAddressSource",
            "NetworkPolicyEnforcer", "VhdxReclaimer", "RetainedSandboxStore", "WindowsContainerShellLauncher"
        };
        var directNames = QuotedNames(directList.Groups["list"].Value);
        var mutationNames = QuotedNames(mutationList.Groups["list"].Value);
        foreach (var name in required)
        {
            Assert.Contains(name, directNames);
            Assert.Contains(name, mutationNames);
        }
        Assert.Contains("'artifacts\\ui-smoke-payload-gate'", mutation);
        Assert.DoesNotContain("[IO.Path]::GetTempPath()", mutation);
    }

    [Fact]
    public void NativeSmokePayloadWiresOnlyFakeSandboxAdapters()
    {
        string appServices = ReadRepoFile(
            "src", "PodWin.App", "AppServices.cs").ReplaceLineEndings("\n");
        var smokeBlock = Assert.Single(
            System.Text.RegularExpressions.Regex.Matches(
                appServices,
                @"(?s)#if\s+!PODWIN_UI_SMOKE.*?#else(?<block>.*?)#endif"));
        string block = smokeBlock.Groups["block"].Value;

        Assert.Contains(
            "p.GetRequiredService<NativeSmokeSandboxServices>()", block);
        Assert.Contains("Core.Contracts.ISandboxManager", block);
        Assert.Contains("IAgentMcpController", block);
        Assert.Contains("IAgentSandboxDispatcher", block);
        Assert.Contains("IRetainedSandboxStore", block);
        Assert.DoesNotContain("WslcSandboxManager", block);
        Assert.DoesNotContain("WslcClient", block);
        Assert.DoesNotContain("WinUiSandboxDispatcher", block);
        Assert.DoesNotContain("SdkSandboxOwnerFactory", block);
        Assert.DoesNotContain("SdkNativeSandbox", block);
        Assert.DoesNotContain("SdkOrdinaryRunNativeSession", block);
        Assert.DoesNotContain("SdkSessionOwnerFactory", block);
        Assert.DoesNotContain("SdkOrdinaryContainerRunner", block);
        Assert.DoesNotContain("IContainerRunOwner", block);
        Assert.DoesNotContain("OrdinaryRunRelease", block);
    }

    // The gate changes these places of the sources and builds the result. When a change of the sources moved one of them, only
    // the CI noticed, after twenty minutes.
    [Fact]
    public void EveryPlaceThatThePayloadGateMutatesIsInTheSourcesOnce()
    {
        string gate = ReadRepoFile("tools", "Test-UiSmokePayloadGate.ps1").ReplaceLineEndings("\n");
        string boundary = string.Join('\n', QuotedNames(Assert.Single(System.Text.RegularExpressions.Regex.Matches(
            gate, @"(?s)\$dispatchBoundary = @\((?<list>.*?)\n    \) -join \$lineEnding")).Groups["list"].Value));
        string appServices = ReadRepoFile("src", "PodWin.App", "AppServices.cs").ReplaceLineEndings("\n");
        string program = ReadRepoFile("src", "PodWin.App", "Program.cs").ReplaceLineEndings("\n");

        Assert.EndsWith("\n#endif", boundary, StringComparison.Ordinal);
        Assert.Contains("-OldText $dispatchBoundary `", gate, StringComparison.Ordinal);
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Count(appServices, System.Text.RegularExpressions.Regex.Escape(boundary)));
        Assert.Contains("-OldText \"internal static class Program$lineEnding{\" `", gate, StringComparison.Ordinal);
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Count(program, @"internal static class Program\n\{"));
    }

    // Every hosted journey starts with this gate. It once refused the real source, because it found the name of the real
    // compactor inside the name of its interface, and no test had run the gate's own list over the real registrations.
    [Fact]
    public void ThePayloadGateAcceptsTheRealRegistrationsAndFindsARealAdapterAmongThem()
    {
        string gate = ReadRepoFile("tools", "Test-UiSmokePayload.ps1").ReplaceLineEndings("\n");
        string appServices = ReadRepoFile("src", "PodWin.App", "AppServices.cs").ReplaceLineEndings("\n");
        string block = Assert.Single(System.Text.RegularExpressions.Regex.Matches(
            appServices, @"(?s)#if\s+!PODWIN_UI_SMOKE.*?#else(?<block>.*?)#endif")).Groups["block"].Value;
        var realTypes = QuotedNames(Assert.Single(System.Text.RegularExpressions.Regex.Matches(
            gate, @"(?s)foreach \(\$realType in (?<list>.*?)\) \{")).Groups["list"].Value);
        string required = Assert.Single(System.Text.RegularExpressions.Regex.Matches(
            gate, @"(?s)\$requiredRegistrations = @\((?<list>.*?)\n        \)")).Groups["list"].Value;
        Assert.Contains("if ($block -cmatch ('(?<![A-Za-z0-9_])' + [regex]::Escape($realType))) {", gate, StringComparison.Ordinal);

        Assert.Contains("VirtualDiskCompactor", realTypes);
        Assert.All(realTypes, name => Assert.False(Finds(block, name), $"The gate refuses the real registrations: {name}"));
        Assert.All(realTypes, name => Assert.True(Finds($"{block}\n        services.AddSingleton(new {name}());", name)));
        foreach (string registration in required.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            Assert.Contains(registration.TrimEnd(',').Trim('\''), block, StringComparison.Ordinal);

        static bool Finds(string text, string name) => System.Text.RegularExpressions.Regex.IsMatch(
            text, "(?<![A-Za-z0-9_])" + System.Text.RegularExpressions.Regex.Escape(name));
    }

    // Deliberate inversion of the S5 pin that the smoke payload has no IContainerRunOwner: the synthetic owner
    // now lives in NativeSmokeRuntime.cs, which only the NativeSmoke configuration compiles.
    [Fact]
    public void NativeSmokeRunOwnerIsSyntheticQualifiedAndNeverTouchesProductionOrSdkTypes()
    {
        string smoke = ReadRepoFile("src", "PodWin.App", "NativeSmokeRuntime.cs").ReplaceLineEndings("\n");

        Assert.Contains(
            "private sealed class OwnedOwner(NativeSmokeRuntime fixture) : ISessionOwner, IImagePullOwner, IContainerRunOwner, IImageLoadOwner",
            smoke);
        Assert.Contains("OrdinaryContainerRunExecutor.RunAsync(", smoke);
        Assert.Contains("OrdinaryRunQualification.Qualified", smoke);
        Assert.DoesNotContain("OrdinaryRunRelease", smoke);
        Assert.DoesNotContain("SdkOrdinaryContainerRunner", smoke);
        Assert.DoesNotContain("SdkOrdinaryRunNativeSession", smoke);
        Assert.DoesNotContain("SdkSessionOwnerFactory", smoke);
        Assert.DoesNotContain("OrdinaryRunQualification.NotQualified", smoke);
        Assert.DoesNotContain("new OrdinaryContainerRunResult(", smoke);
        Assert.DoesNotContain("new(OrdinaryContainerRunOutcome", smoke);
        Assert.DoesNotContain("OrdinaryContainerRunOutcome", smoke);
        Assert.DoesNotContain("Environment.OSVersion", smoke);
    }

    [Fact]
    public void RunCapabilityContextOverrideIsSmokeOnlyAndConfinedToTheRunViewModel()
    {
        string window = ReadRepoFile("src", "PodWin.App", "MainWindow.xaml.cs").ReplaceLineEndings("\n");
        int start = window.IndexOf("private ContainerRunViewModel CreateContainerRunViewModel(", StringComparison.Ordinal);
        int end = window.IndexOf("private async Task<ContainerRunFlowResult> RunContainerAsync(", start, StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start);
        string runViewModel = window[start..end];

        Assert.Matches(
            @"#if PODWIN_UI_SMOKE\n\s+var context = NativeSmokeRuntime\.Instance\.ContainerRunCapabilityContext\(AppServices\.DistributionChannel\);\n#else\n\s+var context = ContainerCapabilityContext\(\);\n#endif\n[\s\S]*?\n\s+return new\(strings, row\.Image, target, context, isAvailable, reason, form\);",
            runViewModel);
        // The real folder picker needs the window, so the window supplies it. The smoke build gets a fake from the services.
        Assert.Matches(@"#if !PODWIN_UI_SMOKE\n\s+FolderPicker = new WindowRunFolderPicker\(\(\) => AppWindow\.Id\)\n#endif", runViewModel);
        Assert.DoesNotContain("OrdinaryRunRelease", runViewModel);
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Count(window, @"ContainerRunCapabilityContext\("));
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Count(window, @"NativeSmokeRuntime\.Instance\.ContainerRunCapabilityContext\("));
    }

    [Fact]
    public void SdkOrdinaryRunAdapterAppliesTheFixedV1Settings()
    {
        string text = ReadRepoFile(
            "src", "PodWin.App", "SdkOrdinaryContainerRunner.cs").ReplaceLineEndings("\n");

        // The settings themselves are compared whole in SdkOrdinaryContainerSettingsTests. This pins that the
        // adapter builds them in that one place and creates exactly one container from them.
        Assert.Contains("SdkOrdinaryContainerSettings.Build(spec)", text);
        Assert.DoesNotContain("new ContainerSettings(", text);
        Assert.DoesNotContain("new ProcessSettings", text);
        Assert.Contains(
            "public void Start() => SdkRunCall.Invoke(container.Start, OrdinaryRunFailureCodes.OnStart)",
            text);
        Assert.Single(
            System.Text.RegularExpressions.Regex.Matches(
                text, @"Invoke\(container\.Start,"));
        Assert.Single(
            System.Text.RegularExpressions.Regex.Matches(
                text, @"session\.CreateContainer\(settings\)"));
    }

    [Fact]
    public void SdkOrdinaryRunAdapterTellsEachContainerWhetherItHasAFirstProcessAndReadsItsCodeOnlyThroughTheObservation()
    {
        string text = ReadRepoFile(
            "src", "PodWin.App", "SdkOrdinaryContainerRunner.cs").ReplaceLineEndings("\n");

        // The behavior is tested in SdkOrdinaryContainerObservationTests. This pins that both ways to get a container decide
        // it, which the missing default of the parameter forces, and that nothing reads the exit code around the observation.
        Assert.Contains("public SdkOrdinaryRunNativeContainer(Container container, bool hasInitProcess)", text);
        Assert.Contains("hasInitProcess: settings.InitProcess is not null", text);
        Assert.Contains("ProcessOutputMode.Discard), hasInitProcess: true)", text);
        Assert.Contains("SdkOrdinaryContainerObservation.From(", text);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(text, @"InitProcess\.ExitCode"));
    }

    [Fact]
    public void SdkOrdinaryRunAdapterMapsNativeFailuresWithoutMessageText()
    {
        string text = ReadRepoFile(
            "src", "PodWin.App", "SdkOrdinaryContainerRunner.cs");
        Assert.Contains(
            "throw new OrdinaryRunNativeException(classify(exception.HResult), exception.HResult, exception);",
            text);
        // The settings and the create fail apart, and each number is read for the step that it came from.
        Assert.Contains("SdkOrdinaryContainerSettings.Build(spec), static _ => OrdinaryContainerRunFailure.SettingsRefused)", text);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(text, @"OrdinaryRunFailureCodes\.OnCreate"));
        Assert.Contains("catch (OrdinaryRunNativeException)", text);
        Assert.Contains("public void Dispose() => SdkRunCall.Invoke(container.Dispose, OrdinaryRunFailureCodes.OnStart)", text);
        Assert.DoesNotContain("exception.Message", text);
        Assert.DoesNotContain("exception.ToString", text);
        Assert.DoesNotContain("Console.", text);

        string owner = ReadRepoFile(
            "src", "PodWin.App", "SdkSessionOwnerFactory.cs").ReplaceLineEndings("\n");
        Assert.Contains("catch (OrdinaryRunNativeException exception)", owner);
        Assert.Contains("null,\n                    null,\n                    exception.HResult", owner);
        Assert.DoesNotContain("exception.Message", owner);
        Assert.DoesNotContain("exception.ToString", owner);
        Assert.DoesNotContain("Console.", owner);
    }

    [Fact]
    public void SdkOrdinaryRunCapabilityEvaluationFailsClosedWithoutAFactoryDependency()
    {
        string text = ReadRepoFile(
            "src", "PodWin.App", "SdkOrdinaryContainerRunner.cs");
        Assert.Contains("private readonly Func<bool> isCapabilityAvailable", text);
        Assert.Contains("return isCapabilityAvailable();", text);
        Assert.Contains(
            "catch (Exception exception) when (exception is not OutOfMemoryException)",
            text);
        Assert.Contains("return false;", text);
        Assert.DoesNotContain("SdkSessionOwnerFactory", text);
        // The catch filter text also occurs in other catches, so pin this method as one unit.
        Assert.Contains(
            "    public bool IsCapabilityAvailable()\n" +
            "    {\n" +
            "        try\n" +
            "        {\n" +
            "            return isCapabilityAvailable();\n" +
            "        }\n" +
            "        catch (Exception exception) when (exception is not OutOfMemoryException)\n" +
            "        {\n" +
            "            return false;\n" +
            "        }\n" +
            "    }\n",
            text.ReplaceLineEndings("\n"));

        string owner = ReadRepoFile(
            "src", "PodWin.App", "SdkSessionOwnerFactory.cs").ReplaceLineEndings("\n");
        Assert.Contains(
            "() => IsCapabilityAvailable(\n" +
            "                    RuntimeOperation.ContainerCreateStartStopDelete,\n" +
            "                    channelCapabilities)",
            owner);
    }

    [Fact]
    public void SdkOrdinaryRunOwnerKeepsTheReleaseGateOnAWorkerThread()
    {
        string text = ReadRepoFile(
            "src", "PodWin.App", "SdkSessionOwnerFactory.cs").ReplaceLineEndings("\n");
        Assert.Contains(
            "private sealed class Owner : ISessionOwner, IImagePullOwner, IContainerRunOwner, IImageLoadOwner",
            text);
        Assert.Contains("Task.Run(", text);
        Assert.Contains("CancellationToken.None", text);
        Assert.Contains("OrdinaryRunRelease.Production", text);
        Assert.Equal(OrdinaryRunQualification.Qualified, OrdinaryRunRelease.Production);
        Assert.Contains("new SdkOrdinaryRunNativeSession(", text);
        Assert.DoesNotContain(
            "new SdkOrdinaryRunNativeSession(\n" +
            "                                session,\n" +
            "                                channelCapabilities)",
            text);
        Assert.Contains("TimeProvider.System", text);
        Assert.Contains("catch (OrdinaryRunNativeException exception)", text);
        Assert.Contains("OrdinaryContainerRunOutcome.Unknown", text);
        Assert.Contains("exception.Failure", text);
        Assert.Contains("exception.HResult", text);
    }

    [Fact]
    public void SdkOrdinaryRunAdapterIsExplicitlyExcludedFromNativeSmoke()
    {
        string project = ReadRepoFile("src", "PodWin.App", "PodWin.App.csproj");
        string gate = ReadRepoFile("tools", "Test-UiSmokePayloadGate.ps1");
        string direct = ReadRepoFile("tools", "Test-UiSmokePayload.ps1");
        var declaredTypes = System.Text.RegularExpressions.Regex.Matches(
            ReadRepoFile("src", "PodWin.App", "SdkOrdinaryContainerRunner.cs"),
            @"(?m)^internal sealed class (?<name>\w+)");
        var names = declaredTypes.Select(match => match.Groups["name"].Value).ToArray();

        Assert.Contains(
            "<Compile Remove=\"SdkOrdinaryContainerRunner.cs;SdkOrdinaryContainerSettings.cs;SdkOrdinaryContainerObservation.cs\" />",
            project);
        Assert.Contains(
            "-OldText '<Compile Remove=\"SdkOrdinaryContainerRunner.cs;SdkOrdinaryContainerSettings.cs;SdkOrdinaryContainerObservation.cs\" />'",
            gate);
        Assert.Equal(
            ["SdkOrdinaryRunNativeSession", "SdkOrdinaryRunNativeContainer"],
            names);
        foreach (string name in names)
        {
            Assert.Contains($"'{name}'", direct);
            Assert.Contains($"'{name}'", gate);
        }
    }

    [Fact]
    public void PayloadGateMutantsAreBuiltInAnIsolatedCopyNeverTheCallerTree()
    {
        string gate = ReadRepoFile("tools", "Test-UiSmokePayloadGate.ps1");

        Assert.DoesNotMatch(@"dotnet publish\s+'src\\", gate);
        Assert.Matches(@"\$sourcePath\s*=\s*Join-Path \$mutationRoot ", gate);
        Assert.Matches(@"dotnet publish \(Join-Path \$mutationRoot 'src\\PodWin\.App\\PodWin\.App\.csproj'\)", gate);
        Assert.DoesNotMatch(@"WriteAllBytes\(\$sourcePath", gate);
    }

    [Fact]
    public void PayloadGateFailsClosedWhenItChangesItsInputAssemblies()
    {
        string gate = ReadRepoFile("tools", "Test-UiSmokePayloadGate.ps1");

        Assert.Contains("Get-FileHash -LiteralPath $inputPath -Algorithm SHA256", gate);
        Assert.Matches(@"throw ""Gate changed its input assembly: \$inputPath", gate);
        Assert.Matches(@"\$SmokeAssembly,\s*\$ProductionAssembly", gate);
    }

    [Fact]
    public void OrdinaryRunAndSandboxRoutesStaySeparate()
    {
        string[] ordinaryFiles =
        [
            ReadRepoFile("src", "PodWin.App", "SdkOrdinaryContainerRunner.cs"),
            ReadRepoFile("src", "PodWin.Core", "OrdinaryContainerRun.cs"),
            ReadRepoFile("src", "PodWin.Core", "OrdinaryContainerRunExecutor.cs")
        ];
        foreach (string text in ordinaryFiles)
        {
            Assert.DoesNotContain("Sandbox", text);
            Assert.DoesNotContain("ISandboxNativeSession", text);
            Assert.DoesNotContain("AcquireHelperLeaseAsync", text);
            Assert.DoesNotContain("PodWin.App.AgentSandboxes", text);
            Assert.DoesNotContain("SdkNativeSandbox", text);
        }

        string sandbox = ReadRepoFile(
            "src", "PodWin.App", "AgentSandboxes", "SdkNativeSandbox.cs");
        Assert.DoesNotContain("IOrdinaryRunNativeSession", sandbox);
        Assert.DoesNotContain("OrdinaryNative", sandbox);
        Assert.DoesNotContain("OrdinaryContainerRun", sandbox);
    }

    [Fact]
    public void SdkOrdinaryRunListFailureLabelDispositionIsRecorded()
    {
        string text = ReadRepoFile(
            "src", "PodWin.App", "SdkOrdinaryContainerRunner.cs");
        Assert.Contains(
            "The executor records ListImages failures as Refused/Unclassified",
            text);
    }

    [Fact]
    public async Task DenyAllPolicyIsAdmittedWithADisposableLease()
    {
        var lease = await new NetworkPolicyEnforcer().EnforceAsync(new NetworkPolicy([]), default);
        Assert.NotNull(lease);
        await lease.DisposeAsync();
    }

    [Fact]
    public async Task NonEmptyAllowlistIsRefused()
    {
        await Assert.ThrowsAsync<SandboxCapabilityUnavailableException>(
            () => new NetworkPolicyEnforcer().EnforceAsync(new NetworkPolicy(["example.com"]), default));
    }

    [Fact]
    public async Task CanceledEnforcementIsRefused()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(
            () => new NetworkPolicyEnforcer().EnforceAsync(new NetworkPolicy([]), cts.Token));
    }

    [Fact]
    public void SdkAdapterCreatesOnlyNetworkDisabledContainersWithoutAShell()
    {
        var text = ReadRepoFile("src", "PodWin.App", "AgentSandboxes", "SdkNativeSandbox.cs");
        var runner = ReadRepoFile("src", "PodWin.Core", "SandboxCommandRunner.cs");
        Assert.Contains("ContainerNetworkingMode.None",
            ReadRepoFile("src", "PodWin.App", "AgentSandboxes", "SdkSandboxContainerSettings.cs"));
        Assert.Contains("ProcessOutputMode.Event", text);
        Assert.Contains("Signal.SIGKILL", text);
        Assert.DoesNotContain("process.Signal", text);
        Assert.DoesNotContain("process.Kill()", runner);
        Assert.Contains("TryRunKillAsync", runner);
        Assert.DoesNotContain("ContainerNetworkingMode.Bridged", text);
        Assert.DoesNotContain("\"/bin/sh\"", text);
        Assert.DoesNotContain("\"sh\"", text);
        Assert.DoesNotContain("\"-c\"", text);
        Assert.DoesNotContain("string.Join", text);
    }

    [Fact]
    public void SandboxContainerSetsEveryWindowsProxyVariableToEmptyThroughItsInitProcess()
    {
        var text = System.Text.RegularExpressions.Regex.Replace(
            ReadRepoFile("src", "PodWin.App", "AgentSandboxes", "SdkSandboxContainerSettings.cs"), @"\s+", " ");

        Assert.Contains(
            "InitProcess = new ProcessSettings { CommandLine = new List<string>(InitCommand), " +
            "OutputMode = ProcessOutputMode.Discard, EnableStandardInput = false, " +
            "EnvironmentVariables = new Dictionary<string, string>( " +
            "SandboxContainerEnvironment.ProxyFree, StringComparer.Ordinal) },",
            text);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(text, @"ContainerSettings Build\("));
        Assert.DoesNotContain("new ContainerSettings(",
            ReadRepoFile("src", "PodWin.App", "AgentSandboxes", "SdkNativeSandbox.cs"));
    }

    [Fact]
    public void SandboxSessionIsBuiltFromTheSettingsRecordAndNoAppFileNamesHostLoopback()
    {
        var owner = System.Text.RegularExpressions.Regex.Replace(
            ReadRepoFile("src", "PodWin.App", "AgentSandboxes", "SdkSandboxOwner.cs"), @"\s+", " ");

        Assert.Contains("var settings = SandboxSessionSettings.For(request);", owner);
        Assert.Contains(
            "new Session(new SessionSettings(request.Name, storagePath) { CpuCount = settings.CpuCount, " +
            "MemorySizeInMB = settings.MemorySizeInMB, Timeout = settings.BootTimeout, " +
            "EnableGpu = settings.EnableGpu }),",
            owner);
        foreach (var file in Directory.EnumerateFiles(
                     RepoDirectory("src", "PodWin.App"), "*.cs", SearchOption.AllDirectories)
                     .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") &&
                                    !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")))
            Assert.DoesNotContain("HostLoopback", File.ReadAllText(file), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SdkAdapterPullsCancelablyAndWaitsForTheNativePullToSettle()
    {
        var text = ReadRepoFile("src", "PodWin.App", "AgentSandboxes", "SdkNativeSandbox.cs");
        Assert.Contains("session.PullImageAsync(", text);
        Assert.Contains("ImagePullCompletion.WaitAsync(operation.AsTask(), operation.Cancel, token)", text);
        Assert.Contains("operation.Close()", text);
        Assert.DoesNotContain("session.PullImage(", text);
    }

    [Fact]
    public void SandboxFactoryChecksEveryNativeCapabilityBeforeAllocation()
    {
        var text = ReadRepoFile("src", "PodWin.App", "AgentSandboxes", "SdkSandboxOwner.cs");
        Assert.Contains("RuntimeCapabilities.EvaluateSandboxBeforeRuntimeRead", text);
        Assert.Contains("RuntimeCapabilities.EvaluateSandbox", text);
        Assert.DoesNotContain("RuntimeCapabilities.Evaluate(", text);
        var sessionIndex = text.IndexOf("new Session(", StringComparison.Ordinal);
        Assert.True(sessionIndex >= 0, "The factory must allocate a Session.");
        foreach (var operation in new[]
        {
            "RuntimeOperation.CreateStartEnvironment",
            "RuntimeOperation.PullImage",
            "RuntimeOperation.ContainerCreateStartStopDelete",
            "RuntimeOperation.NonTtyProcess",
        })
        {
            var index = text.IndexOf(operation, StringComparison.Ordinal);
            Assert.True(index >= 0, $"Missing {operation}.");
            Assert.True(index < sessionIndex, $"{operation} must be checked before Session allocation.");
        }
        var gateIndex = text.IndexOf("PreflightAfterStorage();", StringComparison.Ordinal);
        Assert.True(gateIndex >= 0 && gateIndex < sessionIndex,
            "Capability and channel preflight must precede Session allocation.");
        Assert.Contains("public void Preflight() => PreflightCore(preStorage: true);", text);
        Assert.Contains("private string PreflightAfterStorage() => PreflightCore(preStorage: false);", text);
        Assert.Contains(
            "IsPreStorageRefusal = true",
            text);
        Assert.Contains("UnavailableReasons = unavailableReasons", text);
        Assert.DoesNotContain("class SdkSandboxOwner ", text);
    }

    // Structural pin, not behavioral: SdkSandboxOwner is not compiled into this project and the
    // post-storage path needs the SDK. Callers see the arm only as the inner exception type or
    // HResult of SessionOwnerException.
    [Fact]
    public void PostStorageRefusalArmsMapChannelToNotSupportedAndCapabilityToInvalidOperationSourceOnly()
    {
        var text = System.Text.RegularExpressions.Regex.Replace(
            ReadRepoFile("src", "PodWin.App", "AgentSandboxes", "SdkSandboxOwner.cs"), @"\s+", " ");
        var channel = Segment(text,
            "if (!channelCapabilities.SupportsAgentSandboxes)", "var context = CapabilityContext();");
        Assert.Contains("ThrowUnavailable(", channel);
        Assert.Contains("postStorageChannelRefusal: true", channel);
        Assert.DoesNotContain("postStorageChannelRefusal: false", channel);
        var capability = Segment(text,
            "private static void RequireCapabilities(", "private static void ThrowUnavailable(");
        Assert.Contains("ThrowUnavailable(", capability);
        Assert.Contains("postStorageChannelRefusal: false", capability);
        Assert.DoesNotContain("postStorageChannelRefusal: true", capability);
        var arms = Segment(text,
            "private static void ThrowUnavailable(", "throw new SandboxCapabilityUnavailableException(message)");
        Assert.Contains(
            "if (!preStorage) throw postStorageChannelRefusal ? new NotSupportedException(message) "
            + ": new InvalidOperationException(message);",
            arms);
        foreach (var literal in new[]
        {
            "postStorageChannelRefusal: true", "postStorageChannelRefusal: false",
            "new NotSupportedException(", "new InvalidOperationException(",
        })
            Assert.True(
                System.Text.RegularExpressions.Regex.Count(
                    text, System.Text.RegularExpressions.Regex.Escape(literal)) == 1,
                $"{literal} must occur exactly once so no decoy or second throw site can hide an arm change.");
    }

    [Fact]
    public void PreStoragePassesThroughBothSandboxCapabilityGatesByMethodName()
    {
        var source = ReadRepoFile("src", "PodWin.App", "AgentSandboxes", "SdkSandboxOwner.cs");
        var core = Segment(source, "private string PreflightCore(bool preStorage)", "private static void ThrowUnavailable");
        var flatCore = System.Text.RegularExpressions.Regex.Replace(core, @"\s+", " ");
        Assert.Contains("PreflightCore(preStorage: true)", source);
        Assert.Contains("PreflightCore(preStorage: false)", source);
        Assert.Contains("RuntimeCapabilities.EvaluateSandboxBeforeRuntimeRead, preStorage);", flatCore);
        Assert.Contains("RuntimeCapabilities.EvaluateSandbox, preStorage);", flatCore);
        Assert.Contains("privileges.Evaluate, preStorage);", flatCore);
        Assert.Contains("preStorage, postStorageChannelRefusal: true);", flatCore);
        Assert.DoesNotContain("EvaluateSandboxBeforeRuntimeRead, true);", flatCore);
        Assert.DoesNotContain("EvaluateSandbox, true);", flatCore);
        Assert.Matches(@"ThrowUnavailable\(", core);
    }

    private static string Segment(string text, string start, string end)
    {
        var startIndex = text.IndexOf(start, StringComparison.Ordinal);
        Assert.True(startIndex >= 0, $"Missing '{start}'.");
        var endIndex = text.IndexOf(end, startIndex, StringComparison.Ordinal);
        Assert.True(endIndex >= 0, $"Missing '{end}' after '{start}'.");
        return text[startIndex..endIndex];
    }

    private static string ReadRepoFile(params string[] segments)
    {
        var relative = string.Join(Path.DirectorySeparatorChar, segments);
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, relative);
            if (File.Exists(candidate))
                return File.ReadAllText(candidate);
            directory = directory.Parent;
        }
        throw new FileNotFoundException($"Could not locate {relative} under {AppContext.BaseDirectory}.");
    }

    private static string[] QuotedNames(string source) =>
        [.. System.Text.RegularExpressions.Regex.Matches(source, @"'(?<name>[^']+)'")
            .Select(match => match.Groups["name"].Value)];

    private static string RepoDirectory(params string[] segments)
    {
        string relative = Path.Combine(segments);
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory);
             directory is not null; directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, relative);
            if (Directory.Exists(candidate))
                return candidate;
        }
        throw new DirectoryNotFoundException(relative);
    }
}

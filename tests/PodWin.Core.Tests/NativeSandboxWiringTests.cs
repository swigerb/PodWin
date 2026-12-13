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
            "CommandRunner", "SdkSessionOwnerFactory", "PrivateSessionStorage",
            "JsonSettingsStore", "VelopackUpdateBackend", "VerifiedUpdateSource",
            "VerifiedUpdateManager", "VelopackApp", "SdkPrerequisiteProbe",
            "RuntimePrerequisites", "WslcService", "AgentMcpHost",
            "AgentMcpController", "WslcSandboxManager", "SdkSandboxOwnerFactory", "SdkRelayProcess",
            "SystemEgressResolver", "SocketEgressConnector", "SystemLocalAddressSource",
            "NetworkPolicyEnforcer", "VhdxReclaimer", "RetainedSandboxStore"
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
        Assert.Contains("ContainerNetworkingMode.None", text);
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
        Assert.Contains("private void PreflightAfterStorage() => PreflightCore(preStorage: false);", text);
        Assert.Contains(
            "IsPreStorageRefusal = true",
            text);
        Assert.Contains("UnavailableReasons = unavailableReasons", text);
        Assert.DoesNotContain("class SdkSandboxOwner ", text);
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

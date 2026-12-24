using System.Text.RegularExpressions;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class NativeRuntimeSandboxRowTests
{
    private static readonly RuntimeCapabilityContext qualifiedHost =
        new(null, null, WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);

    private static EnvironmentViewModel Model(RuntimeChannel channel, string clientVersion = "3.0.4")
    {
        var model = new EnvironmentViewModel(LocalizationTests.English);
        model.ConfigureDiagnostics("1.2.3", channel, qualifiedHost with { Channel = channel });
        model.ApplyDiscovery(new(clientVersion, clientVersion, []));
        return model;
    }

    private static EnvironmentCapabilityRow Sandbox(EnvironmentViewModel model) =>
        model.Capabilities.Single(row => row.Summary.Action == EnvironmentCapabilityAction.AgentSandboxCreation);

    private static EnvironmentCapabilitySummary[] CliOnlyRows(EnvironmentViewModel model) =>
        model.Capabilities.Select(row => row.Summary)
            .Where(summary => summary.Action is
                EnvironmentCapabilityAction.DiscoveryInventory or EnvironmentCapabilityAction.Logs).ToArray();

    private static EnvironmentCapabilitySummary[] SdkOwnerRows(EnvironmentViewModel model) =>
        model.Capabilities.Select(row => row.Summary)
            .Where(summary => summary.Action is
                EnvironmentCapabilityAction.OwnedImagePull or
                EnvironmentCapabilityAction.OrdinaryContainerActions).ToArray();

    [Theory]
    [InlineData(RuntimeChannel.Direct)]
    [InlineData(RuntimeChannel.Store)]
    public void SandboxRowFollowsOnlyTheAppliedNativeVersionOnBothChannels(RuntimeChannel channel)
    {
        var model = Model(channel);
        var supportsSandboxes = new PodWinChannelCapabilities(channel).SupportsAgentSandboxes;
        var unobserved = Sandbox(model).Summary;
        Assert.Equal(supportsSandboxes ? EnvironmentCapabilityStatus.NotChecked : EnvironmentCapabilityStatus.NotQualified,
            unobserved.Status);

        model.ApplyNativeRuntime("3.0.4");
        Assert.Equal(supportsSandboxes ? EnvironmentCapabilityStatus.Supported : EnvironmentCapabilityStatus.NotQualified,
            Sandbox(model).Summary.Status);

        model.ApplyNativeRuntime("3.0.6");
        Assert.Equal(supportsSandboxes ? EnvironmentCapabilityReason.Reviewed
            : EnvironmentCapabilityReason.ChannelNotSupported, Sandbox(model).Summary.Reason);

        model.ApplyNativeRuntime(null);
        Assert.Equal(unobserved, Sandbox(model).Summary);
    }

    [Fact]
    public void RediscoveryClearsTheAppliedNativeVersion()
    {
        var model = Model(RuntimeChannel.Direct);
        model.ApplyNativeRuntime("3.0.4");
        model.ApplyDiscovery(null);
        model.ApplyDiscovery(new("3.0.4", "3.0.4", []));
        Assert.Equal(EnvironmentCapabilityStatus.NotChecked, Sandbox(model).Summary.Status);
    }

    [Theory]
    [InlineData(RuntimeChannel.Direct)]
    [InlineData(RuntimeChannel.Store)]
    public void NativeVersionNeverChangesTheCliOnlyRows(RuntimeChannel channel)
    {
        foreach (var native in new string?[] { null, "3.0.4", "3.0.6", "invalid" })
        {
            var model = Model(channel);
            var baseline = CliOnlyRows(model);
            model.ApplyNativeRuntime(native);
            Assert.Equal(baseline, CliOnlyRows(model));
        }
    }

    [Theory]
    [InlineData(RuntimeChannel.Direct)]
    [InlineData(RuntimeChannel.Store)]
    public void CliKnownWithoutNativeObservationLeavesSdkOwnerRowsUnobserved(RuntimeChannel channel)
    {
        var model = Model(channel);

        AssertSdkOwnerRows(model, EnvironmentCapabilityStatus.NotChecked,
            EnvironmentCapabilityReason.RuntimeNotObserved);
    }

    [Theory]
    [InlineData(RuntimeChannel.Direct)]
    [InlineData(RuntimeChannel.Store)]
    public void NewerNativeVersionQualifiesBothSdkOwnerRows(RuntimeChannel channel)
    {
        var model = Model(channel);

        model.ApplyNativeRuntime("3.0.6");

        Assert.Equal(EnvironmentCapabilityStatus.Supported, Sandbox(model).Summary.Status);
        Assert.Equal(EnvironmentCapabilityReason.Reviewed, Sandbox(model).Summary.Reason);
        var imagePull = model.Capabilities.Single(
            row => row.Summary.Action == EnvironmentCapabilityAction.OwnedImagePull);
        Assert.Equal(EnvironmentCapabilityStatus.NeedsConfirmedRunningOwner,
            imagePull.Summary.Status);
        Assert.Equal(EnvironmentCapabilityReason.RunningOwnerRequired,
            imagePull.Summary.Reason);
    }

    [Theory]
    [InlineData(RuntimeChannel.Direct, "invalidated")]
    [InlineData(RuntimeChannel.Store, "invalidated")]
    [InlineData(RuntimeChannel.Direct, "stale")]
    [InlineData(RuntimeChannel.Store, "stale")]
    [InlineData(RuntimeChannel.Direct, "failed")]
    [InlineData(RuntimeChannel.Store, "failed")]
    public void InvalidatedStaleOrFailedObservationDoesNotQualifySdkOwnerRows(
        RuntimeChannel channel, string observationState)
    {
        var environment = new RuntimeEnvironment("3.0.4", "3.0.4", []);
        var state = new NativeRuntimeObservationState();
        state.AdvanceNativeObservationGeneration();
        var observedGeneration = state.Generation;
        state.Accept(new(NativeRuntimeObservationStatus.Observed, observedGeneration,
            new("3.0.4", DateTimeOffset.UnixEpoch, channel, observedGeneration, environment.ClientVersion)));
        switch (observationState)
        {
            case "invalidated":
                state.Invalidate();
                break;
            case "stale":
                state.AdvanceNativeObservationGeneration();
                state.Accept(new(NativeRuntimeObservationStatus.Observed, observedGeneration,
                    new("3.0.4", DateTimeOffset.UnixEpoch, channel, observedGeneration, environment.ClientVersion)));
                break;
            case "failed":
                state.Accept(new(NativeRuntimeObservationStatus.Failed, state.Generation));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(observationState));
        }
        var model = Model(channel);

        model.ApplyNativeRuntime(state.VersionFor(environment, channel));

        AssertSdkOwnerRows(model, EnvironmentCapabilityStatus.NotChecked,
            EnvironmentCapabilityReason.RuntimeNotObserved);
    }

    [Theory]
    [InlineData(RuntimeChannel.Direct)]
    [InlineData(RuntimeChannel.Store)]
    public void RetainedObservedNativeVersionQualifiesBothSdkOwnerRows(RuntimeChannel channel)
    {
        var environment = new RuntimeEnvironment("3.0.4", "3.0.4", []);
        var state = new NativeRuntimeObservationState();
        state.AdvanceNativeObservationGeneration();
        state.Accept(new(NativeRuntimeObservationStatus.Observed, state.Generation,
            new("3.0.4", DateTimeOffset.UnixEpoch, channel, state.Generation, environment.ClientVersion)));
        var owner = new RuntimeSession(70, "PodWin");
        var model = Model(channel);
        model.ApplyDiscovery(environment with { Sessions = [owner] });
        model.ApplyNativeRuntime(state.VersionFor(environment, channel));
        model.ApplyInventory(owner, new([], [], DateTimeOffset.UnixEpoch), ContainerInventoryState.Ready);
        model.ApplySessionActions(
            new(owner.Name, true, ContainerInventoryState.Ready, null, true,
                PodWin.Core.SessionState.Running, SessionStatusOperation.None, false, false,
                false, false, true, true, true),
            "Retry discovery", true, owner);

        AssertSdkOwnerRows(model, EnvironmentCapabilityStatus.Supported,
            EnvironmentCapabilityReason.Reviewed);
    }

    [Theory]
    [InlineData(NativeRuntimeObservationStatus.Failed)]
    [InlineData(NativeRuntimeObservationStatus.TimedOut)]
    [InlineData(NativeRuntimeObservationStatus.Incomplete)]
    [InlineData(NativeRuntimeObservationStatus.ReadInProgress)]
    [InlineData(NativeRuntimeObservationStatus.NotAttempted)]
    public void UnobservedOutcomesUseTheExistingNotObservedRowWithoutRawText(NativeRuntimeObservationStatus status)
    {
        var state = new NativeRuntimeObservationState();
        state.AdvanceNativeObservationGeneration();
        var environment = new PodWin.Core.RuntimeEnvironment("3.0.4", "3.0.4", []);
        state.Accept(new(status, state.Generation));
        var model = Model(RuntimeChannel.Direct);
        model.ApplyNativeRuntime(state.VersionFor(environment, RuntimeChannel.Direct));

        var row = Sandbox(model);
        Assert.Equal(EnvironmentCapabilityStatus.NotChecked, row.Summary.Status);
        Assert.Equal(EnvironmentCapabilityReason.RuntimeNotObserved, row.Summary.Reason);
        Assert.Equal(LocalizationTests.English.GetString("EnvironmentCapabilityReasonNotObserved"), row.ReasonText);
    }

    [Theory]
    [InlineData(RuntimeChannel.Direct)]
    [InlineData(RuntimeChannel.Store)]
    public void CanceledObservationLeavesTheCompletedDiscoveryApplied(RuntimeChannel channel)
    {
        var model = Model(channel);
        var state = new NativeRuntimeObservationState();
        state.AdvanceNativeObservationGeneration();
        var observer = new NativeRuntimeObserver(new HangingProbe(), new PodWinChannelCapabilities(channel),
            new(26300, RuntimeArchitecture.X64, WslcSdk.PackageVersion), TimeProvider.System, TimeSpan.FromSeconds(5));
        using var canceled = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
        var environment = new PodWin.Core.RuntimeEnvironment("3.0.4", "3.0.4", []);

        Assert.ThrowsAny<OperationCanceledException>(() => observer.ObserveAsync(
            environment, state.Generation, canceled.Token).WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult());
        model.ApplyNativeRuntime(state.VersionFor(environment, channel));

        Assert.True(model.IsClientVersionMeasured);
        Assert.Equal(EnvironmentCapabilityStatus.NotChecked, Sandbox(model).Summary.Status);
        AssertSdkOwnerRows(model, EnvironmentCapabilityStatus.NotChecked,
            EnvironmentCapabilityReason.RuntimeNotObserved);
    }

    [Fact]
    public void ContainerActionContextUsesTheRetainedNativeObservation()
    {
        var source = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs");
        var start = source.IndexOf("private RuntimeCapabilityContext ContainerCapabilityContext()",
            StringComparison.Ordinal);
        Assert.InRange(start, 0, source.Length - 1);
        var end = source.IndexOf("\n    private ", start + 1, StringComparison.Ordinal);
        var method = end < 0 ? source[start..] : source[start..end];
        var releaseStart = method.IndexOf("#else", StringComparison.Ordinal) + "#else".Length;
        var releaseEnd = method.IndexOf("#endif", releaseStart, StringComparison.Ordinal);
        Assert.True(releaseStart >= "#else".Length && releaseEnd > releaseStart);
        var release = method[releaseStart..releaseEnd];

        Assert.Equal(
            "return new( viewModel.Environment?.ClientVersion, viewModel.NativeRuntime.VersionFor( viewModel.Environment, AppServices.DistributionChannel), WslcSdk.PackageVersion, Environment.OSVersion.Version.Build, HostArchitecture.Current(), AppServices.DistributionChannel);",
            Regex.Replace(release, @"\s+", " ").Trim());
    }

    [Fact]
    public void DiscoveryObservationFollowsReconcileAndAddsNoNoticeOrFailurePath()
    {
        var body = DiscoverBody();
        var reconcile = body.IndexOf("ReconcileConnectedSessionAfterDiscovery(environment)", StringComparison.Ordinal);
        var observe = body.IndexOf("ObserveNativeRuntimeAsync(token)", StringComparison.Ordinal);
        var accept = body.IndexOf("NativeRuntime.Accept(", StringComparison.Ordinal);
        var apply = body.IndexOf("ApplyNativeRuntime(", StringComparison.Ordinal);
        var end = body.IndexOf("}, discovery: true);", StringComparison.Ordinal);
        Assert.InRange(reconcile, 0, observe - 1);
        Assert.InRange(accept, observe + 1, apply - 1);
        Assert.InRange(apply, accept + 1, end - 1);

        var regionStart = body.IndexOf("var nativeOutcome = await viewModel.ObserveNativeRuntimeAsync(token);", StringComparison.Ordinal);
        Assert.InRange(regionStart, 0, body.Length - 1);
        const string lambdaEnd = "}, discovery: true);";
        var lambdaEndStart = body.IndexOf(lambdaEnd, regionStart, StringComparison.Ordinal);
        Assert.InRange(regionStart, 0, lambdaEndStart - 1);
        var region = body[regionStart..(lambdaEndStart + lambdaEnd.Length)];
        var normalizedRegion = Regex.Replace(region, @"\s+", " ").Trim();
        Assert.Equal(
            "var nativeOutcome = await viewModel.ObserveNativeRuntimeAsync(token); viewModel.NativeRuntime.Accept(nativeOutcome); viewModel.EnvironmentPage.ApplyNativeRuntime( viewModel.NativeRuntime.VersionFor(environment, AppServices.DistributionChannel)); UpdateControls(); }, discovery: true);",
            normalizedRegion);
        Assert.DoesNotContain("throw", normalizedRegion, StringComparison.Ordinal);
        Assert.DoesNotContain("return", normalizedRegion, StringComparison.Ordinal);
        Assert.DoesNotContain("catch", normalizedRegion, StringComparison.Ordinal);
        Assert.DoesNotContain("if ", normalizedRegion, StringComparison.Ordinal);

        Assert.Single(Regex.Matches(body, @"SetNotice\("));
        Assert.DoesNotContain("catch", body, StringComparison.Ordinal);
        Assert.DoesNotContain("FailDiscovery", body, StringComparison.Ordinal);
        Assert.Single(Regex.Matches(body, @"AdvanceNativeObservationGeneration\(\)"));
        Assert.Matches(@"AdvanceNativeObservationGeneration\(\);\s+viewModel\.Environment = null;", body);
        Assert.Contains("VersionFor(environment, AppServices.DistributionChannel)", body, StringComparison.Ordinal);
    }

    [Fact]
    public void SmokeProbeIsFixedFakeMatchingTheSmokeRuntimeAndNeverHostDerived()
    {
        var probe = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "PodWin.App", "NativeSmokeSdkPrerequisiteProbe.cs"));
        var runtime = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "PodWin.App", "NativeSmokeRuntime.cs"));
        var version = Regex.Match(probe, "RuntimeVersion = \"([^\"]+)\"").Groups[1].Value;
        Assert.Equal("3.0.4", version);
        Assert.Contains("private readonly string smokeClientVersion = containerShell ? \"3.1.0\" : newerWslc ? \"3.1.1\" : \"" +
            version + "\";", runtime, StringComparison.Ordinal);
        Assert.Contains("QualifiedWindowsBuild = 26300", probe, StringComparison.Ordinal);
        Assert.Contains("RuntimeArchitecture.X64", probe, StringComparison.Ordinal);
        foreach (var forbidden in new[] { "OSVersion", "RuntimeInformation", "HostArchitecture", "File.", "Registry", "Process" })
            Assert.DoesNotContain(forbidden, probe, StringComparison.Ordinal);

        var services = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "StartupSources", "AppServices.cs"));
        var smoke = services[services.IndexOf("#if PODWIN_UI_SMOKE\r\n        services.AddSingleton<ICommandRunner>", StringComparison.Ordinal)..];
        smoke = smoke[..smoke.IndexOf("#else", StringComparison.Ordinal)];
        Assert.Contains("NativeSmokeSdkPrerequisiteProbe", smoke, StringComparison.Ordinal);
        Assert.Contains("new NativeRuntimeObserver(", smoke, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"(?<![A-Za-z])SdkPrerequisiteProbe|OSVersion|HostArchitecture", smoke);
    }

    [Fact]
    public void SmokeProbeIsExcludedFromReleaseAndStore()
    {
        var project = System.Xml.Linq.XDocument.Load(Path.Combine(
            AppContext.BaseDirectory, "Contracts", "PodWin.App.csproj"));
        var exclusion = Assert.Single(project.Descendants("Compile"),
            element => (string?)element.Attribute("Remove") == "NativeSmokeSdkPrerequisiteProbe.cs");
        Assert.Equal("'$(Configuration)' != 'NativeSmoke'", (string?)exclusion.Parent!.Attribute("Condition"));
    }

    private static string DiscoverBody()
    {
        var source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ShellSource", "MainWindow.xaml.cs"));
        var start = source.IndexOf("private async Task DiscoverAsync()", StringComparison.Ordinal);
        return source[start..source.IndexOf("private bool ReconcileConnectedSessionAfterDiscovery", start, StringComparison.Ordinal)];
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, ".git")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    private static void AssertSdkOwnerRows(
        EnvironmentViewModel model,
        EnvironmentCapabilityStatus status,
        EnvironmentCapabilityReason reason)
    {
        var rows = SdkOwnerRows(model);
        Assert.Equal(2, rows.Length);
        Assert.All(rows, row =>
        {
            Assert.Equal(status, row.Status);
            Assert.Equal(reason, row.Reason);
        });
    }

    private sealed class HangingProbe : ISdkPrerequisiteProbe
    {
        public Task<SdkPrerequisiteSnapshot> ReadAsync(CancellationToken cancellationToken) =>
            new TaskCompletionSource<SdkPrerequisiteSnapshot>().Task;
    }
}

using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// Where the sandbox trial is on: one table of the PCs on which it passed on a real host, and the rule that reads it. The
// ARM64 code is complete. It stays off because the table has no ARM64 row, and a row is the one change that turns it on.
public sealed class HumanSandboxTrialGateTests
{
    private const string armOffText =
        "The sandbox trial hasn't been checked on ARM64 with Windows build 28000 yet.";

    public static TheoryData<RuntimeArchitecture, int, QualifiedPcReason> ProductionRows()
    {
        var data = new TheoryData<RuntimeArchitecture, int, QualifiedPcReason>();
        foreach (var (build, expected) in new[]
                 {
                     (22621, QualifiedPcReason.WindowsBuildNotQualified), (26099, QualifiedPcReason.WindowsBuildNotQualified),
                     // From the oldest row on, every build is on: the rows, the builds between them and the newer ones.
                     (26100, QualifiedPcReason.None), (26101, QualifiedPcReason.None),
                     (26199, QualifiedPcReason.None), (26200, QualifiedPcReason.None),
                     (26201, QualifiedPcReason.None), (26299, QualifiedPcReason.None),
                     (26300, QualifiedPcReason.None),
                     (26301, QualifiedPcReason.None), (26400, QualifiedPcReason.None), (28000, QualifiedPcReason.None),
                     (28100, QualifiedPcReason.None)
                 })
            data.Add(RuntimeArchitecture.X64, build, expected);
        // No ARM64 row: every build is off, the newest included.
        foreach (var build in new[] { 22621, 26100, 26200, 26300, 26301, 28000, 28100, int.MaxValue })
            data.Add(RuntimeArchitecture.Arm64, build, QualifiedPcReason.PcTypeNotQualified);
        return data;
    }

    [Theory, MemberData(nameof(ProductionRows))]
    public void TheProductionTableTurnsTheTrialOnForEachPcByTheRule(
        RuntimeArchitecture architecture, int build, QualifiedPcReason expected)
    {
        Assert.Equal(expected, QualifiedPcTable.Why(RuntimeCapabilities.HumanSandboxTrialPcs, architecture, build));
        Assert.Equal(expected == QualifiedPcReason.None,
            HumanSandboxTrialQualification.IsQualified(Provider(architecture, build)));
    }

    [Fact]
    public void TheProductionTableHasTheThreeX64RowsAndNoArm64RowUntilTheOwnerRecordsAResult()
    {
        // Adding an ARM64 row is the owner's decision, after the real-host steps of the issue ran on an ARM64 PC. Change this
        // test with that row, on purpose.
        QualifiedPc[] expectedRows =
        [
            new(RuntimeArchitecture.X64, 26100), new(RuntimeArchitecture.X64, 26200), new(RuntimeArchitecture.X64, 26300)
        ];
        Assert.Equal<QualifiedPc>(expectedRows, RuntimeCapabilities.HumanSandboxTrialPcs);
        Assert.DoesNotContain(RuntimeCapabilities.HumanSandboxTrialPcs, row => row.Architecture != RuntimeArchitecture.X64);
        Assert.Null(QualifiedPcTable.OldestBuild(RuntimeCapabilities.HumanSandboxTrialPcs, RuntimeArchitecture.Arm64));
        Assert.Equal(26100, QualifiedPcTable.OldestBuild(RuntimeCapabilities.HumanSandboxTrialPcs, RuntimeArchitecture.X64));
    }

    [Theory]
    [InlineData(RuntimeArchitecture.Unknown, 26300)]
    [InlineData(RuntimeArchitecture.X64, null)]
    [InlineData(RuntimeArchitecture.Arm64, null)]
    [InlineData(RuntimeArchitecture.Unknown, null)]
    public void APcWhoseTypeOrBuildIsNotKnownIsOffAndSaysSo(RuntimeArchitecture architecture, int? build)
    {
        Assert.Equal(QualifiedPcReason.Unknown,
            QualifiedPcTable.Why(RuntimeCapabilities.HumanSandboxTrialPcs, architecture, build));
        Assert.False(HumanSandboxTrialQualification.IsQualified(Provider(architecture, build)));
        // The text can't name a PC that PodWin can't read, so it keeps the general reason.
        var text = HumanSandboxTrialQualification.UnavailableText(LocalizationTests.English, Provider(architecture, build));
        Assert.NotNull(text);
        Assert.DoesNotContain("hasn't been checked", text, StringComparison.Ordinal);
        Assert.Contains("not qualified", text, StringComparison.Ordinal);
    }

    // The code for ARM64 is complete: the same rule and the same provider turn it on as soon as a row says that a real host
    // passed. Older builds of the same processor and other processors stay off.
    [Theory]
    [InlineData(RuntimeArchitecture.Arm64, 28000, true)]
    [InlineData(RuntimeArchitecture.Arm64, 28001, true)]
    [InlineData(RuntimeArchitecture.Arm64, 29000, true)]
    [InlineData(RuntimeArchitecture.Arm64, 27999, false)]
    [InlineData(RuntimeArchitecture.Arm64, 26300, false)]
    [InlineData(RuntimeArchitecture.X64, 26300, false)]
    [InlineData(RuntimeArchitecture.X64, 28000, false)]
    [InlineData(RuntimeArchitecture.X64, 29000, false)]
    public void AnArm64RowTurnsTheTrialOnForThatBuildAndNewerOnesOnlyOnArm64(
        RuntimeArchitecture architecture, int build, bool expected)
    {
        QualifiedPc[] table = [new(RuntimeArchitecture.Arm64, 28000)];

        Assert.Equal(expected, QualifiedPcTable.Includes(table, architecture, build));
        var provider = Provider(architecture, build, table: table);
        Assert.Equal(expected, HumanSandboxTrialQualification.IsQualified(provider));
        if (expected)
            Assert.Null(HumanSandboxTrialQualification.UnavailableText(LocalizationTests.English, provider));
        else
            Assert.Equal(EnvironmentCapabilityReason.HostNotQualified, provider.Evaluate()!.Reason);
    }

    [Fact]
    public void AnX64TableThatAlsoHoldsArm64RowsKeepsEachProcessorToItsOwnBuilds()
    {
        QualifiedPc[] table =
        [
            new(RuntimeArchitecture.X64, 26100), new(RuntimeArchitecture.X64, 26300), new(RuntimeArchitecture.Arm64, 28000)
        ];

        Assert.Equal(QualifiedPcReason.None, QualifiedPcTable.Why(table, RuntimeArchitecture.X64, 28500));
        // A build between two rows is not older than the oldest one, so it is on.
        Assert.Equal(QualifiedPcReason.None, QualifiedPcTable.Why(table, RuntimeArchitecture.X64, 26200));
        Assert.Equal(QualifiedPcReason.WindowsBuildNotQualified, QualifiedPcTable.Why(table, RuntimeArchitecture.X64, 26099));
        Assert.Equal(QualifiedPcReason.WindowsBuildNotQualified, QualifiedPcTable.Why(table, RuntimeArchitecture.Arm64, 26300));
        Assert.Equal(QualifiedPcReason.None, QualifiedPcTable.Why(table, RuntimeArchitecture.Arm64, 28000));
        Assert.Equal(QualifiedPcReason.PcTypeNotQualified,
            QualifiedPcTable.Why([new(RuntimeArchitecture.X64, 26300)], RuntimeArchitecture.Arm64, 29000));
    }

    [Fact]
    public void TheReasonNamesThePcByItsProcessorAndItsWindowsBuild()
    {
        var strings = LocalizationTests.English;

        var armText = HumanSandboxTrialQualification.UnavailableText(strings, Provider(RuntimeArchitecture.Arm64, 28000));
        Assert.Equal(armOffText, armText);
        Assert.Equal(
            "The sandbox trial hasn't been checked on x64 with Windows build 22621 yet.",
            HumanSandboxTrialQualification.UnavailableText(strings, Provider(RuntimeArchitecture.X64, 22621)));
        // PodWin has been checked on that PC, and so have its other features. Only the trial hasn't, and the text says so.
        Assert.DoesNotContain("PodWin", armText, StringComparison.Ordinal);
        Assert.Equal(new HumanSandboxTrialPc(RuntimeArchitecture.Arm64, 28000), Provider(RuntimeArchitecture.Arm64, 28000).Pc);
    }

    [Fact]
    public void AnUnsupportedChannelIsStillReportedBeforeThePc()
    {
        var provider = Provider(RuntimeArchitecture.Arm64, 28000, channelSupportsAgentSandboxes: false);

        Assert.Equal(EnvironmentCapabilityReason.ChannelNotSupported, provider.Evaluate()!.Reason);
        Assert.DoesNotContain("hasn't been checked", HumanSandboxTrialQualification.UnavailableText(
            LocalizationTests.English, provider), StringComparison.Ordinal);
    }

    // A provider that has no PC of its own, such as the NativeSmoke fake, keeps the words of the general reason.
    [Fact]
    public void AProviderWithoutAPcKeepsTheGeneralHostReason()
    {
        var fake = new FakeQualifiedHumanSandboxTrialAvailability(
            EnvironmentCapabilityStatus.NotQualified, EnvironmentCapabilityReason.HostNotQualified);

        Assert.Null(((IHumanSandboxTrialAvailability)fake).Pc);
        var text = HumanSandboxTrialQualification.UnavailableText(LocalizationTests.English, fake);
        Assert.NotNull(text);
        Assert.DoesNotContain("hasn't been checked", text, StringComparison.Ordinal);
        Assert.Contains("combination is not qualified", text, StringComparison.Ordinal);
    }

    private static DiscoveredHumanSandboxTrialAvailability Provider(
        RuntimeArchitecture architecture, int? build, IReadOnlyList<QualifiedPc>? table = null,
        bool channelSupportsAgentSandboxes = true)
    {
        var state = new NativeRuntimeObservationState();
        state.Accept(new(NativeRuntimeObservationStatus.Observed, state.Generation, new NativeRuntimeObservation(
            "3.0.5", DateTimeOffset.UnixEpoch, RuntimeChannel.Store, state.Generation, "3.0.5")));
        return new(() => new RuntimeEnvironment("3.0.5", "3.0.5", []), state, WslcSdk.PackageVersion, build, architecture,
            RuntimeChannel.Store, channelSupportsAgentSandboxes, table);
    }
}

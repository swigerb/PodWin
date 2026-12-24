namespace PodWin.Core.Tests;

public sealed class DiskCompactionQualificationTests
{
    private static readonly DiskCompactionHost proven = new(RuntimeArchitecture.X64, 26300, "3.1.0");

    [Fact]
    public void CompactionIsOffEverywhereUntilTheOwnerHasProvenItOnARealPc()
    {
        // This fails on purpose when a row is added. A row needs the evidence of the real-host checks (#351) for exactly that
        // type of PC, build of Windows and WSLc SDK, and the test, the guide and the release notes change with it.
        Assert.Empty(DiskCompactionQualification.QualifiedHosts);

        foreach (var architecture in new[] { RuntimeArchitecture.X64, RuntimeArchitecture.Arm64, RuntimeArchitecture.Unknown })
        {
            var availability = DiskCompactionAvailability.Evaluate(RuntimeChannel.Store, architecture, 26300, WslcSdk.PackageVersion);
            Assert.False(availability.IsOn);
            Assert.Equal(DiskCompactionUnavailableReason.NotProvenYet, availability.Reason);
        }
    }

    [Fact]
    public void ADirectBuildNeverHasCompactionWhateverTheTableHolds()
    {
        Assert.Equal(DiskCompactionUnavailableReason.NotTheStoreApp, DiskCompactionQualification.WhyUnavailable(
            RuntimeChannel.Direct, RuntimeArchitecture.X64, 26300, "3.1.0", [proven]));
        Assert.Equal(DiskCompactionUnavailableReason.NotTheStoreApp, DiskCompactionQualification.WhyUnavailable(
            RuntimeChannel.Unknown, RuntimeArchitecture.X64, 26300, "3.1.0", [proven]));
        Assert.False(DiskCompactionAvailability.Evaluate(
            RuntimeChannel.Direct, RuntimeArchitecture.X64, 26300, "3.1.0").IsOn);
    }

    [Fact]
    public void OnlyAPcThatIsExactlyOneRowIsOn()
    {
        Assert.Equal(DiskCompactionUnavailableReason.None, Why(RuntimeArchitecture.X64, 26300, "3.1.0"));
        Assert.Equal(DiskCompactionUnavailableReason.NotYetProvenWithThisSdk, Why(RuntimeArchitecture.X64, 26300, "3.2.0"));
        Assert.Equal(DiskCompactionUnavailableReason.NotYetProvenWithThisSdk, Why(RuntimeArchitecture.X64, 26300, null));
        Assert.Equal(DiskCompactionUnavailableReason.WindowsBuildNotQualified, Why(RuntimeArchitecture.X64, 26200, "3.1.0"));
        Assert.Equal(DiskCompactionUnavailableReason.WindowsBuildNotQualified, Why(RuntimeArchitecture.X64, null, "3.1.0"));
        Assert.Equal(DiskCompactionUnavailableReason.PcTypeNotQualified, Why(RuntimeArchitecture.Arm64, 26300, "3.1.0"));
        Assert.Equal(DiskCompactionUnavailableReason.PcTypeNotQualified, Why(RuntimeArchitecture.Unknown, 26300, "3.1.0"));
    }

    [Fact]
    public void ACombinationOfPartsFromDifferentRowsIsStillOff()
    {
        DiskCompactionHost[] table =
        [
            new(RuntimeArchitecture.X64, 26300, "3.1.0"),
            new(RuntimeArchitecture.Arm64, 26100, "3.2.0")
        ];

        Assert.Equal(DiskCompactionUnavailableReason.None, Why(RuntimeArchitecture.Arm64, 26100, "3.2.0", table));
        // Each part is in a row, and no row has all three.
        Assert.Equal(DiskCompactionUnavailableReason.WindowsBuildNotQualified, Why(RuntimeArchitecture.Arm64, 26300, "3.1.0", table));
        Assert.Equal(DiskCompactionUnavailableReason.NotYetProvenWithThisSdk, Why(RuntimeArchitecture.Arm64, 26100, "3.1.0", table));
        Assert.Equal(DiskCompactionUnavailableReason.NotYetProvenWithThisSdk, Why(RuntimeArchitecture.X64, 26300, "3.2.0", table));
    }

    [Fact]
    public void TheInterfaceTestBuildCountsAsProvenAndTheAvailabilityIsPlainData()
    {
        Assert.True(DiskCompactionAvailability.On.IsOn);
        Assert.Equal(DiskCompactionUnavailableReason.None, DiskCompactionAvailability.On.Reason);
        Assert.False(new DiskCompactionAvailability(DiskCompactionUnavailableReason.NotProvenYet).IsOn);
    }

    private static DiskCompactionUnavailableReason Why(
        RuntimeArchitecture architecture, int? build, string? sdk, DiskCompactionHost[]? table = null) =>
        DiskCompactionQualification.WhyUnavailable(RuntimeChannel.Store, architecture, build, sdk, table ?? [proven]);
}

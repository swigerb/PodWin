using PodWin.Core.Shells;

namespace PodWin.Core.Tests.Shells;

public sealed class ShellPeerPolicyTests
{
    private static readonly DateTimeOffset connectedAt = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

    private static readonly ShellPeerExpectation expected = new(
        ShellTestData.UserSid, ShellElevation.Standard, ShellTestData.PackageFamily, ShellTestData.BrokerImage);

    private static ShellPeerIdentity Peer() => ShellTestData.Identity(ShellTestData.BrokerImage);

    [Fact]
    public void TheRightProgramInTheRightPackageOfTheRightUserMatches() =>
        Assert.Equal(ShellPeerMismatch.None, ShellPeerPolicy.Check(expected, Peer(), connectedAt));

    [Fact]
    public void AnotherUserIsRefused()
    {
        Assert.Equal(ShellPeerMismatch.User, ShellPeerPolicy.Check(
            expected, Peer() with { UserSid = ShellTestData.OtherUserSid }, connectedAt));
        Assert.Equal(ShellPeerMismatch.User, ShellPeerPolicy.Check(expected, Peer() with { UserSid = null }, connectedAt));
    }

    [Theory]
    [InlineData(ShellElevation.Standard, ShellElevation.Elevated)]
    [InlineData(ShellElevation.Elevated, ShellElevation.Standard)]
    public void AnotherElevationIsRefusedInBothDirections(ShellElevation own, ShellElevation peer) =>
        Assert.Equal(ShellPeerMismatch.Elevation, ShellPeerPolicy.Check(
            expected with { Elevation = own }, Peer() with { Elevation = peer }, connectedAt));

    [Fact]
    public void AProcessWhoseTokenCannotBeReadCountsAsAnotherElevation() =>
        Assert.Equal(ShellPeerMismatch.Elevation, ShellPeerPolicy.Check(
            expected, Peer() with { Elevation = ShellElevation.Unknown, UserSid = null }, connectedAt));

    [Theory]
    [InlineData(null)]
    [InlineData("Contoso.Other_1234567890abc")]
    public void AnotherPackageOrNoPackageIsRefused(string? family) =>
        Assert.Equal(ShellPeerMismatch.Package, ShellPeerPolicy.Check(
            expected, Peer() with { PackageFamilyName = family }, connectedAt));

    [Fact]
    public void AnUnpackagedPeerMatchesOnlyWhenNoPackageIsExpected()
    {
        var own = expected with { PackageFamilyName = null };

        Assert.Equal(ShellPeerMismatch.None, ShellPeerPolicy.Check(own, Peer() with { PackageFamilyName = null }, connectedAt));
        Assert.Equal(ShellPeerMismatch.Package, ShellPeerPolicy.Check(own, Peer(), connectedAt));
    }

    [Theory]
    [InlineData(@"C:\Program Files\WindowsApps\MightyB.PodWin_6.0.0.0_x64__d0y5j9g26c5nc\PodWin.McpServer.exe")]
    [InlineData(@"C:\Program Files\WindowsApps\MightyB.PodWin_7.0.0.0_x64__d0y5j9g26c5nc\PodWin.exe")]
    [InlineData(@"C:\Windows\System32\cmd.exe")]
    [InlineData(@"PodWin.McpServer.exe")]
    [InlineData("")]
    public void AnotherProgramFileIsRefusedEvenInTheSamePackage(string image) =>
        Assert.Equal(ShellPeerMismatch.Image, ShellPeerPolicy.Check(
            expected, Peer() with { ImagePath = image }, connectedAt));

    [Fact]
    public void ProgramPathsAreComparedWithoutCaseAndAfterNormalizing()
    {
        var shouting = ShellTestData.BrokerImage.ToUpperInvariant();
        var detour = Path.Combine(ShellTestData.InstallDirectory, "sub", "..", ShellPrograms.BrokerImage);

        Assert.Equal(ShellPeerMismatch.None, ShellPeerPolicy.Check(expected, Peer() with { ImagePath = shouting }, connectedAt));
        Assert.Equal(ShellPeerMismatch.None, ShellPeerPolicy.Check(expected, Peer() with { ImagePath = detour }, connectedAt));
        Assert.Equal(ShellPeerMismatch.Image, ShellPeerPolicy.Check(expected, Peer() with { ImagePath = null }, connectedAt));
    }

    [Fact]
    public void AProcessThatStartedAfterTheConnectionIsAReusedProcessId()
    {
        Assert.Equal(ShellPeerMismatch.StartedAfterConnect, ShellPeerPolicy.Check(
            expected, Peer() with { StartedAt = connectedAt.AddMilliseconds(1) }, connectedAt));
        Assert.Equal(ShellPeerMismatch.None, ShellPeerPolicy.Check(
            expected, Peer() with { StartedAt = connectedAt }, connectedAt));
    }

    [Fact]
    public void AProcessThatEndedOrCannotBeDatedIsRefused()
    {
        Assert.Equal(ShellPeerMismatch.NotRunning, ShellPeerPolicy.Check(expected, Peer() with { IsRunning = false }, connectedAt));
        Assert.Equal(ShellPeerMismatch.Unverifiable, ShellPeerPolicy.Check(expected, Peer() with { StartedAt = null }, connectedAt));
    }
}

namespace PodWin.Core.Tests;

// The checks themselves are tested by tools\Test-ReleaseLimits.ps1, which CI runs on x64.
public sealed class ReleaseLimitContractTests
{
    [Theory]
    [InlineData("build-and-test.yml")]
    [InlineData("release.yml")]
    public void EveryStorePackageIsHeldToTheStoredSizeLimit(string workflow) =>
        Assert.Contains(
            @".\tools\Test-StorePackageSize.ps1 -Package $packages[0].FullName -Architecture '${{ matrix.architecture }}'",
            WorkflowText.Load(workflow), StringComparison.Ordinal);

    [Fact]
    public void AReleaseShowsItsUpdateSizeAndNeverWaitsForIt()
    {
        var release = WorkflowText.Load("release.yml");
        var start = release.IndexOf("- name: Show what an update from the last release downloads", StringComparison.Ordinal);
        Assert.True(start > release.IndexOf("name: release-store-package-${{ matrix.architecture }}", StringComparison.Ordinal));
        var step = release[start..release.IndexOf("\n  performance:\n", start, StringComparison.Ordinal)];
        Assert.Contains("continue-on-error: true", step, StringComparison.Ordinal);
        Assert.Contains(@".\tools\Measure-StoreUpdate.ps1 -Previous $old[0].FullName -Package $new[0].FullName", step, StringComparison.Ordinal);
        Assert.Contains(@"run: .\tools\Test-StoreUpdateSize.ps1", WorkflowText.Load("build-and-test.yml"), StringComparison.Ordinal);
    }

    [Fact]
    public void AReleaseStopsOnAnOutdatedDotNetBeforeItBuildsAnything()
    {
        const string check = @"run: .\tools\Test-DotNetSecurityUpdate.ps1";
        var release = WorkflowText.Load("release.yml");
        var step = release.IndexOf(check, StringComparison.Ordinal);
        Assert.InRange(step, release.IndexOf("\n  validate:\n", StringComparison.Ordinal), release.IndexOf("\n  store:\n", StringComparison.Ordinal));

        // Ordinary builds go on, so an update from Microsoft can't stop unrelated work.
        var build = WorkflowText.Load("build-and-test.yml");
        Assert.DoesNotContain("Test-DotNetSecurityUpdate.ps1", build, StringComparison.Ordinal);
        Assert.Contains(@"run: .\tools\Test-ReleaseLimits.ps1", build, StringComparison.Ordinal);
    }
}

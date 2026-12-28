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

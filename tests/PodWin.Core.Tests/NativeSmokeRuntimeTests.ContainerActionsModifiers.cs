using PodWin.App;

namespace PodWin.Core.Tests;

public sealed partial class NativeSmokeRuntimeTests
{
    [Theory]
    [InlineData(NativeSmokeRuntime.PseudoLocaleArgument)]
    [InlineData(NativeSmokeRuntime.RightToLeftArgument)]
    public void ContainerActionsAllowsOnePresentationModifier(string modifier)
    {
        var runtime = NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.ContainerActionsArgument, modifier]);

        Assert.NotNull(runtime);
    }

    [Fact]
    public void ContainerActionsAllowsBothPresentationModifiers()
    {
        var runtime = NativeSmokeRuntime.FromArguments(
        [
            NativeSmokeRuntime.ContainerActionsArgument,
            NativeSmokeRuntime.PseudoLocaleArgument,
            NativeSmokeRuntime.RightToLeftArgument
        ]);

        Assert.NotNull(runtime);
    }

    [Fact]
    public void ContainerActionsStillRejectsAnotherScenario()
    {
        var error = Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.ContainerActionsArgument, NativeSmokeRuntime.LargeInventoryArgument]));

        Assert.StartsWith(
            "The container-actions native smoke scenario runs alone.",
            error.Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void ContainerActionsRunsAlonePredicateExcludesOnlyPresentationModifiers()
    {
        var nativeRuntime = SourceTree.Read(
            Path.Combine("src", "PodWin.App", "NativeSmokeRuntime.cs"));
        var guardStart = nativeRuntime.IndexOf(
            "if (containerActions && arguments.Count",
            StringComparison.Ordinal);
        var guardEnd = nativeRuntime.IndexOf(
            "if (containerStart && arguments.Count",
            guardStart,
            StringComparison.Ordinal);

        Assert.True(guardStart >= 0 && guardEnd > guardStart);
        var guard = nativeRuntime[guardStart..guardEnd];
        Assert.Contains("argument != PseudoLocaleArgument", guard, StringComparison.Ordinal);
        Assert.Contains("argument != RightToLeftArgument", guard, StringComparison.Ordinal);
        Assert.DoesNotContain("argument != ImageTagArgument", guard, StringComparison.Ordinal);
    }

    [Fact]
    public void ContainerActionsDeleteUsesLocalizedExpectedRunningText()
    {
        var script = HarnessSource.ReadSource().ReplaceLineEndings("\n");

        Assert.DoesNotContain("-cne 'Yes'", script, StringComparison.Ordinal);
        Assert.Matches(
            @"Get-ExpectedUiText\s+\(\s*Get-ResourceValue 'ContainersDeleteStateRunning'\)",
            script);
    }
}

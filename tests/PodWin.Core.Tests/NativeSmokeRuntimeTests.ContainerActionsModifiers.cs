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
        Assert.Throws<ArgumentException>(() => NativeSmokeRuntime.FromArguments(
            [NativeSmokeRuntime.ContainerActionsArgument, NativeSmokeRuntime.EventsArgument]));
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

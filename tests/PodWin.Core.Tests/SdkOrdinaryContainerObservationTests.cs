using Microsoft.WSL.Containers;
using PodWin.App;
using PodWin.Core;

namespace PodWin.Core.Tests;

// An image such as Alpine has no command, so it exits at once. A Run that gives it nothing for its first process makes a
// container without one, and the SDK throws when it is asked for the exit code of that process. These tests give the
// observation every state of the SDK, with the throwing read of the real SDK as the way to read a code.
public sealed class SdkOrdinaryContainerObservationTests
{
    private static int ThrowsLikeTheSdk() =>
        throw new InvalidOperationException("This container was not configured with an init process");

    [Fact]
    public void AnExitOfAContainerWithoutAFirstProcessIsAnExitWithoutACodeAndNeverAsksTheSdkForOne()
    {
        var observation = SdkOrdinaryContainerObservation.From(ContainerState.Exited, hasInitProcess: false, ThrowsLikeTheSdk);

        Assert.Equal(new OrdinaryNativeObservation(OrdinaryNativeState.Exited, null), observation);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(127)]
    [InlineData(-1)]
    public void AnExitOfAContainerWithAFirstProcessCarriesItsExitCode(int code)
    {
        var observation = SdkOrdinaryContainerObservation.From(ContainerState.Exited, hasInitProcess: true, () => code);

        Assert.Equal(new OrdinaryNativeObservation(OrdinaryNativeState.Exited, code), observation);
    }

    [Fact]
    public void AFailureToReadTheCodeOfAFirstProcessIsNotHiddenAsAnExitWithoutACode() =>
        Assert.Throws<InvalidOperationException>(() =>
            SdkOrdinaryContainerObservation.From(ContainerState.Exited, hasInitProcess: true, ThrowsLikeTheSdk));

    // The states are numbers here because the stand-in of the SDK enum is internal to the tests.
    [Theory]
    [InlineData(1, OrdinaryNativeState.Created)]
    [InlineData(2, OrdinaryNativeState.Running)]
    [InlineData(4, OrdinaryNativeState.Deleted)]
    [InlineData(0, OrdinaryNativeState.Unknown)]
    [InlineData(99, OrdinaryNativeState.Unknown)]
    public void EveryOtherStateIsReportedWithoutAnExitCodeAndWithoutReadingOne(int state, OrdinaryNativeState expected)
    {
        foreach (var hasInitProcess in new[] { true, false })
        {
            var observation = SdkOrdinaryContainerObservation.From((ContainerState)state, hasInitProcess, ThrowsLikeTheSdk);

            Assert.Equal(new OrdinaryNativeObservation(expected, null), observation);
        }
    }

    [Fact]
    public void ARunThatSendsNothingForTheFirstProcessIsTheOneWithoutAFirstProcess()
    {
        var nothing = new OrdinaryNativeCreateSpec(
            "synthetic/run:latest", "run-337", System.Collections.Immutable.ImmutableArray<string>.Empty, null);
        var withCommand = new OrdinaryNativeCreateSpec(
            "synthetic/run:latest", "run-337", System.Collections.Immutable.ImmutableArray.Create("sh"), null);

        Assert.Null(SdkOrdinaryContainerSettings.Build(nothing).InitProcess);
        Assert.NotNull(SdkOrdinaryContainerSettings.Build(withCommand).InitProcess);
    }
}

using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ContainerStateTextTests
{
    [Theory]
    [InlineData("running", "Running")]
    [InlineData("EXITED", "Exited")]
    [InlineData(" created ", "Created")]
    [InlineData("paused", "Paused")]
    [InlineData("restarting", "Restarting")]
    [InlineData("removing", "Removing")]
    [InlineData("dead", "Dead")]
    public void KnownRuntimeTokensUseLocalizedLabels(string state, string expected) =>
        Assert.Equal(expected, ContainerStateText.Display(state, LocalizationTests.English));

    [Theory]
    [InlineData("custom state", "custom state")]
    [InlineData("custom\u202Estate", "custom state")]
    [InlineData("", "Not reported")]
    [InlineData(" ", "Not reported")]
    [InlineData(null, "Not reported")]
    public void UnknownAndMissingRuntimeValuesRemainReadable(string? state, string expected) =>
        Assert.Equal(expected, ContainerStateText.Display(state, LocalizationTests.English));
}

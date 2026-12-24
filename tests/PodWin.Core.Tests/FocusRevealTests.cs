using PodWin.Presentation;

namespace PodWin.Core.Tests;

// After code moves the focus in a scrolled dialog, the view brings the focused control into view, and the region around it
// (the state line, or the note that says why) when the whole region fits in the viewport (#342, #330).
public sealed class FocusRevealTests
{
    [Theory]
    // The row of Follow, Stop and the state line at 200% text, in the scrolled part of the smallest window.
    [InlineData(64, 280, RevealTarget.Region)]
    // A region exactly as tall as the viewport still fits.
    [InlineData(280, 280, RevealTarget.Region)]
    // Half a pixel too tall does not: aligned by its top it could push the control out, so the control wins.
    [InlineData(280.5, 280, RevealTarget.FocusedControl)]
    [InlineData(420, 280, RevealTarget.FocusedControl)]
    // Before a layout pass, or without a scrolled part around the region, nothing is known, and the control is what counts.
    [InlineData(64, 0, RevealTarget.FocusedControl)]
    [InlineData(64, double.NaN, RevealTarget.FocusedControl)]
    [InlineData(0, 280, RevealTarget.FocusedControl)]
    [InlineData(double.NaN, 280, RevealTarget.FocusedControl)]
    [InlineData(double.PositiveInfinity, 280, RevealTarget.FocusedControl)]
    public void TheRegionComesWithTheFocusedControlOnlyWhenItFitsAndOtherwiseTheControlWins(
        double regionHeight, double viewportHeight, RevealTarget expected) =>
        Assert.Equal(expected, FocusReveal.Choose(regionHeight, viewportHeight));
}

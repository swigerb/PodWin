using PodWin.Presentation;

namespace PodWin.Core.Tests;

// What the NativeSmoke build publishes on the viewer of a form, so that a failure of the interface test says why a message did not
// come into view instead of only that it did not.
public sealed class RevealTraceTests
{
    private static RevealView View(double offset, double viewport = 524, double extent = 1420) =>
        new(offset, viewport, extent, extent - viewport, 640, 660, 600, null, 632);

    [Fact]
    public void ARevealThatWasAskedForAndFoundNothingSaysWhatHadTheFocus()
    {
        var trace = new RevealTrace();

        trace.Ask();
        trace.Miss("ContainerRunName");

        Assert.Equal("NativeSmokeReveal;Asked=1;Began=0;Missed=1(Focus=ContainerRunName)", trace.ToString());
    }

    [Fact]
    public void ARevealThatBeganNamesItsMessageWhatEachLookSawAndAskedForAndWhyItEnded()
    {
        var trace = new RevealTrace();
        trace.Ask();
        trace.Begin("ContainerRunWorkingDirectoryError");
        trace.Look(View(72), 136, refused: false);
        trace.Look(View(108), null, refused: false);
        trace.End(RevealEnd.ForeignScroll);

        Assert.Equal(
            "NativeSmokeReveal;Asked=1;Began=1;Target=ContainerRunWorkingDirectoryError;Looks=72>136,108>-;Ended=ForeignScroll;" +
            "View=524/1420;Message=640..660",
            trace.ToString());
    }

    [Fact]
    public void TheLastMovesOfTheFocusAreKeptAcrossRevealsWithTheLookThatTheyFollowed()
    {
        var trace = new RevealTrace();
        var changes = 0;
        trace.Changed = () => changes++;
        trace.Move("none", "Old", "How");
        foreach (var number in Enumerable.Range(1, 4))
            trace.Move("Old", "Field" + number, "How");
        trace.Move("Link", "Gateway", "Keyboard");
        trace.Ask();
        trace.Begin("GatewayError");
        trace.Look(View(72), 136, refused: false);
        trace.Move("Gateway", "Name", "Programmatic");

        Assert.EndsWith(
            "Message=640..660;Moves=Old>Field1(How)@0.0,Old>Field2(How)@0.0,Old>Field3(How)@0.0,Old>Field4(How)@0.0," +
            "Link>Gateway(Keyboard)@0.0,Gateway>Name(Programmatic)@1.1",
            trace.ToString(), StringComparison.Ordinal);
        Assert.Equal(10, changes);
    }

    [Fact]
    public void ARevealThatRunsSaysSoAndALookThatTheViewerRefusedIsMarked()
    {
        var trace = new RevealTrace();
        trace.Ask();
        trace.Begin("NameError");
        trace.Look(View(72.5), 136.5, refused: true);

        Assert.Equal(
            "NativeSmokeReveal;Asked=1;Began=1;Target=NameError;Looks=72.5>136.5!;Ended=None;View=524/1420;Message=640..660",
            trace.ToString());
    }

    [Fact]
    public void WhatEndedTheRevealIsKeptWithItsDetailAndOnlyTheFirstEndCounts()
    {
        var trace = new RevealTrace();
        trace.Ask();
        trace.Begin("NameError");
        trace.End(RevealEnd.Input, "Key9");
        trace.End(RevealEnd.Closed);

        Assert.Contains(";Ended=Input(Key9);", trace.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void ANewRevealForgetsTheLooksOfTheOneBeforeAndTheCountsGoOn()
    {
        var trace = new RevealTrace();
        trace.Ask();
        trace.Begin("NameError");
        trace.Look(View(72), 136, refused: false);
        trace.End(RevealEnd.Replaced);
        trace.Ask();
        trace.Miss("");
        trace.Begin("ArgumentsError");

        Assert.Equal(
            "NativeSmokeReveal;Asked=2;Began=2;Missed=1(Focus=);Target=ArgumentsError;Looks=;Ended=None;View=?/?;Message=?..?",
            trace.ToString());
    }

    [Fact]
    public void AnEndWhenNoRevealRunsIsIgnoredAndTheLooksKeptAreBounded()
    {
        var changes = 0;
        var trace = new RevealTrace { Changed = () => changes++ };

        trace.End(RevealEnd.Closed);
        Assert.Equal(0, changes);
        Assert.Equal("NativeSmokeReveal;Asked=0;Began=0", trace.ToString());

        trace.Begin("NameError");
        for (var look = 0; look < RevealLooks.Limit + 5; look++)
            trace.Look(View(look), null, refused: false);

        Assert.Equal(RevealLooks.Limit, trace.ToString().Split("Looks=")[1].Split(';')[0].Split(',').Length);
        Assert.True(trace.ToString().Length < 600);
    }

    [Fact]
    public void EveryChangeIsAnnouncedSoThatTheReadingStaysCurrent()
    {
        var changes = 0;
        var trace = new RevealTrace { Changed = () => changes++ };

        trace.Ask();
        trace.Miss("NameBox");
        trace.Begin("NameError");
        trace.Look(View(72), null, refused: false);
        trace.End(RevealEnd.Settled);

        Assert.Equal(5, changes);
    }

    [Fact]
    public void TheReadingIsOneLineOfNumbersAndIdsThatTheHarnessCanParse()
    {
        var trace = new RevealTrace();
        trace.Ask();
        trace.Miss("ContainerRunName");
        trace.Begin("ContainerRunWorkingDirectoryError");
        trace.Look(new RevealView(double.NaN, 524, 1420, 896, null, null, null, null), 136, refused: false);
        trace.End(RevealEnd.NotWanted, "ContainerRunName");

        Assert.Matches(
            @"^NativeSmokeReveal;Asked=\d+;Began=\d+(;Missed=\d+\(Focus=[^;()]*\))?;Target=[^;]+;Looks=[^;]*;Ended=\w+(\([^;()]*\))?;" +
            @"View=[\d.?]+/[\d.?]+;Message=[\d.?]+\.\.[\d.?]+$",
            trace.ToString());
        Assert.DoesNotContain("\n", trace.ToString(), StringComparison.Ordinal);
    }
}

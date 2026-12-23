using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class PendingRevealTests
{
    // A result that opens while the page is away, and a result whose window the person left before it ran out, are both
    // owed a reveal until the bar is back.
    [Fact]
    public void AResultThatWasNotShownWholeIsShownWhenThePageIsBack()
    {
        // The page is cached, so its bar takes a result without being on screen. Nothing could be shown, and nothing ran out.
        var opened = new PendingReveal();
        opened.Owe();
        // The result opened on screen and the person left within the 1.5 seconds of the window. Leaving stops the checks
        // and pays nothing (the bar's Unloaded only stops them).
        var left = new PendingReveal();
        left.Owe();

        Assert.True(opened.IsOwed);
        Assert.True(opened.StartsOnReturn(resultIsOpen: true, windowIsClosing: false));
        Assert.True(left.IsOwed);
        Assert.True(left.StartsOnReturn(resultIsOpen: true, windowIsClosing: false));
    }

    // The result was kept in view for the whole window. The person has seen it, and may have scrolled past it since.
    [Fact]
    public void AResultThatWasShownForTheWholeWindowIsNotShownAgain()
    {
        var reveal = new PendingReveal();
        reveal.Owe();

        reveal.WindowRanOut(barIsOnScreen: true);

        Assert.False(reveal.IsOwed);
        Assert.False(reveal.StartsOnReturn(resultIsOpen: true, windowIsClosing: false));
    }

    // A tick of a bar that is out of the tree can still end the window on time. That showed nothing.
    [Fact]
    public void AWindowThatRanOutWhileTheBarWasAwayShowedNothing()
    {
        var reveal = new PendingReveal();
        reveal.Owe();

        reveal.WindowRanOut(barIsOnScreen: false);

        Assert.True(reveal.IsOwed);
        Assert.True(reveal.StartsOnReturn(resultIsOpen: true, windowIsClosing: false));
    }

    // A key, a click, the wheel or a pan in the viewer, and a view that moved by itself: the person took over.
    [Fact]
    public void AResultThatThePersonTookOverIsNotShownAgain()
    {
        var reveal = new PendingReveal();
        reveal.Owe();

        reveal.Pay();

        Assert.False(reveal.StartsOnReturn(resultIsOpen: true, windowIsClosing: false));
    }

    [Fact]
    public void AResultThatClosedWhileThePageWasAwayIsNotShown()
    {
        var owed = new PendingReveal();
        owed.Owe();
        var paid = new PendingReveal();
        paid.Owe();
        paid.Pay();

        // Closing pays the debt, and a result that is not open can't be shown whatever the debt was.
        Assert.False(paid.StartsOnReturn(resultIsOpen: false, windowIsClosing: false));
        Assert.False(owed.StartsOnReturn(resultIsOpen: false, windowIsClosing: false));
    }

    [Fact]
    public void NothingStartsOnceTheWindowIsClosing()
    {
        var reveal = new PendingReveal();
        reveal.Owe();

        Assert.False(reveal.StartsOnReturn(resultIsOpen: true, windowIsClosing: true));
        Assert.True(reveal.IsOwed);
    }

    [Fact]
    public void AnotherResultOwesAgainAfterTheFirstOneWasShown()
    {
        var reveal = new PendingReveal();
        reveal.Owe();
        reveal.WindowRanOut(barIsOnScreen: true);
        Assert.False(reveal.StartsOnReturn(resultIsOpen: true, windowIsClosing: false));

        reveal.Owe();

        Assert.True(reveal.StartsOnReturn(resultIsOpen: true, windowIsClosing: false));
    }

    [Fact]
    public void ABarThatNeverHadAResultOwesNothing()
    {
        var reveal = new PendingReveal();

        Assert.False(reveal.IsOwed);
        Assert.False(reveal.StartsOnReturn(resultIsOpen: true, windowIsClosing: false));
    }
}

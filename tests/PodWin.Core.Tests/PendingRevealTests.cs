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

        reveal.TakeOver();

        Assert.False(reveal.IsOwed);
        Assert.False(reveal.StartsOnReturn(resultIsOpen: true, windowIsClosing: false));
        Assert.False(reveal.CanReframe(resultIsOpen: true, windowIsClosing: false));
    }

    // The window ran out with the result on screen, but the page gave it another room afterwards, as the Images page does
    // with the cap of its controls. A page that asks for it shows the result again, until the person takes over.
    [Fact]
    public void AResultThatWasShownIsShownAgainWhenItsRoomChangesUnlessThePersonTookOver()
    {
        var shown = new PendingReveal();
        shown.Owe();
        shown.WindowRanOut(barIsOnScreen: true);

        Assert.False(shown.IsOwed);
        Assert.True(shown.CanReframe(resultIsOpen: true, windowIsClosing: false));
        shown.TakeOver();
        Assert.False(shown.CanReframe(resultIsOpen: true, windowIsClosing: false));
    }

    // A click on the navigation pane may take the person to another page, so it only holds the result back until the page
    // is back. The person's own key or click in the page does not come back at all.
    [Fact]
    public void AKeyOrAClickFromOutsideThePageHoldsTheResultBackOnlyUntilThePageIsBack()
    {
        var reveal = new PendingReveal();
        reveal.Owe();
        reveal.WindowRanOut(barIsOnScreen: true);

        reveal.Pause();
        Assert.False(reveal.CanReframe(resultIsOpen: true, windowIsClosing: false));
        reveal.Return();
        Assert.True(reveal.CanReframe(resultIsOpen: true, windowIsClosing: false));

        reveal.TakeOver();
        reveal.Return();
        Assert.False(reveal.CanReframe(resultIsOpen: true, windowIsClosing: false));
    }

    [Fact]
    public void AResultThatIsClosedOrAWindowThatIsClosingIsNeverShownAgain()
    {
        var reveal = new PendingReveal();
        reveal.Owe();
        reveal.WindowRanOut(barIsOnScreen: true);

        Assert.False(reveal.CanReframe(resultIsOpen: false, windowIsClosing: false));
        Assert.False(reveal.CanReframe(resultIsOpen: true, windowIsClosing: true));
        Assert.False(new PendingReveal().CanReframe(resultIsOpen: false, windowIsClosing: false));
    }

    [Fact]
    public void AnotherResultIsShownAgainAfterThePersonTookOverTheLastOneOrPausedIt()
    {
        var reveal = new PendingReveal();
        reveal.Owe();
        reveal.TakeOver();
        reveal.Pause();
        Assert.False(reveal.CanReframe(resultIsOpen: true, windowIsClosing: false));

        reveal.Owe();

        Assert.True(reveal.IsOwed);
        Assert.True(reveal.CanReframe(resultIsOpen: true, windowIsClosing: false));
    }

    // The window ran out, but the page still changes the room of its result later. The person who scrolls away after that
    // must still be heard, or the next change of room pulls them back: until the result closes, the bar leaves the window,
    // or the person took over. A window that is closing is not asked (the bar checks that before it touches an element).
    [Fact]
    public void ABarThatReframesKeepsListeningForThePersonAfterItsWindowRanOutWhileItsResultIsOpen()
    {
        var reveal = new PendingReveal();
        reveal.Owe();
        reveal.WindowRanOut(barIsOnScreen: true);

        Assert.True(reveal.KeepsWatching(reframes: true, resultIsOpen: true, barIsLoaded: true));
        // A page that doesn't change the room of its result has nothing to bring back, so nobody needs to be heard.
        Assert.False(reveal.KeepsWatching(reframes: false, resultIsOpen: true, barIsLoaded: true));
        Assert.False(reveal.KeepsWatching(reframes: true, resultIsOpen: false, barIsLoaded: true));
        Assert.False(reveal.KeepsWatching(reframes: true, resultIsOpen: true, barIsLoaded: false));
    }

    // A key or a click from outside the page only pauses, the person may still scroll the page afterwards. Taking over ends
    // the listening, and another result starts it again.
    [Fact]
    public void OnlyTheTakeOverEndsTheListeningOfABarThatReframes()
    {
        var reveal = new PendingReveal();
        reveal.Owe();
        reveal.WindowRanOut(barIsOnScreen: true);

        reveal.Pause();
        Assert.True(reveal.KeepsWatching(true, true, true));
        reveal.TakeOver();
        Assert.False(reveal.KeepsWatching(true, true, true));

        reveal.Owe();
        Assert.True(reveal.KeepsWatching(true, true, true));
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

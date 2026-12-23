using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class AppFocusMovesTests
{
    [Fact]
    public void TheAppIsNotMovingFocusUntilAMoveBegins()
    {
        var moves = new AppFocusMoves();

        Assert.False(moves.IsMoving);
    }

    [Fact]
    public void AMoveIsTheAppsUntilItsScopeEnds()
    {
        var moves = new AppFocusMoves();

        using (moves.Begin())
            Assert.True(moves.IsMoving);

        Assert.False(moves.IsMoving);
    }

    // The focus handler can move the focus again, so moves nest. The outer one is still the app's when the inner one ends.
    [Fact]
    public void ANestedMoveLeavesTheOuterOneRunning()
    {
        var moves = new AppFocusMoves();

        using (moves.Begin())
        {
            using (moves.Begin())
                Assert.True(moves.IsMoving);
            Assert.True(moves.IsMoving);
        }

        Assert.False(moves.IsMoving);
    }

    // A Focus() that throws must not leave every later move looking like the app's: then a person's Tab never ends a reveal.
    [Fact]
    public void AMoveThatThrowsStillEnds()
    {
        var moves = new AppFocusMoves();

        void FailingMove()
        {
            using var scope = moves.Begin();
            throw new InvalidOperationException("Focus() failed");
        }

        Assert.Throws<InvalidOperationException>(FailingMove);

        Assert.False(moves.IsMoving);
    }

    [Fact]
    public void EndingAScopeTwiceDoesNotEndTheNextMove()
    {
        var moves = new AppFocusMoves();
        var first = moves.Begin();
        first.Dispose();
        first.Dispose();

        Assert.False(moves.IsMoving);
        using (moves.Begin())
            Assert.True(moves.IsMoving);
        Assert.False(moves.IsMoving);
    }
}

using PodWin.Presentation;

namespace PodWin.Core.Tests.Shells;

// The host's Post (#338). A shell can end at any time, also while PodWin closes, so late work never touches a closing window,
// whether the window started to close before the work was queued or while it waited in the queue.
public sealed class ContainerShellHostTests
{
    // The window's queue: it keeps what was queued until the test runs it, like a dispatcher that is busy.
    private sealed class Queue
    {
        private readonly List<Action> queued = [];

        public bool Accepts { get; set; } = true;

        public int Count => queued.Count;

        public bool Enqueue(Action work)
        {
            if (!Accepts)
                return false;
            queued.Add(work);
            return true;
        }

        public void Run()
        {
            var work = queued.ToArray();
            queued.Clear();
            foreach (var item in work)
                item();
        }
    }

    [Fact]
    public void WorkThatWasPostedRunsOnceWhenTheQueueRunsItWhileTheWindowIsOpen()
    {
        var queue = new Queue();
        var post = ContainerShellHost.PostUnlessClosing(queue.Enqueue, () => false);
        var runs = 0;

        post(() => runs++);
        Assert.Equal(0, runs);
        Assert.Equal(1, queue.Count);
        queue.Run();
        queue.Run();

        Assert.Equal(1, runs);
    }

    [Fact]
    public void WorkThatWasQueuedBeforeTheWindowStartedToCloseDoesNotRun()
    {
        var queue = new Queue();
        var closing = false;
        var post = ContainerShellHost.PostUnlessClosing(queue.Enqueue, () => closing);
        var runs = 0;

        post(() => runs++);
        closing = true;
        queue.Run();

        Assert.Equal(0, runs);
    }

    [Fact]
    public void WorkThatIsPostedOnceTheWindowIsClosingDoesNotRun()
    {
        var queue = new Queue();
        var post = ContainerShellHost.PostUnlessClosing(queue.Enqueue, () => true);
        var runs = 0;

        post(() => runs++);
        queue.Run();

        Assert.Equal(0, runs);
    }

    [Fact]
    public void AQueueThatRefusesTheWorkRunsNothingAndFailsNothing()
    {
        var queue = new Queue { Accepts = false };
        var post = ContainerShellHost.PostUnlessClosing(queue.Enqueue, () => false);
        var runs = 0;

        post(() => runs++);
        queue.Run();

        Assert.Equal(0, runs);
    }

    [Fact]
    public void WorkThatChecksTheWindowEachTimeFollowsTheStateAtTheMomentItRuns()
    {
        var queue = new Queue();
        var closing = false;
        var post = ContainerShellHost.PostUnlessClosing(queue.Enqueue, () => closing);
        var runs = new List<string>();

        post(() => runs.Add("first"));
        queue.Run();
        closing = true;
        post(() => runs.Add("second"));
        queue.Run();
        closing = false;
        post(() => runs.Add("third"));
        queue.Run();

        Assert.Equal(["first", "third"], runs);
    }
}

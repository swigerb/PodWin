using PodWin.Core;
using PodWin.Core.Shells;

namespace PodWin.Presentation;

/// <summary>How many shells are open and how many are still opening. A shell that is still opening has no <c>wslc</c> yet.</summary>
public readonly record struct ShellCounts(int Open, int Opening)
{
    public static ShellCounts None => default;

    public int Total => Open + Opening;

    public bool IsNone => Total == 0;
}

/// <summary>
/// One shell that PodWin has started or is starting: its session and container, the name of the container, when it started,
/// and how far it is. It holds no pipe, no window and no process. The questions that PodWin asks give counts
/// (<see cref="ShellCounts"/>), which come from the session and the container ID. No question reads the name or the start
/// time.
/// </summary>
public sealed record OpenShell(
    long Number, RuntimeSession Session, string ContainerId, string ContainerName, DateTimeOffset StartedAt,
    ShellLaunchState State)
{
    /// <summary>Windows Terminal started, and <c>wslc</c> did not report that it runs yet.</summary>
    public bool IsOpening => State == ShellLaunchState.Pending;

    /// <summary>
    /// The shell is not past its first seconds: <c>wslc</c> is not known to have run for the whole first window yet.
    /// The page says "Opening shell…" until then.
    /// </summary>
    public bool IsStarting => State is ShellLaunchState.Pending or ShellLaunchState.Running;
}

/// <summary>
/// PodWin's list of the shells that are open and the shells that are pending. A pending shell counts as open, so a
/// question that asks "is anything open?" never misses one that is about to be. The list is not saved. A shell stays in
/// it from the moment that the person confirms until its launch ends, whatever way it ends, and then it is gone: the entry
/// keeps no page, no dialog and no pipe, and a state that arrives after the end changes nothing.
/// </summary>
public sealed class OpenShellList(TimeProvider? timeProvider = null)
{
    private readonly Lock gate = new();
    private readonly List<OpenShell> shells = [];
    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;
    private long last;

    /// <summary>Raised after the list changed. It can come from any thread.</summary>
    public event EventHandler? Changed;

    /// <summary>The shells in the order that they were started. This is a copy.</summary>
    public IReadOnlyList<OpenShell> Shells
    {
        get
        {
            lock (gate)
                return [.. shells];
        }
    }

    public ShellCounts Counts => CountsWhere(_ => true);

    /// <summary>A shell is still in its first seconds. The page says "Opening shell…" while that is true.</summary>
    public bool IsAnyStarting
    {
        get
        {
            lock (gate)
                return shells.Any(shell => shell.IsStarting);
        }
    }

    public ShellCounts CountsIn(RuntimeSession? session) =>
        session is null ? ShellCounts.None : CountsWhere(shell => shell.Session == session);

    public ShellCounts CountsFor(RuntimeSession? session, string? containerId) =>
        session is null || string.IsNullOrEmpty(containerId)
            ? ShellCounts.None
            : CountsWhere(shell => shell.Session == session &&
                string.Equals(shell.ContainerId, containerId, StringComparison.Ordinal));

    /// <summary>
    /// Adds a shell as pending. The caller reports the states of its launch to the handle and ends it when the launch ends.
    /// </summary>
    public OpenShellHandle Begin(RuntimeSession session, string containerId, string containerName)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentException.ThrowIfNullOrEmpty(containerId);
        ArgumentNullException.ThrowIfNull(containerName);
        long number;
        lock (gate)
        {
            number = ++last;
            shells.Add(new(number, session, containerId, containerName, clock.GetUtcNow(), ShellLaunchState.Pending));
        }
        RaiseChanged();
        return new(this, number);
    }

    /// <summary>
    /// A state of the launch. Pending, Running and Opened move a shell forward and never back, so a late or repeated state
    /// changes nothing. Any other state is an end, and the shell leaves the list.
    /// </summary>
    internal void Report(long number, ShellLaunchState state)
    {
        var changed = false;
        lock (gate)
        {
            var index = shells.FindIndex(shell => shell.Number == number);
            if (index < 0)
                return;
            if (IsRunningState(state))
            {
                if (Rank(state) > Rank(shells[index].State))
                {
                    shells[index] = shells[index] with { State = state };
                    changed = true;
                }
            }
            else
            {
                shells.RemoveAt(index);
                changed = true;
            }
        }
        if (changed)
            RaiseChanged();
    }

    internal void Remove(long number)
    {
        bool removed;
        lock (gate)
            removed = shells.RemoveAll(shell => shell.Number == number) > 0;
        if (removed)
            RaiseChanged();
    }

    private ShellCounts CountsWhere(Func<OpenShell, bool> match)
    {
        lock (gate)
        {
            var matches = shells.Where(match).ToArray();
            return new(matches.Count(shell => !shell.IsOpening), matches.Count(shell => shell.IsOpening));
        }
    }

    private void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

    private static bool IsRunningState(ShellLaunchState state) =>
        state is ShellLaunchState.Pending or ShellLaunchState.Running or ShellLaunchState.Opened;

    private static int Rank(ShellLaunchState state) => state switch
    {
        ShellLaunchState.Pending => 0,
        ShellLaunchState.Running => 1,
        _ => 2
    };
}

/// <summary>One shell in the list, as its launch sees it. Ending it more than once is harmless.</summary>
public sealed class OpenShellHandle : IDisposable
{
    private readonly OpenShellList list;

    internal OpenShellHandle(OpenShellList list, long number)
    {
        this.list = list;
        Number = number;
    }

    public long Number { get; }

    /// <summary>The state that the launch reported. An end state removes the shell.</summary>
    public void Report(ShellLaunchState state) => list.Report(Number, state);

    /// <summary>The launch ended. Nothing that arrives afterwards brings the shell back.</summary>
    public void End() => list.Remove(Number);

    public void Dispose() => End();
}

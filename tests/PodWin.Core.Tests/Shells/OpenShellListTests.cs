using PodWin.Core;
using PodWin.Core.Shells;
using PodWin.Presentation;

namespace PodWin.Core.Tests.Shells;

public sealed class OpenShellListTests
{
    private static readonly RuntimeSession podWin = new(70, "PodWin");
    private static readonly RuntimeSession other = new(71, "Other");
    private const string first = "1111111111111111111111111111111111111111111111111111111111111111";
    private const string second = "2222222222222222222222222222222222222222222222222222222222222222";

    public static TheoryData<ShellLaunchState> EndStates()
    {
        var data = new TheoryData<ShellLaunchState>();
        foreach (var state in Enum.GetValues<ShellLaunchState>().Where(IsEnd))
            data.Add(state);
        return data;
    }

    private static bool IsEnd(ShellLaunchState state) =>
        state is not (ShellLaunchState.Pending or ShellLaunchState.Running or ShellLaunchState.Opened);

    [Fact]
    public void AShellThatBeginsIsPendingAndCountsAsOpening()
    {
        var list = new OpenShellList();

        using var handle = list.Begin(podWin, first, "web");

        Assert.Equal(new ShellCounts(Open: 0, Opening: 1), list.Counts);
        Assert.True(list.IsAnyStarting);
        var shell = Assert.Single(list.Shells);
        Assert.Equal(ShellLaunchState.Pending, shell.State);
        Assert.True(shell.IsOpening);
        Assert.Equal(("web", first, podWin), (shell.ContainerName, shell.ContainerId, shell.Session));
    }

    [Fact]
    public void ARunningShellCountsAsOpenButStillCountsAsStartingUntilItIsOpened()
    {
        var list = new OpenShellList();
        using var handle = list.Begin(podWin, first, "web");

        handle.Report(ShellLaunchState.Running);

        Assert.Equal(new ShellCounts(1, 0), list.Counts);
        Assert.True(list.IsAnyStarting);

        handle.Report(ShellLaunchState.Opened);

        Assert.Equal(new ShellCounts(1, 0), list.Counts);
        Assert.False(list.IsAnyStarting);
        Assert.Equal(ShellLaunchState.Opened, Assert.Single(list.Shells).State);
    }

    [Fact]
    public void AStateThatIsLateOrRepeatedNeverMovesAShellBack()
    {
        var list = new OpenShellList();
        using var handle = list.Begin(podWin, first, "web");
        handle.Report(ShellLaunchState.Opened);
        var changes = 0;
        list.Changed += (_, _) => changes++;

        handle.Report(ShellLaunchState.Pending);
        handle.Report(ShellLaunchState.Running);
        handle.Report(ShellLaunchState.Opened);

        Assert.Equal(0, changes);
        Assert.Equal(ShellLaunchState.Opened, Assert.Single(list.Shells).State);
        Assert.False(list.IsAnyStarting);
    }

    [Theory]
    [MemberData(nameof(EndStates))]
    public void EveryEndStateTakesTheShellOutOfTheList(ShellLaunchState state)
    {
        var list = new OpenShellList();
        using var handle = list.Begin(podWin, first, "web");
        handle.Report(ShellLaunchState.Opened);

        handle.Report(state);

        Assert.Empty(list.Shells);
        Assert.True(list.Counts.IsNone);
        Assert.False(list.IsAnyStarting);
    }

    [Theory]
    [MemberData(nameof(EndStates))]
    public void AnEndStateRemovesAShellThatNeverOpenedToo(ShellLaunchState state)
    {
        var list = new OpenShellList();
        using var handle = list.Begin(podWin, first, "web");

        handle.Report(state);

        Assert.Empty(list.Shells);
    }

    [Fact]
    public void AStateThatArrivesAfterTheEndDoesNotBringTheShellBack()
    {
        var list = new OpenShellList();
        var handle = list.Begin(podWin, first, "web");
        handle.Report(ShellLaunchState.Declined);
        var changes = 0;
        list.Changed += (_, _) => changes++;

        handle.Report(ShellLaunchState.Opened);
        handle.Report(ShellLaunchState.Running);

        Assert.Empty(list.Shells);
        Assert.Equal(0, changes);
    }

    [Fact]
    public void EndingAShellMoreThanOnceIsHarmlessAndRaisesOneChange()
    {
        var list = new OpenShellList();
        var handle = list.Begin(podWin, first, "web");
        using var keep = list.Begin(podWin, second, "db");
        var changes = 0;
        list.Changed += (_, _) => changes++;

        handle.End();
        handle.End();
        handle.Dispose();
        handle.Report(ShellLaunchState.Ended);

        Assert.Equal(1, changes);
        Assert.Equal(second, Assert.Single(list.Shells).ContainerId);
    }

    [Fact]
    public void CountsBelongToTheSessionAndTheContainerThatTheyAreAskedFor()
    {
        var list = new OpenShellList();
        using var one = list.Begin(podWin, first, "web");
        using var two = list.Begin(podWin, first, "web");
        using var three = list.Begin(podWin, second, "db");
        using var four = list.Begin(other, first, "web");
        two.Report(ShellLaunchState.Opened);
        three.Report(ShellLaunchState.Running);

        Assert.Equal(new ShellCounts(2, 2), list.Counts);
        Assert.Equal(new ShellCounts(2, 1), list.CountsIn(podWin));
        Assert.Equal(new ShellCounts(0, 1), list.CountsIn(other));
        Assert.Equal(new ShellCounts(1, 1), list.CountsFor(podWin, first));
        Assert.Equal(new ShellCounts(1, 0), list.CountsFor(podWin, second));
        Assert.Equal(new ShellCounts(0, 1), list.CountsFor(other, first));
        Assert.True(list.CountsFor(other, second).IsNone);
    }

    [Fact]
    public void ASessionWithTheSameNameButAnotherIdIsAnotherSession()
    {
        var list = new OpenShellList();
        using var handle = list.Begin(podWin, first, "web");

        Assert.True(list.CountsIn(new RuntimeSession(99, podWin.Name)).IsNone);
        Assert.True(list.CountsFor(new RuntimeSession(99, podWin.Name), first).IsNone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NoSessionOrNoContainerCountsNothing(bool noSession)
    {
        var list = new OpenShellList();
        using var handle = list.Begin(podWin, first, "web");

        var counts = noSession ? list.CountsIn(null) : list.CountsFor(podWin, "");

        Assert.True(counts.IsNone);
        Assert.True(list.CountsFor(null, first).IsNone);
        Assert.True(list.CountsFor(podWin, null).IsNone);
    }

    [Fact]
    public void TheListIsCountedAtTheMomentOfTheQuestionAndNotAtTheMomentOfTheLaunch()
    {
        var list = new OpenShellList();
        using var handle = list.Begin(podWin, first, "web");
        var before = list.Counts;

        handle.Report(ShellLaunchState.Opened);
        var open = list.Counts;
        handle.End();

        Assert.Equal(new ShellCounts(0, 1), before);
        Assert.Equal(new ShellCounts(1, 0), open);
        Assert.True(list.Counts.IsNone);
    }

    [Fact]
    public void ChangedIsRaisedForEachRealChangeAndOnlyThen()
    {
        var list = new OpenShellList();
        var changes = 0;
        list.Changed += (_, _) => changes++;

        var handle = list.Begin(podWin, first, "web");
        handle.Report(ShellLaunchState.Running);
        handle.Report(ShellLaunchState.Running);
        handle.Report(ShellLaunchState.Opened);
        handle.Report(ShellLaunchState.Ended);
        handle.Report(ShellLaunchState.Ended);

        Assert.Equal(4, changes);
    }

    [Fact]
    public void ANumberIsNeverUsedTwice()
    {
        var list = new OpenShellList();
        var numbers = new List<long>();
        for (var index = 0; index < 20; index++)
        {
            using var handle = list.Begin(podWin, first, "web");
            numbers.Add(handle.Number);
        }

        Assert.Equal(numbers.Distinct().Count(), numbers.Count);
    }

    [Fact]
    public void AShellKeepsOnlyNamesAndStateAndNothingThatCouldKeepAWindowAlive()
    {
        var allowed = new[]
        {
            typeof(long), typeof(RuntimeSession), typeof(string), typeof(DateTimeOffset), typeof(ShellLaunchState), typeof(bool)
        };

        var foreign = typeof(OpenShell).GetProperties()
            .Where(property => !allowed.Contains(property.PropertyType)).Select(property => property.Name).ToArray();
        var fields = typeof(OpenShell).GetFields(
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public |
            System.Reflection.BindingFlags.NonPublic).Where(field => !allowed.Contains(field.FieldType)).ToArray();

        Assert.Empty(foreign);
        Assert.Empty(fields);
    }

    [Fact]
    public void LaunchesThatRunAtTheSameTimeNeverLoseOrKeepAShell()
    {
        var list = new OpenShellList();
        var kept = new System.Collections.Concurrent.ConcurrentBag<OpenShellHandle>();

        Parallel.For(0, 400, index =>
        {
            var handle = list.Begin(podWin, first, "web");
            handle.Report(ShellLaunchState.Running);
            handle.Report(ShellLaunchState.Opened);
            if (index % 2 == 0)
                handle.End();
            else
                kept.Add(handle);
            _ = list.Counts;
        });

        Assert.Equal(new ShellCounts(200, 0), list.Counts);
        foreach (var handle in kept)
            handle.Report(ShellLaunchState.Ended);
        Assert.Empty(list.Shells);
    }

    [Fact]
    public void AShellRecordsWhenItStartedWithTheClockThatItWasGiven()
    {
        var clock = new FixedClock(new DateTimeOffset(2026, 3, 4, 5, 6, 7, TimeSpan.Zero));
        var list = new OpenShellList(clock);

        using var handle = list.Begin(podWin, first, "web");

        Assert.Equal(clock.GetUtcNow(), Assert.Single(list.Shells).StartedAt);
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}

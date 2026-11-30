using System.Collections.ObjectModel;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class LogRenderPlanTests
{
    private static PresentedLogLine Line(long id) => new(new LogLine(id, LogOutput.StandardOutput, $"line {id}", false), []);

    [Fact]
    public void AppendedLinesAreAddedWithoutReset()
    {
        var one = Line(1);
        var two = Line(2);
        var plan = LogRenderPlan.Create([one, two], "", [one, two, Line(3), Line(4)], "");
        Assert.Equal(new LogRenderPlan(false, 0, 2, 2), plan);
    }

    [Fact]
    public void EvictedLeadingLinesAreRemovedThenNewLinesAppended()
    {
        var two = Line(2);
        var three = Line(3);
        var plan = LogRenderPlan.Create([Line(1), two, three], "", [two, three, Line(4)], "");
        Assert.Equal(new LogRenderPlan(false, 1, 2, 1), plan);
    }

    [Fact]
    public void PartiallyEvictedRenderingKeepsSurvivorsWithoutReset()
    {
        var three = Line(3);
        var plan = LogRenderPlan.Create([Line(1), Line(2), three], "", [three, Line(4)], "");
        Assert.Equal(new LogRenderPlan(false, 2, 1, 1), plan);
    }

    [Fact]
    public void FullyEvictedRenderingResets()
    {
        var plan = LogRenderPlan.Create([Line(1), Line(2)], "", [Line(5), Line(6)], "");
        Assert.Equal(new LogRenderPlan(true, 0, 0, 2), plan);
    }

    [Fact]
    public void UnchangedLinesProduceAnEmptyPlan()
    {
        var one = Line(1);
        var two = Line(2);
        var plan = LogRenderPlan.Create([one, two], "", [one, two], "");
        Assert.True(plan.IsEmpty);
        Assert.Equal(new LogRenderPlan(false, 0, 2, 0), plan);
        Assert.Equal(default, LogRenderPlan.Create([], "", [], ""));
    }

    [Fact]
    public void SearchChangeResets()
    {
        var one = Line(1);
        var two = Line(2);
        Assert.Equal(new LogRenderPlan(true, 0, 0, 2), LogRenderPlan.Create([one, two], "a", [one, two], "b"));
        Assert.Equal(new LogRenderPlan(true, 0, 0, 2), LogRenderPlan.Create([one, two], "a", [one, two], "A"));
    }

    [Fact]
    public void RestartWithLowerIdsResets()
    {
        Assert.Equal(new LogRenderPlan(true, 0, 0, 2),
            LogRenderPlan.Create([Line(5), Line(6), Line(7)], "", [Line(1), Line(2)], ""));
        Assert.Equal(new LogRenderPlan(true, 0, 0, 9),
            LogRenderPlan.Create([Line(5), Line(6)], "",
                [Line(1), Line(2), Line(3), Line(4), Line(5), Line(6), Line(7), Line(8), Line(9)], ""));
    }

    [Fact]
    public void ReplacedOrMissingMiddleLineResets()
    {
        var one = Line(1);
        var three = Line(3);
        Assert.Equal(new LogRenderPlan(true, 0, 0, 3),
            LogRenderPlan.Create([one, Line(2), three], "", [one, three, Line(4)], ""));
        var two = Line(2);
        Assert.Equal(new LogRenderPlan(true, 0, 0, 3),
            LogRenderPlan.Create([one, two], "", [one, Line(2), Line(3)], ""));
    }

    [Fact]
    public void EmptyNextClearsRenderedLines()
    {
        Assert.Equal(new LogRenderPlan(true, 0, 0, 0), LogRenderPlan.Create([Line(1)], "", [], ""));
    }

    [Fact]
    public void NullArgumentsThrow()
    {
        var rendered = new[] { Line(1) };
        var next = new[] { Line(1) };
        Assert.Throws<ArgumentNullException>(() => LogRenderPlan.Create(null!, "", next, ""));
        Assert.Throws<ArgumentNullException>(() => LogRenderPlan.Create(rendered, null!, next, ""));
        Assert.Throws<ArgumentNullException>(() => LogRenderPlan.Create(rendered, "", null!, ""));
        Assert.Throws<ArgumentNullException>(() => LogRenderPlan.Create(rendered, "", next, null!));
    }

    [Fact]
    public void ApplyToNullArgumentsThrow()
    {
        var next = new[] { Line(1) };
        var plan = new LogRenderPlan(false, 0, 0, 1);
        var list = Seeded([]);
        Assert.Throws<ArgumentNullException>(() => plan.ApplyTo<PresentedLogLine>(null!, next, line => line));
        Assert.Throws<ArgumentNullException>(() => plan.ApplyTo(list, null!, line => line));
        Assert.Throws<ArgumentNullException>(() => plan.ApplyTo(list, next, null!));
    }

    [Fact]
    public void ApplyToAppendsWithoutClearingOrRemoving()
    {
        var one = Line(1);
        var two = Line(2);
        var next = new[] { one, two, Line(3), Line(4) };
        var list = Seeded([one, two]);

        LogRenderPlan.Create(list.ToArray(), "", next, "").ApplyTo(list, next, line => line);

        Assert.Equal(0, list.Clears);
        Assert.Equal(0, list.Removals);
        Assert.Equal(2, list.Insertions);
        Assert.True(next.SequenceEqual(list, ReferenceEqualityComparer.Instance));
    }

    [Fact]
    public void ApplyToLeavesUnchangedLinesAlone()
    {
        var one = Line(1);
        var two = Line(2);
        var list = Seeded([one, two]);

        LogRenderPlan.Create(list.ToArray(), "", [one, two], "").ApplyTo(list, [one, two], line => line);

        Assert.Equal(0, list.Clears);
        Assert.Equal(0, list.Removals);
        Assert.Equal(0, list.Insertions);
        Assert.Equal([one, two], list);
    }

    [Fact]
    public void ApplyToEvictsLeadingLinesWithOneRemovalEach()
    {
        var three = Line(3);
        var next = new[] { three, Line(4) };
        var list = Seeded([Line(1), Line(2), three]);

        var plan = LogRenderPlan.Create(list.ToArray(), "", next, "");
        plan.ApplyTo(list, next, line => line);

        Assert.Equal(new LogRenderPlan(false, 2, 1, 1), plan);
        Assert.Equal(0, list.Clears);
        Assert.Equal(2, list.Removals);
        Assert.Equal(1, list.Insertions);
        Assert.True(next.SequenceEqual(list, ReferenceEqualityComparer.Instance));
    }

    [Fact]
    public void ApplyToClearsOnceForAFullEvictionFlood()
    {
        var pool = new Dictionary<long, PresentedLogLine>();
        var list = Seeded(Take(pool, 1, 2000));
        var next = Take(pool, 2001, 4000);

        var plan = LogRenderPlan.Create(list.ToArray(), "", next, "");
        plan.ApplyTo(list, next, line => line);

        Assert.Equal(new LogRenderPlan(true, 0, 0, 2000), plan);
        Assert.Equal(1, list.Clears);
        Assert.Equal(0, list.Removals);
        Assert.Equal(2000, list.Insertions);
        Assert.Equal(Ids(next), Ids(list));
    }

    [Fact]
    public void ApplyToRebuildsTheSameLinesAsAFullRenderAcrossRealisticTransitions()
    {
        var pool = new Dictionary<long, PresentedLogLine>();
        var steps = new (string Search, PresentedLogLine[] Next)[]
        {
            ("", Take(pool, 1, 2)),
            ("", Take(pool, 1, 3)),
            ("", Take(pool, 2, 4)),
            ("", Take(pool, 2, 2000)),
            ("", Take(pool, 2001, 4000)),
            ("error", Take(pool, 2001, 4000)),
            ("error", Take(pool, 1, 5)),
            ("error", Take(pool, 1, 5)),
            ("error", Take(pool, 3, 7)),
            ("error", []),
            ("", Take(pool, 1, 3)),
        };
        var list = Seeded([]);
        string renderedSearch = "";

        foreach (var (search, next) in steps)
        {
            var plan = LogRenderPlan.Create(list.ToArray(), renderedSearch, next, search);
            plan.ApplyTo(list, next, line => line);

            Assert.Equal(Ids(next), Ids(list));
            Assert.True(next.SequenceEqual(list, ReferenceEqualityComparer.Instance),
                $"Line instances differ after rendering ids {Ids(next).FirstOrDefault()}..{Ids(next).LastOrDefault()}.");
            renderedSearch = search;
        }
    }

    [Fact]
    public void ApplyToRejectsInconsistentPlansBeforeChangingTheList()
    {
        var next = new[] { Line(1), Line(2) };

        var partial = Seeded([Line(1), Line(2)]);
        Assert.Throws<ArgumentException>(() => new LogRenderPlan(false, 3, 0, 0).ApplyTo(partial, next, line => line));
        Assert.Equal([1L, 2L], Ids(partial));
        Assert.Equal(0, partial.Removals);

        var reset = Seeded([Line(1), Line(2)]);
        Assert.Throws<ArgumentException>(() => new LogRenderPlan(true, 1, 0, 0).ApplyTo(reset, next, line => line));
        Assert.Equal([1L, 2L], Ids(reset));
        Assert.Equal(0, reset.Clears);

        var resetOffset = Seeded([Line(1), Line(2)]);
        Assert.Throws<ArgumentException>(() => new LogRenderPlan(true, 0, 1, 0).ApplyTo(resetOffset, next, line => line));
        Assert.Equal([1L, 2L], Ids(resetOffset));
        Assert.Equal(0, resetOffset.Clears);

        var overrun = Seeded([]);
        Assert.Throws<ArgumentException>(() => new LogRenderPlan(false, 0, 0, 3).ApplyTo(overrun, next, line => line));
        Assert.Empty(overrun);
        Assert.Equal(0, overrun.Insertions);
    }

    private static CountingList<PresentedLogLine> Seeded(PresentedLogLine[] lines)
    {
        var list = new CountingList<PresentedLogLine>();
        foreach (var line in lines)
            list.Add(line);
        list.ResetCounts();
        return list;
    }

    private static PresentedLogLine[] Take(Dictionary<long, PresentedLogLine> pool, long first, long last) =>
        Span(first, last).Select(id => pool.TryGetValue(id, out var line) ? line : (pool[id] = Line(id))).ToArray();

    private static long[] Span(long first, long last) =>
        Enumerable.Range(0, checked((int)(last - first + 1))).Select(offset => first + offset).ToArray();

    private static long[] Ids(IEnumerable<PresentedLogLine> lines) => lines.Select(line => line.Line.Id).ToArray();

    private sealed class CountingList<T> : Collection<T>
    {
        public int Clears { get; private set; }
        public int Removals { get; private set; }
        public int Insertions { get; private set; }

        public void ResetCounts() => Clears = Removals = Insertions = 0;

        protected override void ClearItems()
        {
            Clears++;
            base.ClearItems();
        }

        protected override void RemoveItem(int index)
        {
            Removals++;
            base.RemoveItem(index);
        }

        protected override void InsertItem(int index, T item)
        {
            Insertions++;
            base.InsertItem(index, item);
        }
    }
}

using System.Runtime.Versioning;
using PodWin.Core.ContainerCopy;

namespace PodWin.Core.Tests;

/// <summary>The walk of a source that a copy into a container reads, when a folder in it is changed meanwhile.</summary>
[SupportedOSPlatform("windows")]
public sealed class ContainerUploadWalkRobustnessTests
{
    private static ContainerUploadRefusal RefusalOf(Action plan) =>
        Assert.Throws<ContainerUploadRefusedException>(plan).Reason;

    // Windows also refuses to move a folder that has an open handle somewhere below it, whoever holds it. So the walk
    // is looked at when the handle of a name was closed again: then the folder that is listed is held by the pin only.
    [Fact]
    public void TheFolderThatTheWalkListsIsHeldSoNothingCanMoveOrDeleteItBetweenTwoNames()
    {
        using var source = new UploadSource();
        source.Write(Path.Combine("sub", "inner", "a.txt"), "a");
        source.Write(Path.Combine("sub", "inner", "b.txt"), "b");
        source.Write("top.txt", "t");
        var blocked = new List<string>();

        void Try(string name, string path)
        {
            try
            {
                Directory.Move(path, path + "-moved");
                blocked.Add(name + " was moved");
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                blocked.Add(name);
            }
        }

        var plan = ContainerUploadPlanner.Plan(source.Folder, PodWinStorageGuard.None, null, new WalkHooks(AfterChildClosed: closed =>
        {
            // a.txt is the first name of the deepest folder, and b.txt is still to come.
            if (!closed.EndsWith("a.txt", StringComparison.Ordinal))
                return;
            Try("inner", Path.Combine(source.Folder, "sub", "inner"));
        }), CancellationToken.None);

        Assert.Equal(["inner"], blocked);
        Assert.Equal(3, plan.FileCount);
    }

    [Theory]
    [InlineData("junction")]
    [InlineData("another folder with the same name")]
    public void AFolderThatIsExchangedBetweenItsCheckAndItsListingEndsThePlan(string exchange)
    {
        using var source = new UploadSource();
        source.Write(Path.Combine("sub", "a.txt"), "a");
        var other = Path.Combine(source.Root, "other");
        Directory.CreateDirectory(other);
        File.WriteAllText(Path.Combine(other, "secret.txt"), "secret");
        File.WriteAllText(Path.Combine(other, "a.txt"), "a");
        var sub = Path.Combine(source.Folder, "sub");

        var refusal = RefusalOf(() => ContainerUploadPlanner.Plan(
            source.Folder, PodWinStorageGuard.None, null, new WalkHooks(AfterChildOpened: opened =>
            {
                if (!opened.EndsWith("sub", StringComparison.Ordinal))
                    return;
                // The folder was a plain folder when it was checked. Now another program changes it, before the walk holds it.
                Directory.Move(sub, sub + "-old");
                if (exchange == "junction")
                    PrivateSessionStorageTests.CreateJunction(sub, other);
                else
                {
                    Directory.CreateDirectory(sub);
                    File.WriteAllText(Path.Combine(sub, "a.txt"), "a");
                }
            }), CancellationToken.None));

        Assert.Equal(ContainerUploadRefusal.SourceChanged, refusal);
    }

    [Fact]
    public void AFolderWithMoreItemsThanTheCopyMayHaveIsRefusedBeforeAllItsNamesAreRead()
    {
        using var source = new UploadSource();
        for (var index = 0; index < 400; index++)
            source.Write($"f{index:000}.txt", "x");
        var read = 0;

        var refusal = RefusalOf(() => ContainerUploadPlanner.Plan(
            source.Folder, PodWinStorageGuard.None, new ContainerUploadLimits { MaxEntries = 20 },
            new WalkHooks(AfterNameListed: _ => read++), CancellationToken.None));

        Assert.Equal(ContainerUploadRefusal.TooManyEntries, refusal);
        // The folder itself is one of the 20, so 19 names fit, and the 20th that is read is the one that does not.
        Assert.Equal(20, read);
    }

    [Fact]
    public void AFolderThatFitsTheLimitExactlyIsStillPlannedWholeAndInOrder()
    {
        using var source = new UploadSource();
        foreach (var name in new[] { "c.txt", "a.txt", "b.txt" })
            source.Write(name, "x");

        var plan = ContainerUploadPlanner.Plan(
            source.Folder, PodWinStorageGuard.None, new ContainerUploadLimits { MaxEntries = 4 });

        Assert.Equal(["src", "src/a.txt", "src/b.txt", "src/c.txt"], plan.Entries.Select(entry => entry.Name));
    }

    [Theory]
    [InlineData("x", 60, true)]
    [InlineData("x", 61, false)]
    [InlineData("é", 30, true)]
    [InlineData("é", 31, false)]
    public void AnEntryIsLimitedInUtf8BytesOfItsWholePathInTheContainer(string character, int count, bool accepted)
    {
        using var source = new UploadSource();
        source.Write(string.Concat(Enumerable.Repeat(character, count)), "x");
        var limits = new ContainerUploadLimits { MaxPathBytes = 64 };

        if (accepted)
            Assert.Equal(1, ContainerUploadPlanner.Plan(source.Folder, PodWinStorageGuard.None, limits).FileCount);
        else
            Assert.Equal(ContainerUploadRefusal.NameNotRepresentable,
                RefusalOf(() => ContainerUploadPlanner.Plan(source.Folder, PodWinStorageGuard.None, limits)));
    }

    [Theory]
    [InlineData("a", 53, true)]
    [InlineData("a", 52, false)]
    [InlineData("é", 58, true)]
    [InlineData("é", 57, false)]
    public void TheNamesOfAllEntriesTogetherAreLimitedInUtf8BytesBeforeMoreAreKept(string letter, long limit, bool accepted)
    {
        using var source = new UploadSource();
        // "src" is 3 bytes. Each of the five paths is "src/" and a name of 6 bytes, or of 7 with "é", which has two: 53 and 58 bytes.
        for (var index = 1; index <= 5; index++)
            source.Write($"{letter}{index}.txt", "x");
        var limits = new ContainerUploadLimits { MaxTotalNameBytes = limit };

        if (accepted)
            Assert.Equal(5, ContainerUploadPlanner.Plan(source.Folder, PodWinStorageGuard.None, limits).FileCount);
        else
            Assert.Equal(ContainerUploadRefusal.NamesTooLong,
                RefusalOf(() => ContainerUploadPlanner.Plan(source.Folder, PodWinStorageGuard.None, limits)));
    }

    [Fact]
    public void ThePlanKeepsNoPathForAnEntryAndWorksOutWhereEachOneIs()
    {
        using var source = new UploadSource();
        var top = source.Write("a.txt", "a");
        var deep = source.Write(Path.Combine("sub", "inner", "b.txt"), "b");

        var plan = ContainerUploadPlanner.Plan(source.Folder, PodWinStorageGuard.None);
        var single = ContainerUploadPlanner.Plan(top, PodWinStorageGuard.None);

        Assert.Equal(
            [source.Folder, top, Path.Combine(source.Folder, "sub"), Path.Combine(source.Folder, "sub", "inner"), deep],
            plan.Entries.OrderBy(entry => entry.Name, StringComparer.Ordinal).Select(plan.PathOf));
        Assert.Equal(top, single.PathOf(Assert.Single(single.Entries)));
    }
}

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
}

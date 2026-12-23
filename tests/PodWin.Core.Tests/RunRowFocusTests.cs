using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// Where the keyboard goes when a row of the Run form is added or removed. The dialog only looks the control up by name and
// focuses it; which control and which row are decided here, so the decisions are tested without WinUI.
public sealed class RunRowFocusTests
{
    [Theory]
    [InlineData(0, 3, 0)]
    [InlineData(1, 3, 1)]
    [InlineData(2, 3, 2)]
    [InlineData(3, 3, 2)]
    [InlineData(0, 1, 0)]
    [InlineData(1, 1, 0)]
    public void ARemovalPassesTheFocusToTheRowThatTookItsPlaceElseToTheRowBefore(int removedIndex, int remaining, int expected) =>
        Assert.Equal(expected, RunRowFocus.RowAfterRemoval(removedIndex, remaining));

    [Theory]
    [InlineData(0, 0)]
    [InlineData(4, 0)]
    [InlineData(0, -1)]
    [InlineData(-1, 3)]
    public void WithNoRowLeftTheFocusGoesToTheButtonThatAddsOne(int removedIndex, int remaining) =>
        Assert.Null(RunRowFocus.RowAfterRemoval(removedIndex, remaining));

    [Fact]
    public void EveryKindOfRowHasItsOwnFirstInputAndNothingElseHasOne()
    {
        var model = RunFormFixtures.Create(new RunFormServices
        {
            Folders = new RunFormFixtures.FakeFolders(_ => RunFolderProblem.None),
            CurrentVolumeNames = () => ["data"]
        });
        model.PublishPort = true;

        Assert.Equal("RowHostPortBox", RunRowFocus.FirstInput(model.AddPort()));
        Assert.Equal("VariableNameBox", RunRowFocus.FirstInput(model.AddEnvironment()));
        Assert.Equal("MountFolderBox", RunRowFocus.FirstInput(model.AddFolder()));
        Assert.Equal("MountVolumeBox", RunRowFocus.FirstInput(model.AddVolume()));
        Assert.Null(RunRowFocus.FirstInput(null));
        Assert.Null(RunRowFocus.FirstInput("a row of another kind"));
    }

    // The form's own list of rows is where the dialog takes the index from, so the answer has to fit a list that really lost a row.
    [Fact]
    public void TheIndexThatARemovalGivesIsAValidRowOfTheListThatIsLeft()
    {
        var model = RunFormFixtures.Create();
        model.PublishPort = true;
        var rows = new[] { model.AddPort()!, model.AddPort()!, model.AddPort()! };

        foreach (var removed in new[] { rows[1], rows[2], rows[0] })
        {
            var index = model.MorePorts.IndexOf(removed);
            model.RemovePort(removed);

            var next = RunRowFocus.RowAfterRemoval(index, model.MorePorts.Count);
            if (model.MorePorts.Count == 0)
                Assert.Null(next);
            else
                Assert.InRange(next!.Value, 0, model.MorePorts.Count - 1);
        }
    }
}

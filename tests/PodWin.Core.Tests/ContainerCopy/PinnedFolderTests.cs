using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using PodWin.Core.ContainerCopy;

namespace PodWin.Core.Tests;

/// <summary>
/// The pin of a folder, with real folders, files and junctions in a folder of the test. A folder that is held is the one
/// that was checked: nothing can move it, and whatever is opened below it has to be at exactly its place.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class PinnedFolderTests
{
    private static PinProblem ProblemOf(Action action) => Assert.Throws<PinnedFolderException>(action).Problem;

    [Fact]
    public void AFolderThatIsChosenThroughALinkIsTheFolderThatTheLinkLeadsTo()
    {
        using var folder = new CopyTestFolder();
        var junction = folder.Combine("via-junction");
        PrivateSessionStorageTests.CreateJunction(junction, folder.Target);

        using var pin = PinnedFolder.OpenResolved(junction);
        using var direct = PinnedFolder.OpenResolved(folder.Target);

        Assert.Equal(direct.FinalPath, pin.FinalPath, ignoreCase: true);
        Assert.Equal(direct.Identity, pin.Identity);
    }

    [Theory]
    [InlineData("junction", "IsLink")]
    [InlineData("file", "NotAFolder")]
    [InlineData("missing", "Missing")]
    public void AFolderThatIsOpenedByItsOwnNameIsNeverALinkAFileOrNothing(string kind, string problem)
    {
        using var folder = new CopyTestFolder();
        var path = folder.Combine(kind);
        if (kind == "junction")
            PrivateSessionStorageTests.CreateJunction(path, folder.Target);
        else if (kind == "file")
            File.WriteAllText(path, "not a folder");

        Assert.Equal(Enum.Parse<PinProblem>(problem), ProblemOf(() => PinnedFolder.OpenOwn(path)));
    }

    [Fact]
    public void ThePinNamesTheRealPlaceWhateverTheSpellingOfThePath()
    {
        using var folder = new CopyTestFolder();
        Directory.CreateDirectory(Path.Combine(folder.Target, "Mixed Case Folder"));

        using var pin = PinnedFolder.OpenOwn(Path.Combine(folder.Target, "MIXED CASE FOLDER"));

        // The name is the one that Windows keeps, not the one that the path spelled.
        Assert.Equal("Mixed Case Folder", Path.GetFileName(NativeFiles.ToDisplayPath(pin.FinalPath)));
    }

    [Fact]
    public void AChildHasToBeTheFolderThatWasRecordedAndNotAnotherFolderWithTheSameName()
    {
        using var folder = new CopyTestFolder();
        using var parent = PinnedFolder.OpenResolved(folder.Target);
        var recorded = parent.CreateChild("data")!;
        var identity = recorded.Identity;
        recorded.Dispose();

        using (parent.OpenChild("data", identity))
        {
        }

        Directory.Delete(Path.Combine(folder.Target, "data"));
        Directory.CreateDirectory(Path.Combine(folder.Target, "data"));
        Assert.Equal(PinProblem.Changed, ProblemOf(() => parent.OpenChild("data", identity)));
        // Without a record, any folder of that name is a folder.
        using (parent.OpenChild("data"))
        {
        }
    }

    [Fact]
    public void AChildThatIsALinkIsRefusedAndOneThatIsGoneIsMissing()
    {
        using var folder = new CopyTestFolder();
        using var parent = PinnedFolder.OpenResolved(folder.Target);
        PrivateSessionStorageTests.CreateJunction(Path.Combine(folder.Target, "link"), folder.Root);

        Assert.Equal(PinProblem.IsLink, ProblemOf(() => parent.OpenChild("link")));
        Assert.Equal(PinProblem.Missing, ProblemOf(() => parent.OpenChild("nothing")));
    }

    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData(@"a\b")]
    [InlineData("a/b")]
    [InlineData("c:")]
    [InlineData("a:stream")]
    [InlineData("a\0b")]
    public void AnItemIsNamedByOnePartOfAPathAndNothingElse(string name)
    {
        using var folder = new CopyTestFolder();
        using var parent = PinnedFolder.OpenResolved(folder.Target);

        Assert.Throws<ArgumentException>(() => parent.ChildPath(name));
        Assert.Throws<ArgumentException>(() => parent.OpenChild(name));
        Assert.Throws<ArgumentException>(() => parent.CreateFile(name));
    }

    [Fact]
    public void ANewFolderOrFileNeverReplacesAnythingThatIsThereWhateverItIsCalled()
    {
        using var folder = new CopyTestFolder();
        using var parent = PinnedFolder.OpenResolved(folder.Target);
        File.WriteAllText(Path.Combine(folder.Target, "file.txt"), "mine");
        Directory.CreateDirectory(Path.Combine(folder.Target, "Existing Folder"));

        Assert.Null(parent.CreateChild("Existing Folder"));
        Assert.Null(parent.CreateChild("EXISTING FOLDER"));
        Assert.Null(parent.CreateChild("file.txt"));
        Assert.Equal(PinProblem.Exists, ProblemOf(() => parent.CreateFile("file.txt").Dispose()));
        Assert.Equal(PinProblem.Exists, ProblemOf(() => parent.CreateFile("Existing Folder").Dispose()));
        Assert.Equal("mine", File.ReadAllText(Path.Combine(folder.Target, "file.txt")));
    }

    [Fact]
    public void ANewFileIsCreatedInThisFolderEmptyAndSharedWithNobody()
    {
        using var folder = new CopyTestFolder();
        using var parent = PinnedFolder.OpenResolved(folder.Target);

        using var file = parent.CreateFile("new.txt");

        var path = Path.Combine(folder.Target, "new.txt");
        Assert.True(File.Exists(path));
        Assert.Equal(0, new FileInfo(path).Length);
        Assert.Throws<IOException>(() => File.OpenRead(path));
        Assert.True(parent.IsChildPath(NativeFiles.FinalPath(file), "new.txt"));
    }

    [Fact]
    public void AFolderThatBecameALinkWhereItStandsIsFoundByAskingItAgain()
    {
        using var folder = new CopyTestFolder();
        var outside = folder.Combine("outside");
        Directory.CreateDirectory(outside);
        using var parent = PinnedFolder.OpenResolved(folder.Target);
        using var child = parent.CreateChild("sub")!;
        child.EnsureUnchanged();

        FolderSwap.ConvertToJunctionInPlace(Path.Combine(folder.Target, "sub"), outside);

        Assert.Equal(PinProblem.Changed, ProblemOf(child.EnsureUnchanged));
        Assert.Equal(PinProblem.Changed, ProblemOf(() => child.CreateFile("x.txt").Dispose()));
        Assert.Empty(Directory.EnumerateFileSystemEntries(outside));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ANewItemThatLandedWhereALinkLeadsIsDeletedAgainAndRefused(bool isFolder)
    {
        using var folder = new CopyTestFolder();
        var outside = folder.Combine("outside");
        Directory.CreateDirectory(outside);
        var parentPath = Path.Combine(folder.Target, "parent");
        Directory.CreateDirectory(parentPath);
        using var parent = PinnedFolder.OpenOwn(parentPath);
        // After the folder was checked and before something is created in it, a program turns it into a link where it stands.
        parent.BeforeCreate = () => FolderSwap.ConvertToJunctionInPlace(parentPath, outside);

        var problem = ProblemOf(() =>
        {
            if (isFolder)
                parent.CreateChild("new")?.Dispose();
            else
                parent.CreateFile("new").Dispose();
        });

        // The item was made where the link leads. It is gone again, so nothing stays outside the folder that PodWin holds.
        Assert.Equal(PinProblem.Changed, problem);
        Assert.Empty(Directory.EnumerateFileSystemEntries(outside));
    }

    [Fact]
    public void AHeldFolderCanNotBeMovedOrDeletedAndNeitherCanTheFoldersAboveIt()
    {
        using var folder = new CopyTestFolder();
        var deep = Path.Combine(folder.Target, "one", "two");
        Directory.CreateDirectory(deep);
        using var pin = PinnedFolder.OpenOwn(deep);

        Assert.True(Blocks(() => Directory.Move(deep, deep + "-moved")), "The held folder was moved.");
        Assert.True(Blocks(() => Directory.Delete(deep)), "The held folder was deleted.");
        Assert.True(Blocks(() => Directory.Move(Path.Combine(folder.Target, "one"), Path.Combine(folder.Target, "other"))),
            "A folder above the held one was moved.");
        Assert.True(Blocks(() => Directory.Move(folder.Target, folder.Root + "-moved")), "A folder far above the held one was moved.");
    }

    private static bool Blocks(Action change)
    {
        try
        {
            change();
            return false;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    [Fact]
    public void ANameThatAShortNameOfAnotherFolderMatchesIsNotANewFolder()
    {
        using var folder = new CopyTestFolder();
        var longName = Directory.CreateDirectory(Path.Combine(folder.Target, "Long Folder Name")).FullName;
        var shortName = ShortNameOf(longName);
        if (shortName is null)
        {
            // This drive creates no short names, so no name can match one.
            return;
        }

        using var parent = PinnedFolder.OpenResolved(folder.Target);

        Assert.Null(parent.CreateChild(shortName));
        Assert.Equal([longName], Directory.GetDirectories(folder.Target));
    }

    [Fact]
    public void AFolderOfACloudServiceIsAFolderAndAnyOtherKindOfLinkIsNot()
    {
        using var folder = new CopyTestFolder();
        var cloud = Directory.CreateDirectory(Path.Combine(folder.Target, "cloud")).FullName;
        var other = Directory.CreateDirectory(Path.Combine(folder.Target, "other")).FullName;
        FolderSwap.SetReparseTag(cloud, 0x9000001A);
        FolderSwap.SetReparseTag(other, 0x80000023);
        using var parent = PinnedFolder.OpenResolved(folder.Target);

        using (parent.OpenChild("cloud"))
        {
        }

        Assert.Equal(PinProblem.IsLink, ProblemOf(() => parent.OpenChild("other")));
    }

    [Theory]
    [InlineData(0x9000001Au, true)]
    [InlineData(0x9000101Au, true)]
    [InlineData(0x9000F01Au, true)]
    [InlineData(0x9000001Bu, false)]
    [InlineData(0x8000001Au, false)]
    [InlineData(0xA000000Cu, false)]
    [InlineData(0xA0000003u, false)]
    [InlineData(0x80000023u, false)]
    [InlineData(0u, false)]
    public void OnlyTheTagsOfCloudServicesAreCloudTags(uint tag, bool cloud)
    {
        Assert.Equal(cloud, NativeFiles.IsCloudTag(tag));
    }

    [Fact]
    public void TheNamesOfAHeldFolderAreItsItemsAndNoOthers()
    {
        using var folder = new CopyTestFolder();
        File.WriteAllText(Path.Combine(folder.Target, "a.txt"), "a");
        Directory.CreateDirectory(Path.Combine(folder.Target, ".hidden folder"));
        using var parent = PinnedFolder.OpenResolved(folder.Target);

        Assert.Equal([".hidden folder", "a.txt"], parent.ListNames().Order(StringComparer.Ordinal));
    }

    private static string? ShortNameOf(string longPath)
    {
        var buffer = new char[1024];
        var length = GetShortPathNameW(longPath, buffer, buffer.Length);
        if (length == 0)
            return null;
        var shortName = Path.GetFileName(new string(buffer, 0, (int)length));
        return string.Equals(shortName, Path.GetFileName(longPath), StringComparison.OrdinalIgnoreCase) ? null : shortName;
    }

    [DllImport("kernel32.dll", EntryPoint = "GetShortPathNameW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetShortPathNameW(string longPath, [Out] char[] shortPath, int length);
}

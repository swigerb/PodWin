using PodWin.Core.ContainerCopy;

namespace PodWin.Core.Tests;

public sealed class ContainerCopyNamesTests
{
    [Theory]
    [InlineData("data/a.txt", false, new[] { "data", "a.txt" })]
    [InlineData("data/", true, new[] { "data" })]
    [InlineData("data/sub/", true, new[] { "data", "sub" })]
    [InlineData(".hidden/.env", false, new[] { ".hidden", ".env" })]
    [InlineData("data/é-日本語 with spaces.txt", false, new[] { "data", "é-日本語 with spaces.txt" })]
    [InlineData("data/ leading space", false, new[] { "data", " leading space" })]
    [InlineData("data/COM10", false, new[] { "data", "COM10" })]
    [InlineData("data/CONSOLE", false, new[] { "data", "CONSOLE" })]
    [InlineData("data/$MFT-notes", false, new[] { "data", "$MFT-notes" })]
    public void AStorableNameIsSplitIntoItsParts(string name, bool isDirectory, string[] expected)
    {
        Assert.Null(ContainerCopyNames.TrySplit(name, isDirectory, 255, out var parts));
        Assert.Equal(expected, parts);
    }

    [Theory]
    [InlineData("/x", false, ContainerCopyRefusal.AbsoluteName)]
    [InlineData("../x", false, ContainerCopyRefusal.ParentFolder)]
    [InlineData("x/..", true, ContainerCopyRefusal.ParentFolder)]
    [InlineData("x/../y", false, ContainerCopyRefusal.ParentFolder)]
    [InlineData("", false, ContainerCopyRefusal.InvalidName)]
    [InlineData("x/", false, ContainerCopyRefusal.InvalidName)]
    [InlineData("x//y", false, ContainerCopyRefusal.InvalidName)]
    [InlineData("./x", false, ContainerCopyRefusal.InvalidName)]
    [InlineData("x/./y", false, ContainerCopyRefusal.InvalidName)]
    [InlineData("C:\\x", false, ContainerCopyRefusal.UnstorableName)]
    [InlineData("\\\\server\\share", false, ContainerCopyRefusal.UnstorableName)]
    [InlineData("x/C:y", false, ContainerCopyRefusal.UnstorableName)]
    [InlineData("x/file.txt:stream", false, ContainerCopyRefusal.UnstorableName)]
    [InlineData("x/file::$DATA", false, ContainerCopyRefusal.UnstorableName)]
    [InlineData("x/CON", false, ContainerCopyRefusal.ReservedName)]
    [InlineData("x/prn", false, ContainerCopyRefusal.ReservedName)]
    [InlineData("x/Aux.log", false, ContainerCopyRefusal.ReservedName)]
    [InlineData("x/NUL.tar.gz", false, ContainerCopyRefusal.ReservedName)]
    [InlineData("x/COM0", false, ContainerCopyRefusal.ReservedName)]
    [InlineData("x/COM9.txt", false, ContainerCopyRefusal.ReservedName)]
    [InlineData("x/LPT1", false, ContainerCopyRefusal.ReservedName)]
    [InlineData("x/CON .txt", false, ContainerCopyRefusal.ReservedName)]
    [InlineData("x/CON.", false, ContainerCopyRefusal.ReservedName)]
    [InlineData("x/CONOUT$", false, ContainerCopyRefusal.ReservedName)]
    [InlineData("x/CLOCK$", false, ContainerCopyRefusal.ReservedName)]
    [InlineData("x/name.", false, ContainerCopyRefusal.UnstorableName)]
    [InlineData("x/name ", false, ContainerCopyRefusal.UnstorableName)]
    [InlineData("x/...", false, ContainerCopyRefusal.UnstorableName)]
    [InlineData("x/a\tb", false, ContainerCopyRefusal.UnstorableName)]
    [InlineData("x/a\u007Fb", false, ContainerCopyRefusal.UnstorableName)]
    [InlineData("x/a\u0085b", false, ContainerCopyRefusal.UnstorableName)]
    [InlineData("x/a\u202Eb", false, ContainerCopyRefusal.UnstorableName)]
    [InlineData("x/a\u2067b", false, ContainerCopyRefusal.UnstorableName)]
    public void ANameThatWindowsCannotStoreAsItIsIsRefusedWithItsReason(
        string name, bool isDirectory, ContainerCopyRefusal expected)
    {
        Assert.Equal(expected, ContainerCopyNames.TrySplit(name, isDirectory, 255, out _));
    }

    [Fact]
    public void AnOverlongPartIsRefusedByLength()
    {
        Assert.Null(ContainerCopyNames.CheckComponent(new string('n', 255), 255));
        Assert.Equal(ContainerCopyRefusal.NameTooLong, ContainerCopyNames.CheckComponent(new string('n', 256), 255));
        // Length is counted in UTF-16 units, like Windows counts it. Each of these characters is two units.
        Assert.Equal(ContainerCopyRefusal.NameTooLong,
            ContainerCopyNames.CheckComponent(string.Concat(Enumerable.Repeat("\U0001F600", 128)), 255));
    }

    [Fact]
    public void NamesThatDifferOnlyInLetterCaseFoldToTheSameKey()
    {
        Assert.Equal(ContainerCopyNames.Fold("README"), ContainerCopyNames.Fold("readme"));
        Assert.Equal(ContainerCopyNames.Fold("Ünï.TXT"), ContainerCopyNames.Fold("ünï.txt"));
        Assert.NotEqual(ContainerCopyNames.Fold("readme"), ContainerCopyNames.Fold("readme2"));
    }

    [Fact]
    public void TheStagedPathLengthCountsEverySeparator()
    {
        Assert.Equal(@"C:\t\.podwin-copy-0\data\sub\f.txt".Length,
            ContainerCopyNames.StagedPathLength(@"C:\t\.podwin-copy-0", ["data", "sub", "f.txt"]));
    }
}

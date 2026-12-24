using System.Text.RegularExpressions;

namespace PodWin.Core.Tests;

// How the four inventory pages keep a person's place in their list across a refresh. What the restore decides is tested
// in InventoryRefreshRestoreTests. What only the wiring can say is pinned here: there is one keeper, every page reads
// through it, and its late work runs behind AppShutdown so that nothing touches a window that began to close.
public sealed class InventoryRefreshPlaceWiringTests
{
    private const string keeperPath = @"src\PodWin.App\Controls\RefreshPlaceKeeper.cs";

    [Theory]
    [InlineData("ContainersPage", "ContainerList", @"\(\(ContainerSummary\)item\)\.Id", @"\bTask ExecuteAsync\(")]
    [InlineData("ImagesPage", "ImageList", @"InventoryRowIdentity\.KeyOf\(\(ImageListItem\)item\)", @"\bTask ExecuteAsync\(")]
    [InlineData("VolumesPage", "VolumeList", @"InventoryRowIdentity\.KeyOf\(\(VolumeListItem\)item\)", @"\basync Task ExecuteAsync\(")]
    [InlineData("NetworksPage", "NetworksList", @"InventoryRowIdentity\.KeyOf\(\(NetworkListItem\)item\)", @"\basync Task ReadAsync\(")]
    public void EveryInventoryPageReadsThroughTheOneKeeperOfThePlaceOfItsList(
        string page, string list, string key, string readPath)
    {
        var code = SourceTree.ReadCode($@"src\PodWin.App\{page}.xaml.cs");

        Assert.Single(Regex.Matches(
            code, @"\brefreshPlace\s*=\s*new\(\s*this\s*,\s*" + list + @"\s*,\s*item\s*=>\s*" + key + @"\s*\);"));
        // One call, on the path that reads, which is the only one that the toolbar, the shortcut and the palette share.
        Assert.Single(Regex.Matches(code, @"\brefreshPlace\.KeepAsync\("));
        Assert.Single(Regex.Matches(Member(code, readPath), @"\brefreshPlace\.KeepAsync\("));
    }

    [Fact]
    public void OnlyTheKeeperUsesTheRestore()
    {
        var root = Path.Combine(SourceTree.Root(), "src", "PodWin.App");

        // A page may ask the static question of the selection, and nothing else of the restore: the keeper owns the
        // instance and the decision, in whatever spelling a copy of it would be made, such as a target-typed new.
        var users = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(path => !Path.GetRelativePath(root, path).Split(Path.DirectorySeparatorChar)
                .Any(part => part is "obj" or "bin"))
            .Where(path => Regex.IsMatch(
                SourceTree.StripCommentsAndLiterals(File.ReadAllText(path)),
                @"\bInventoryRefreshRestore\b(?!\.ShouldBringSelectionIntoView\()"))
            .Select(path => Path.GetRelativePath(root, path))
            .ToArray();

        var user = Assert.Single(users);
        Assert.Equal(@"Controls\RefreshPlaceKeeper.cs", user);
    }

    [Fact]
    public void TheKeepersLateWorkRunsBehindTheShutdownGuard()
    {
        var keeper = SourceTree.ReadCode(keeperPath);

        // The one dispatcher callback and the one layout handler that touch the list when a read is over. Nothing else
        // runs late: no timer, no delay, no async void.
        Assert.Single(Regex.Matches(keeper, @"\bTryEnqueue\("));
        Assert.Matches(
            @"TryEnqueue\(\s*priority\s*,\s*\(\)\s*=>\s*AppShutdown\.Run\(\s*page\s*,\s*work\s*,\s*current\.End\s*\)\s*\)",
            keeper);
        Assert.True(Regex.IsMatch(
            keeper,
            @"private void OnLayoutUpdated\(\)\s*\{.*?AppShutdown\.Run\(\s*page\s*,\s*\(\)\s*=>\s*Correct\(current\)\s*,\s*current\.End\s*\);",
            RegexOptions.Singleline));
        Assert.DoesNotMatch(@"\bTimer\b|DispatcherQueueTimer|DispatcherTimer|Task\.Delay|\basync void\b", keeper);
    }

    [Fact]
    public void TheKeeperPutsTheListBackWithoutAnimationAndNeverScrollsAnItemIntoView()
    {
        var keeper = SourceTree.ReadCode(keeperPath);

        // A restore that animates is a scroll the person sees, and ScrollIntoView of a row far from the view realizes rows
        // the list has to measure first, which is where WinUI fails at 200 percent text.
        Assert.Contains("viewer.ChangeView(null, target, null, true);", keeper, StringComparison.Ordinal);
        Assert.DoesNotContain("ScrollIntoView", keeper, StringComparison.Ordinal);
    }

    [Fact]
    public void TheKeeperHearsTheClickTheKeyAndTheWheelEvenWhenTheListHandledThem()
    {
        var keeper = SourceTree.ReadCode(keeperPath);

        // The list, its scroll bar and its buttons handle pointer and key events themselves.
        Assert.Matches(
            @"page\.AddHandler\(\s*UIElement\.PointerPressedEvent,\s*new PointerEventHandler\(MarkInteraction\),\s*true\);",
            keeper);
        Assert.Matches(
            @"page\.AddHandler\(\s*UIElement\.PointerWheelChangedEvent,\s*new PointerEventHandler\(MarkInteraction\),\s*true\);",
            keeper);
        Assert.Matches(
            @"page\.AddHandler\(\s*UIElement\.KeyDownEvent,\s*new KeyEventHandler\(MarkInteraction\),\s*true\);", keeper);
        // The key or click that asked for the read is still on its way up the page when the read begins: not the person.
        Assert.Matches(
            @"private void MarkInteraction\(object sender, RoutedEventArgs e\)\s*\{\s*if \(active is \{ Starting: false \} current\)\s*" +
            @"current\.Restore\.MarkUserInteraction\(\);\s*\}",
            keeper);
        Assert.Matches(
            @"current\.Starting = true;\s*Enqueue\(current,\s*\(\) => current\.Starting = false,\s*DispatcherQueuePriority\.High\);",
            keeper);
        Assert.Matches(
            @"viewChanged = \(_, args\) => restore\.ObserveViewChange\(args\.IsIntermediate\);", keeper);
    }

    // The member whose first line matches the signature, to the next member of the same indent.
    private static string Member(string code, string signature)
    {
        var match = Regex.Match(
            code, @"(?ms)^    (?=\S)[^\r\n]*" + signature + @".*?(?=^    (?:public|private|internal|protected)\b|\z)");
        Assert.True(match.Success, $"The member {signature} was not found.");
        return match.Value;
    }
}

using System.Text.RegularExpressions;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// How the four inventory pages keep a person's place in their list across a refresh. What the restore decides is tested
// in InventoryRefreshRestoreTests. What only the wiring can say is pinned here: there is one keeper, every page reads
// through it and says what a refresh that brings other rows does, and its late work runs behind AppShutdown so that
// nothing touches a window that began to close.
public sealed class InventoryRefreshPlaceWiringTests
{
    private const string keeperPath = @"src\PodWin.App\Controls\RefreshPlaceKeeper.cs";

    [Theory]
    [InlineData("ContainersPage", "ContainerList", @"\(\(ContainerSummary\)item\)\.Id", "AlsoWhenRowsChange", @"\bTask ExecuteAsync\(")]
    [InlineData("ImagesPage", "ImageList", @"InventoryRowIdentity\.KeyOf\(\(ImageListItem\)item\)", "SameRowsOnly", @"\bTask ExecuteAsync\(")]
    [InlineData("VolumesPage", "VolumeList", @"InventoryRowIdentity\.KeyOf\(\(VolumeListItem\)item\)", "SameRowsOnly", @"\basync Task ExecuteAsync\(")]
    [InlineData("NetworksPage", "NetworksList", @"InventoryRowIdentity\.KeyOf\(\(NetworkListItem\)item\)", "SameRowsOnly", @"\basync Task ReadAsync\(")]
    public void EveryInventoryPageReadsThroughTheOneKeeperAndSaysWhatOtherRowsDo(
        string page, string list, string key, string policy, string readPath)
    {
        var code = SourceTree.ReadCode($@"src\PodWin.App\{page}.xaml.cs");

        // The page says it in the constructor call: no default stands in for it.
        Assert.Single(Regex.Matches(
            code,
            @"\brefreshPlace\s*=\s*new\(\s*this\s*,\s*" + list + @"\s*,\s*item\s*=>\s*" + key +
            @"\s*,\s*RefreshRowsPolicy\." + policy + @"\s*\);"));
        // One call, on the path that reads, which is the only one that the toolbar, the shortcut and the palette share.
        Assert.Single(Regex.Matches(code, @"\brefreshPlace\.KeepAsync\("));
        Assert.Single(Regex.Matches(Member(code, readPath), @"\brefreshPlace\.KeepAsync\("));
    }

    [Fact]
    public void TheKeeperHasNoDefaultForWhatOtherRowsDoAndHandsTheChoiceToTheDecision()
    {
        var keeper = SourceTree.ReadCode(keeperPath);

        Assert.Matches(
            @"public RefreshPlaceKeeper\(FrameworkElement page, ListView list, Func<object, string> keyOf, RefreshRowsPolicy rows\)",
            keeper);
        Assert.Matches(@"new InventoryRefreshRestore\(\s*before\s*,\s*rows\s*\)", keeper);
    }

    // Create on Volumes and Networks scrolls to the new row after the read that shows it. The place of the list is put
    // back only by a page that says AlsoWhenRowsChange, so the policy that a page declares decides whether the person
    // sees the row that they just created. The read brings the row, the page scrolls to it, and the restore looks at the list.
    [Theory]
    [InlineData("VolumesPage", @"VolumeList\.ScrollIntoView\(row\)")]
    [InlineData("NetworksPage", @"NetworksList\.ScrollIntoView\(row\)")]
    public void CreatesOwnScrollToTheNewRowWinsOnThePagesThatScrollToIt(string page, string createScroll)
    {
        Assert.Matches(createScroll, SourceTree.ReadCode($@"src\PodWin.App\{page}.xaml.cs"));
        var list = new RefreshListModel(RefreshListModel.SmokeRows(1000), 92, 200, 45900, "smoke-0500");
        var restore = new InventoryRefreshRestore(list.Place(), PolicyOf(page));

        list.Insert(1000, "smoke-created");
        list.ScrollTo("smoke-created");
        list.Apply(restore.Decide(list.Look()));

        Assert.True(list.IsWhole("smoke-created"));
    }

    [Fact]
    public void ContainersKeepTheirPlaceWhenAContainerAppearsAboveTheRowThatHoldsIt()
    {
        var list = new RefreshListModel(RefreshListModel.SmokeRows(1000), 92, 200, 45900, "smoke-0500");
        var restore = new InventoryRefreshRestore(list.Place(), PolicyOf("ContainersPage"));
        var placeInView = list.AnchorTop;

        list.Insert(0, "smoke-new");
        list.Apply(restore.Decide(list.Look()));

        Assert.Equal(placeInView, list.AnchorTop);
        Assert.True(list.IsWhole("smoke-0500"));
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
        // A scroll that is still moving is the person's, and so, after the two passes, is a scroll that the page did not make.
        Assert.Matches(
            @"viewChanged = \(_, args\) =>\s*\{\s*restore\.ObserveViewChange\(args\.IsIntermediate\);\s*" +
            @"if \(SettledAt > 0 && Viewer is \{ \} view\)\s*restore\.ObserveView\(view\.ViewportHeight, view\.VerticalOffset\);\s*\};",
            keeper);
    }

    [Fact]
    public void NoCorrectionRunsBeforeTheTwoPassesThatFollowTheReadHaveRun()
    {
        var keeper = SourceTree.ReadCode(keeperPath);

        // SettledAt is set after the second pass. Without it a layout between the end of the read and the first pass finds a
        // refresh that has not settled, which is not told from one that ran out of time, and the restore ends before its
        // first pass.
        Assert.Matches(
            @"active is not \{ Reading: false, Ended: false, InPass: false, CorrectionQueued: false, SettledAt: > 0 \} current",
            keeper);
        Assert.Matches(@"Pass\(current\);\s*current\.SettledAt = Environment\.TickCount64;", keeper);
    }

    [Fact]
    public void TheKeeperWatchesTheViewOfEveryRefreshSoThatAPanDuringTheReadIsHeard()
    {
        var keeper = SourceTree.ReadCode(keeperPath);

        // A touch or a touchpad pan raises no pointer, wheel or key event on the page that the keeper hears: only the view
        // that it watches says that the scroll is still moving.
        Assert.Matches(
            @"(?s)private Refresh Begin\(\)\s*\{.*?new Refresh\(.*?\);\s*current\.Watch\(\);\s*return current;", keeper);
        Assert.Matches(
            @"public void Watch\(\)\s*\{\s*if \(Viewer is not null\)\s*Viewer\.ViewChanged \+= viewChanged;\s*\}", keeper);
        Assert.Matches(@"(?s)public void End\(\)\s*\{.*?Viewer\.ViewChanged -= viewChanged;", keeper);
    }

    [Fact]
    public void TheKeeperTellsTheDecisionWhatEachPassDidAndWhatTheViewDoes()
    {
        var keeper = SourceTree.ReadCode(keeperPath);

        // What the last pass found and left is what a later scroll is judged against.
        Assert.Matches(
            @"current\.Restore\.RememberPass\(now\.ViewportHeight, now\.Offset, decision\.Offset \?\? now\.Offset\);", keeper);
        Assert.Matches(
            @"current\.Restore\.ObserveView\(viewer\.ViewportHeight, viewer\.VerticalOffset\);\s*" +
            @"if \(!current\.Restore\.ShouldCorrect\(elapsed, viewer\.ViewportHeight\)\)\s*return;",
            keeper);
    }

    [Fact]
    public void TheKeeperAsksWhichRowHoldsThePlaceAndForTheFocusToGoBackToIt()
    {
        var keeper = SourceTree.ReadCode(keeperPath);

        // ContainerListPlace.ChooseAnchor asks for exactly one selected row, which is what the selection area needs.
        Assert.Matches(
            @"InventoryRefreshRestore\.ChooseAnchor\(\s*holding, Shows\(holding, viewer\), list\.SelectedItems\.Cast<object>\(\)\.ToArray\(\)\)", keeper);
        Assert.Matches(
            @"var \(top, height\) = Measure\(container, viewer\);\s*return InventoryRefreshRestore\.Shows\(top, height, viewer\.ViewportHeight\);", keeper);
        Assert.DoesNotContain("ContainerListPlace", keeper, StringComparison.Ordinal);
        // The focus goes to the row that holds the place whether or not it had the focus: the smallest-window journey leaves
        // the focus on a row out of view that is not selected, and the refresh puts it on the selected row, as it always did.
        // On Networks no row can be selected, so there the row that has the focus holds the place.
        Assert.Matches(
            @"new RefreshPlace\(\s*keys,\s*viewer\?\.VerticalOffset \?\? 0,\s*viewer\?\.ViewportHeight \?\? 0,\s*top,\s*height,\s*anchor is not null\)",
            keeper);
    }

    // What the page tells its keeper that a refresh which brings other rows does, as the page says it.
    private static RefreshRowsPolicy PolicyOf(string page)
    {
        var match = Regex.Match(
            SourceTree.ReadCode($@"src\PodWin.App\{page}.xaml.cs"),
            @"\brefreshPlace\s*=\s*new\([^;]*?\bRefreshRowsPolicy\.(?<policy>\w+)\s*\)\s*;");
        Assert.True(match.Success, $"{page} does not say what a refresh that brings other rows does.");
        return Enum.Parse<RefreshRowsPolicy>(match.Groups["policy"].Value);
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

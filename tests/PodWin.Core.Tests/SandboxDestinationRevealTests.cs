using Xunit;

namespace PodWin.Core.Tests;

// What the Settings page does when a change of destinations has ended is WinUI code that no unit test can run, so these tests pin
// its shape: the person's own scrolling is judged first, the focus is given back second, and what was saved is brought into view
// last, without the focus: the row of a preset by its container, the row of a host by the looks of the reveal that the forms use.
// The hosted journey -SandboxDestinations proves the behavior (Assert-SandboxChangeInView and Assert-FocusedId).
public sealed class SandboxDestinationRevealTests
{
    private static readonly string code = SourceTree.ReadCode(@"src\PodWin.App\SettingsPage.xaml.cs");

    private static string Body(string signature)
    {
        var start = code.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, signature + " was not found.");
        var open = code.IndexOf('{', start);
        var depth = 0;
        for (var index = open; index < code.Length; index++)
        {
            if (code[index] == '{')
                depth++;
            else if (code[index] == '}' && --depth == 0)
                return code[open..(index + 1)];
        }
        throw new InvalidOperationException(signature + " has no end.");
    }

    [Fact]
    public void ThePageListensOnlyWhileItIsShownAndLateWorkForAnOlderChangeOrAPageThatWasLeftStops()
    {
        Assert.Matches(
            @"Destinations\.ChangeEnded\s*\+=\s*Destinations_ChangeEnded;", Body("protected override void OnNavigatedTo("));
        var left = Body("protected override void OnNavigatedFrom(");
        Assert.Matches(@"Destinations\.ChangeEnded\s*-=\s*Destinations_ChangeEnded;", left);
        Assert.Contains("destinationChangeGeneration++;", left, StringComparison.Ordinal);
        // The looks of a reveal that is running stop with the page.
        Assert.Contains("destinationReveal?.Stop();", left, StringComparison.Ordinal);

        var handler = Body("private void Destinations_ChangeEnded(");
        Assert.Matches(@"if \(generation != destinationChangeGeneration \|\| !ready\)\s*return;", handler);
        Assert.Contains("AppShutdown.Run(this", handler, StringComparison.Ordinal);
        Assert.Contains("DispatcherQueuePriority.Low", handler, StringComparison.Ordinal);
    }

    [Fact]
    public void TheScrollingOfThePersonIsJudgedFirstThenTheFocusIsGivenBackThenWhatWasSavedIsBroughtIntoView()
    {
        var handler = Body("private void Destinations_ChangeEnded(");

        var recorded = handler.IndexOf("SettingsScrollViewer.VerticalOffset", StringComparison.Ordinal);
        var enqueued = handler.IndexOf("DispatcherQueue.TryEnqueue(", StringComparison.Ordinal);
        var judged = handler.IndexOf("ScrollRevealGuard.IsForeignScroll(", StringComparison.Ordinal);
        var focusedHost = handler.IndexOf("GiveFocusBackAfterAHostChange(change)", StringComparison.Ordinal);
        var focused = handler.IndexOf("GiveFocusBackAfterAChoice(change)", StringComparison.Ordinal);
        var revealed = handler.IndexOf("BringChangeIntoView(change)", StringComparison.Ordinal);
        Assert.True(recorded >= 0 && recorded < enqueued,
            "The offset that the page had when the change ended is read before the late work is queued.");
        Assert.True(enqueued < judged && judged < focusedHost && focusedHost < focused && focused < revealed,
            "The giving back of the focus scrolls its target into view, so the person's scrolling is judged before it.");
    }

    [Fact]
    public void TheFocusAfterAHostWasAddedOrRemovedHasItsOwnPathAndEveryOtherEndKeepsTheOldOne()
    {
        var handler = Body("private void Destinations_ChangeEnded(");

        Assert.Matches(
            @"if \(change\.Kind is SandboxDestinationChangeKind\.HostAdded or SandboxDestinationChangeKind\.HostRemoved\)\s*" +
            @"GiveFocusBackAfterAHostChange\(change\);\s*else\s*GiveFocusBackAfterAChoice\(change\);", handler);
    }

    [Fact]
    public void ThePageAsksWhetherItChangedSizeAfterLayoutAndNotOnlyWhereTheViewIs()
    {
        var handler = Body("private void Destinations_ChangeEnded(");

        var extent = handler.IndexOf("var leftExtent = SettingsScrollViewer.ExtentHeight;", StringComparison.Ordinal);
        var viewport = handler.IndexOf("var leftViewport = SettingsScrollViewer.ViewportHeight;", StringComparison.Ordinal);
        var enqueued = handler.IndexOf("DispatcherQueue.TryEnqueue(", StringComparison.Ordinal);
        var layout = handler.IndexOf("SettingsScrollViewer.UpdateLayout();", StringComparison.Ordinal);
        var judged = handler.IndexOf("ScrollRevealGuard.IsForeignScroll(", StringComparison.Ordinal);
        Assert.True(extent >= 0 && viewport >= 0 && extent < enqueued && viewport < enqueued,
            "The size that the page had when the change ended is read before the late work is queued.");
        Assert.True(enqueued < layout && layout < judged, "The page is laid out before the scroll is judged.");
        Assert.Matches(
            @"pageChanged:\s*ScrollRevealGuard\.PageChanged\(\s*leftExtent,\s*SettingsScrollViewer\.ExtentHeight,\s*" +
            @"leftViewport,\s*SettingsScrollViewer\.ViewportHeight\)", handler);
        Assert.DoesNotContain("pageChanged: false", handler, StringComparison.Ordinal);
    }

    [Fact]
    public void OnlyASavedChangeIsBroughtIntoViewAndNotWhenThePersonScrolledAway()
    {
        var handler = Body("private void Destinations_ChangeEnded(");

        Assert.Matches(@"if \(change\.Committed && !scrolledAway\)\s*BringChangeIntoView\(change\);", handler);
    }

    [Fact]
    public void ARemovedHostHasNoRowToBringIntoViewAndItsNeighborIsBroughtByTheFocus()
    {
        var bring = Body("private void BringChangeIntoView(");

        Assert.Matches(
            @"if \(Destinations is null \|\| change\.Kind == SandboxDestinationChangeKind\.HostRemoved\)\s*return;", bring);
    }

    [Fact]
    public void TheRowOfAPresetIsBroughtIntoViewByItsContainerWithoutAnimationAndWithoutTheFocus()
    {
        var bring = Body("private void BringChangeIntoView(");

        Assert.Contains("SandboxPresetsList", bring, StringComparison.Ordinal);
        Assert.Contains("ContainerFromIndex(index)", bring, StringComparison.Ordinal);
        Assert.Matches(
            @"StartBringIntoView\(\s*new BringIntoViewOptions\s*\{\s*AnimationDesired\s*=\s*false\s*\}\s*\)", bring);
        Assert.DoesNotContain(".Focus(", bring, StringComparison.Ordinal);
        Assert.DoesNotContain("ChangeView(", bring, StringComparison.Ordinal);
        Assert.DoesNotContain("ScrollToVerticalOffset(", bring, StringComparison.Ordinal);
    }

    // A single request to bring the new row into view was undone in a long list at 200% text: the box with the focus is far above
    // the row, and WinUI scrolls to the caret of the box a frame or two after the focus went there, so the first hosted run of the
    // journey (ec41c01e) found the view at the box and the row below it, out of view. The reveal that the forms use looks again.
    [Fact]
    public void TheRowOfAHostThatWasSavedIsShownByTheLooksOfTheRevealAndNotByASingleRequest()
    {
        var bring = Body("private void BringChangeIntoView(");
        var reveal = Body("private void RevealNewHost(");
        var target = Body("private ScrollReveal.Target? NewHostToReveal(");

        Assert.Matches(
            @"if \(change\.Kind == SandboxDestinationChangeKind\.HostAdded\)\s*\{\s*RevealNewHost\(change\.Key\);\s*return;\s*\}", bring);
        Assert.Contains("destinationReveal ??= new ScrollReveal(this, SettingsScrollViewer);", reveal, StringComparison.Ordinal);
        Assert.Contains("destinationReveal.Show(() => NewHostToReveal(entry));", reveal, StringComparison.Ordinal);
        foreach (var part in new[] { reveal, target })
        {
            Assert.DoesNotContain("StartBringIntoView", part, StringComparison.Ordinal);
            Assert.DoesNotContain("ChangeView(", part, StringComparison.Ordinal);
            Assert.DoesNotContain(".Focus(", part, StringComparison.Ordinal);
        }

        // The row is the container of the new host, shown with the box that the next host is typed in when both fit, and it is
        // wanted while the focus stays where the page gave it back: a person who moves on has taken over.
        Assert.Contains("SandboxDestinationsList.ContainerFromIndex(index) is not FrameworkElement row", target, StringComparison.Ordinal);
        Assert.Matches(@"new ScrollReveal\.Target\(\s*row,\s*SandboxDestinationInput,", target);
        Assert.Matches(
            @"row\.IsLoaded && XamlRoot is not null && ReferenceEquals\(FocusManager\.GetFocusedElement\(XamlRoot\),\s*focus\)", target);
        Assert.Matches(@"var focus = FocusManager\.GetFocusedElement\(XamlRoot\);", target);
    }

    [Fact]
    public void TheFocusAfterAHostChangeGoesToTheNeighborThatTheViewModelNamesThenToTheAddButtonThenToTheBox()
    {
        var give = Body("private void GiveFocusBackAfterAHostChange(");

        Assert.Matches(
            @"new Control\?\[\]\s*\{\s*remove\s*,\s*add\s*,\s*SandboxDestinationInput\s*\}", give);
        Assert.Contains("change.FocusEntry is { } entry", give, StringComparison.Ordinal);
        Assert.Contains("Destinations.Items.ToList().FindIndex(item => item.Entry == entry)", give, StringComparison.Ordinal);
        Assert.Contains("IsShownAndEnabled(button, SandboxDestinationsCard)", give, StringComparison.Ordinal);
        Assert.Matches(
            @"change\.Kind == SandboxDestinationChangeKind\.HostAdded && !change\.Committed &&\s*" +
            @"IsShownAndEnabled\(SandboxDestinationsAdd, SandboxDestinationsCard\)", give);
        Assert.Contains("FocusState.Programmatic", give, StringComparison.Ordinal);
        Assert.Contains("SandboxDestinationsList.UpdateLayout();", give, StringComparison.Ordinal);
    }

    [Fact]
    public void TheButtonThatWasPressedComesBeforeTheFirstActionThatIsLeftAndTheInputIsLast()
    {
        var give = Body("private void GiveFocusBackAfterAChoice(");

        Assert.Matches(
            @"new Control\?\[\]\s*\{\s*pressed\s*,\s*first\s*,\s*SandboxDestinationInput\s*\}", give);
        Assert.Contains("first ??= action.Button;", give, StringComparison.Ordinal);
        Assert.Contains("action.Key == change.Key", give, StringComparison.Ordinal);
    }

    [Fact]
    public void TheFocusIsGivenBackAsAProgrammaticFocus()
    {
        var give = Body("private void GiveFocusBackAfterAChoice(");

        Assert.Contains("FocusState.Programmatic", give, StringComparison.Ordinal);
    }

    [Fact]
    public void AnElementThatIsCollapsedOrTurnedOffIsNeverGivenTheFocus()
    {
        var shown = Body("private static bool IsShownAndEnabled(");

        Assert.Contains("Visibility", shown, StringComparison.Ordinal);
        Assert.Contains("IsEnabled", shown, StringComparison.Ordinal);
        Assert.Contains("IsShownAndEnabled(button, SandboxDestinationsCard)",
            Body("private IEnumerable<(string Key, Button Button)> PresetActions("), StringComparison.Ordinal);
    }
}

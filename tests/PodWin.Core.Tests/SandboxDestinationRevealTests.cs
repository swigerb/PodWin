using Xunit;

namespace PodWin.Core.Tests;

// What the Settings page does when a change of destinations has ended is WinUI code that no unit test can run, so these tests pin
// its shape: the person's own scrolling is judged first, the focus is given back second, and what was saved is brought into view
// last, by its container and without the focus. The hosted journey -SandboxDestinations proves the behavior
// (Assert-SandboxChangeInView and Assert-FocusedId).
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
        var focused = handler.IndexOf("GiveFocusBackAfterAChoice(change)", StringComparison.Ordinal);
        var revealed = handler.IndexOf("BringChangeIntoView(change)", StringComparison.Ordinal);
        Assert.True(recorded >= 0 && recorded < enqueued,
            "The offset that the page had when the change ended is read before the late work is queued.");
        Assert.True(enqueued < judged && judged < focused && focused < revealed,
            "The giving back of the focus scrolls its target into view, so the person's scrolling is judged before it.");
    }

    [Fact]
    public void TheFocusIsNotMovedAfterAHostWasAdded()
    {
        var handler = Body("private void Destinations_ChangeEnded(");

        Assert.Matches(
            @"if \(change\.Kind != SandboxDestinationChangeKind\.HostAdded\)\s*GiveFocusBackAfterAChoice\(change\);", handler);
    }

    [Fact]
    public void OnlyASavedChangeIsBroughtIntoViewAndNotWhenThePersonScrolledAway()
    {
        var handler = Body("private void Destinations_ChangeEnded(");

        Assert.Matches(@"if \(change\.Committed && !scrolledAway\)\s*BringChangeIntoView\(change\);", handler);
    }

    [Fact]
    public void WhatWasSavedIsBroughtIntoViewByItsContainerWithoutAnimationAndWithoutTheFocus()
    {
        var bring = Body("private void BringChangeIntoView(");

        Assert.Contains("SandboxDestinationsList", bring, StringComparison.Ordinal);
        Assert.Contains("SandboxPresetsList", bring, StringComparison.Ordinal);
        Assert.Contains("ContainerFromIndex(index)", bring, StringComparison.Ordinal);
        Assert.Matches(
            @"StartBringIntoView\(\s*new BringIntoViewOptions\s*\{\s*AnimationDesired\s*=\s*false\s*\}\s*\)", bring);
        Assert.DoesNotContain(".Focus(", bring, StringComparison.Ordinal);
        Assert.DoesNotContain("ChangeView(", bring, StringComparison.Ordinal);
        Assert.DoesNotContain("ScrollToVerticalOffset(", bring, StringComparison.Ordinal);
    }

    [Fact]
    public void TheButtonThatWasPressedComesBeforeTheFirstActionThatIsLeftAndTheInputIsLast()
    {
        var give = Body("private void GiveFocusBackAfterAChoice(");
        var pressed = give.IndexOf("SandboxPresetUpdateReviewButton", StringComparison.Ordinal);
        var first = give.IndexOf("first ??= action.Button;", StringComparison.Ordinal);
        var input = give.IndexOf("SandboxDestinationInput", StringComparison.Ordinal);

        Assert.True(pressed >= 0 && pressed < first && first < input,
            "The button that was pressed comes first, the first action that is left second, the input last.");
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

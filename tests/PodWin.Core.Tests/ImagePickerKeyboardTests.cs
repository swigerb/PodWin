using PodWin.Presentation;

namespace PodWin.Core.Tests;

// The decisions of the Pull image dialog that the window only carries out: what a key does, which pill an arrow key reaches, what
// the dialog says out loud and how tall its body is. The window code asks these, so a change of any of them fails here.
public sealed class ImagePickerKeyboardTests
{
    private static readonly ImagePickerKeyTarget[] targets = Enum.GetValues<ImagePickerKeyTarget>();
    private static readonly ImagePickerKey[] keys = Enum.GetValues<ImagePickerKey>();
    private static readonly bool[] bothWays = [false, true];
    // The first report of a held key, then four repeats.
    private static readonly bool[] heldKey = [false, true, true, true, true];

    [Fact]
    public void EveryKeyInEveryPartDoesWhatTheListSaysAndNothingElse()
    {
        (ImagePickerKeyTarget Target, ImagePickerKey Key, bool LookupRuns, bool HasRows, ImagePickerKeyAction Action)[] expected =
        [
            (ImagePickerKeyTarget.StarterFilter, ImagePickerKey.Enter, false, false, ImagePickerKeyAction.Swallow),
            (ImagePickerKeyTarget.StarterFilter, ImagePickerKey.Enter, true, false, ImagePickerKeyAction.Swallow),
            (ImagePickerKeyTarget.StarterFilter, ImagePickerKey.Enter, false, true, ImagePickerKeyAction.Swallow),
            (ImagePickerKeyTarget.StarterFilter, ImagePickerKey.Enter, true, true, ImagePickerKeyAction.Swallow),
            (ImagePickerKeyTarget.StarterFilter, ImagePickerKey.Down, false, true, ImagePickerKeyAction.FocusFirstRow),
            (ImagePickerKeyTarget.StarterFilter, ImagePickerKey.Down, true, true, ImagePickerKeyAction.FocusFirstRow),
            (ImagePickerKeyTarget.LiveQuery, ImagePickerKey.Down, false, true, ImagePickerKeyAction.FocusFirstRow),
            (ImagePickerKeyTarget.LiveQuery, ImagePickerKey.Down, true, true, ImagePickerKeyAction.FocusFirstRow),
            (ImagePickerKeyTarget.LiveQuery, ImagePickerKey.Enter, false, false, ImagePickerKeyAction.Search),
            (ImagePickerKeyTarget.LiveQuery, ImagePickerKey.Enter, true, false, ImagePickerKeyAction.Search),
            (ImagePickerKeyTarget.LiveQuery, ImagePickerKey.Enter, false, true, ImagePickerKeyAction.Search),
            (ImagePickerKeyTarget.LiveQuery, ImagePickerKey.Enter, true, true, ImagePickerKeyAction.Search),
            (ImagePickerKeyTarget.StarterRow, ImagePickerKey.Enter, false, false, ImagePickerKeyAction.ChooseRow),
            (ImagePickerKeyTarget.StarterRow, ImagePickerKey.Enter, true, false, ImagePickerKeyAction.ChooseRow),
            (ImagePickerKeyTarget.StarterRow, ImagePickerKey.Enter, false, true, ImagePickerKeyAction.ChooseRow),
            (ImagePickerKeyTarget.StarterRow, ImagePickerKey.Enter, true, true, ImagePickerKeyAction.ChooseRow),
            (ImagePickerKeyTarget.TagRow, ImagePickerKey.Enter, false, false, ImagePickerKeyAction.ChooseRow),
            (ImagePickerKeyTarget.TagRow, ImagePickerKey.Enter, true, false, ImagePickerKeyAction.ChooseRow),
            (ImagePickerKeyTarget.TagRow, ImagePickerKey.Enter, false, true, ImagePickerKeyAction.ChooseRow),
            (ImagePickerKeyTarget.TagRow, ImagePickerKey.Enter, true, true, ImagePickerKeyAction.ChooseRow),
            (ImagePickerKeyTarget.RepositoryRow, ImagePickerKey.Enter, false, false, ImagePickerKeyAction.OpenRepository),
            (ImagePickerKeyTarget.RepositoryRow, ImagePickerKey.Enter, true, false, ImagePickerKeyAction.OpenRepository),
            (ImagePickerKeyTarget.RepositoryRow, ImagePickerKey.Enter, false, true, ImagePickerKeyAction.OpenRepository),
            (ImagePickerKeyTarget.RepositoryRow, ImagePickerKey.Enter, true, true, ImagePickerKeyAction.OpenRepository),
            (ImagePickerKeyTarget.TagFilter, ImagePickerKey.Enter, false, false, ImagePickerKeyAction.ApplyTagFilter),
            (ImagePickerKeyTarget.TagFilter, ImagePickerKey.Enter, true, false, ImagePickerKeyAction.ApplyTagFilter),
            (ImagePickerKeyTarget.TagFilter, ImagePickerKey.Enter, false, true, ImagePickerKeyAction.ApplyTagFilter),
            (ImagePickerKeyTarget.TagFilter, ImagePickerKey.Enter, true, true, ImagePickerKeyAction.ApplyTagFilter),
            (ImagePickerKeyTarget.ExactTag, ImagePickerKey.Enter, false, false, ImagePickerKeyAction.LookUpTag),
            (ImagePickerKeyTarget.ExactTag, ImagePickerKey.Enter, true, false, ImagePickerKeyAction.LookUpTag),
            (ImagePickerKeyTarget.ExactTag, ImagePickerKey.Enter, false, true, ImagePickerKeyAction.LookUpTag),
            (ImagePickerKeyTarget.ExactTag, ImagePickerKey.Enter, true, true, ImagePickerKeyAction.LookUpTag)
        ];

        // Escape means the same in every part, so it has a test of its own (EscapeStopsARunningLookupFirst...).
        foreach (var target in targets)
        {
            foreach (var key in keys.Where(key => key != ImagePickerKey.Escape))
            {
                foreach (var lookupRuns in bothWays)
                {
                    foreach (var hasRows in bothWays)
                    {
                        var want = expected
                            .Where(entry => entry.Target == target && entry.Key == key && entry.LookupRuns == lookupRuns && entry.HasRows == hasRows)
                            .Select(entry => entry.Action)
                            .SingleOrDefault();
                        Assert.True(
                            want == ImagePickerKeyboard.Decide(target, key, lookupRuns, hasRows),
                            $"{target} {key} lookupRuns={lookupRuns} hasRows={hasRows} should be {want}.");
                    }
                }
            }
        }
    }

    // The code is what the guide says: while a lookup runs, the first Escape stops it, wherever the focus is in the dialog, and the
    // next one closes the dialog. Before, only the search box stopped it, and Escape anywhere else closed the dialog at once.
    [Fact]
    public void EscapeStopsARunningLookupFirstWhereverTheFocusIsAndOtherwiseIsLeftToCloseTheDialog()
    {
        foreach (var target in targets)
        {
            foreach (var hasRows in bothWays)
            {
                var label = $"{target} hasRows={hasRows}";
                Assert.True(
                    ImagePickerKeyAction.CancelLookup == ImagePickerKeyboard.Decide(target, ImagePickerKey.Escape, lookupRuns: true, hasRows: hasRows),
                    $"{label}: the first Escape of a running lookup stops it.");
                Assert.True(
                    ImagePickerKeyAction.None == ImagePickerKeyboard.Decide(target, ImagePickerKey.Escape, lookupRuns: false, hasRows: hasRows),
                    $"{label}: with nothing running, Escape is left to the dialog, which closes.");
                Assert.True(
                    ImagePickerKeyAction.None == ImagePickerKeyboard.Decide(
                        target, ImagePickerKey.Escape, lookupRuns: true, hasRows: hasRows, dropDownOpen: true),
                    $"{label}: an open drop-down takes the first Escape before the lookup does.");
            }
        }
    }

    // A person who holds Escape makes Windows repeat it. The first press stops the lookup. The repeats find nothing running, and
    // they must not reach the dialog, which would close: the next Escape that closes the dialog is a new press.
    [Fact]
    public void AHeldEscapeStopsTheLookupOnceAndNeverGoesOnToCloseTheDialog()
    {
        foreach (var target in targets)
        {
            Assert.Equal(
                [ImagePickerKeyAction.CancelLookup, ImagePickerKeyAction.Swallow, ImagePickerKeyAction.Swallow, ImagePickerKeyAction.None],
                [
                    ImagePickerKeyboard.Decide(target, ImagePickerKey.Escape, lookupRuns: true, isRepeat: false),
                    ImagePickerKeyboard.Decide(target, ImagePickerKey.Escape, lookupRuns: false, isRepeat: true),
                    ImagePickerKeyboard.Decide(target, ImagePickerKey.Escape, lookupRuns: true, isRepeat: true),
                    // Let go and press again: this one is for the dialog.
                    ImagePickerKeyboard.Decide(target, ImagePickerKey.Escape, lookupRuns: false, isRepeat: false)
                ]);
        }
    }

    [Fact]
    public void NoKeyStartsTheReviewAndEveryActionOfEnterIsTheOneThingThatItsButtonDoes()
    {
        // Every action that Enter has is the one thing that its button does. None of them is a review. A button is pressed by
        // the key itself, once, so the dialog has no action of its own for it, and neither has the dialog as a whole.
        Assert.DoesNotContain(
            ImagePickerKeyAction.None,
            targets.Where(target => target is not (ImagePickerKeyTarget.Button or ImagePickerKeyTarget.Dialog))
                .Select(target => ImagePickerKeyboard.Decide(target, ImagePickerKey.Enter)));
        Assert.Equal(ImagePickerKeyAction.None, ImagePickerKeyboard.Decide(ImagePickerKeyTarget.Button, ImagePickerKey.Enter));
        Assert.Equal(ImagePickerKeyAction.None, ImagePickerKeyboard.Decide(ImagePickerKeyTarget.Button, ImagePickerKey.Space));
        Assert.Equal(ImagePickerKeyAction.None, ImagePickerKeyboard.Decide(ImagePickerKeyTarget.Dialog, ImagePickerKey.Enter));
        Assert.DoesNotContain(
            ImagePickerKeyAction.CancelLookup,
            targets.SelectMany(target => keys.Where(key => key != ImagePickerKey.Escape)
                .Select(key => ImagePickerKeyboard.Decide(target, key, lookupRuns: true, hasRows: true))));
    }

    // A person who holds a key makes Windows repeat it. The first press is the person's action. A repeat is not another action:
    // before this, each repeat of Enter in a field cancelled the running lookup and sent again, and one Docker Hub Look up is
    // three requests.
    [Fact]
    public void AHeldKeyDoesItsOneThingOnTheFirstPressAndARepeatIsTakenAndDoesNothing()
    {
        var pressedByTheKey = new[]
        {
            ImagePickerKeyTarget.Button, ImagePickerKeyTarget.StarterRow, ImagePickerKeyTarget.RepositoryRow, ImagePickerKeyTarget.TagRow
        };

        foreach (var target in targets)
        {
            foreach (var key in keys)
            {
                foreach (var lookupRuns in bothWays)
                {
                    foreach (var hasRows in bothWays)
                    {
                        var first = ImagePickerKeyboard.Decide(target, key, lookupRuns, hasRows, isRepeat: false);
                        var repeat = ImagePickerKeyboard.Decide(target, key, lookupRuns, hasRows, isRepeat: true);
                        var label = $"{target} {key} lookupRuns={lookupRuns} hasRows={hasRows}";
                        if (key is ImagePickerKey.Enter or ImagePickerKey.Escape || key == ImagePickerKey.Space && pressedByTheKey.Contains(target))
                            Assert.True(repeat == ImagePickerKeyAction.Swallow, $"{label}: a repeat must be taken and do nothing, not {repeat}.");
                        else
                            Assert.True(repeat == first, $"{label}: a repeat of this key does what the press does ({first}), not {repeat}.");
                    }
                }
            }
        }
    }

    // Enter starts exactly one lookup in each field and row of the registries, and the repeats of a held key start none.
    [Theory]
    [InlineData(ImagePickerKeyTarget.LiveQuery, ImagePickerKeyAction.Search)]
    [InlineData(ImagePickerKeyTarget.RepositoryRow, ImagePickerKeyAction.OpenRepository)]
    [InlineData(ImagePickerKeyTarget.TagFilter, ImagePickerKeyAction.ApplyTagFilter)]
    [InlineData(ImagePickerKeyTarget.ExactTag, ImagePickerKeyAction.LookUpTag)]
    [InlineData(ImagePickerKeyTarget.StarterRow, ImagePickerKeyAction.ChooseRow)]
    [InlineData(ImagePickerKeyTarget.TagRow, ImagePickerKeyAction.ChooseRow)]
    public void HoldingEnterInAFieldOrOnARowDoesItsActionOnceAndTheRepeatsNothing(ImagePickerKeyTarget target, ImagePickerKeyAction action)
    {
        var actions = heldKey
            .Select(isRepeat => ImagePickerKeyboard.Decide(target, ImagePickerKey.Enter, isRepeat: isRepeat))
            .ToArray();

        Assert.Equal([action, .. Enumerable.Repeat(ImagePickerKeyAction.Swallow, 4)], actions);
    }

    // A button is pressed by Enter or Space, and Windows presses it again for every repeat unless the dialog takes the repeat.
    // Search, Look up and Show more are such buttons. The first press is left to the button, the repeats are taken.
    [Theory]
    [InlineData(ImagePickerKey.Enter)]
    [InlineData(ImagePickerKey.Space)]
    public void HoldingEnterOrSpaceOnAButtonLeavesTheFirstPressToTheButtonAndTakesTheRepeats(ImagePickerKey key)
    {
        Assert.Equal(ImagePickerKeyAction.None, ImagePickerKeyboard.Decide(ImagePickerKeyTarget.Button, key, isRepeat: false));
        Assert.Equal(ImagePickerKeyAction.Swallow, ImagePickerKeyboard.Decide(ImagePickerKeyTarget.Button, key, isRepeat: true));
    }

    // In a field Space is a character, and a held character is typed again. Arrow keys repeat on purpose.
    [Fact]
    public void ARepeatedSpaceStaysAKeystrokeInAFieldAndARepeatedArrowStillWalks()
    {
        foreach (var field in new[]
                 {
                     ImagePickerKeyTarget.StarterFilter, ImagePickerKeyTarget.LiveQuery, ImagePickerKeyTarget.TagFilter, ImagePickerKeyTarget.ExactTag
                 })
            Assert.Equal(ImagePickerKeyAction.None, ImagePickerKeyboard.Decide(field, ImagePickerKey.Space, isRepeat: true));

        Assert.Equal(ImagePickerKeyAction.FocusFirstRow,
            ImagePickerKeyboard.Decide(ImagePickerKeyTarget.StarterFilter, ImagePickerKey.Down, hasRows: true, isRepeat: true));
        Assert.Equal(ImagePickerKeyAction.FocusFirstRow,
            ImagePickerKeyboard.Decide(ImagePickerKeyTarget.LiveQuery, ImagePickerKey.Down, hasRows: true, isRepeat: true));
        Assert.Equal(0, ImagePickerKeyboard.MovePill(ImagePickerKey.Home, 3, 5));
    }

    [Theory]
    [InlineData(0x0D, ImagePickerKey.Enter)]
    [InlineData(0x1B, ImagePickerKey.Escape)]
    [InlineData(0x25, ImagePickerKey.Left)]
    [InlineData(0x26, ImagePickerKey.Up)]
    [InlineData(0x27, ImagePickerKey.Right)]
    [InlineData(0x28, ImagePickerKey.Down)]
    [InlineData(0x24, ImagePickerKey.Home)]
    [InlineData(0x23, ImagePickerKey.End)]
    [InlineData(0x09, ImagePickerKey.Other)]
    [InlineData(0x20, ImagePickerKey.Space)]
    [InlineData(0x21, ImagePickerKey.Other)]
    [InlineData(0x22, ImagePickerKey.Other)]
    [InlineData(0x2E, ImagePickerKey.Other)]
    [InlineData(0x41, ImagePickerKey.Other)]
    [InlineData(0x70, ImagePickerKey.Other)]
    [InlineData(0, ImagePickerKey.Other)]
    [InlineData(-1, ImagePickerKey.Other)]
    public void TheCodesThatWindowsReportsBecomeTheKeysOfTheDialog(int code, ImagePickerKey expected) =>
        Assert.Equal(expected, ImagePickerKeyboard.KeyOf(code));

    [Theory]
    [InlineData(ImagePickerKey.Left, 2, 5, 1)]
    [InlineData(ImagePickerKey.Up, 2, 5, 1)]
    [InlineData(ImagePickerKey.Right, 2, 5, 3)]
    [InlineData(ImagePickerKey.Down, 2, 5, 3)]
    [InlineData(ImagePickerKey.Home, 3, 5, 0)]
    [InlineData(ImagePickerKey.End, 1, 5, 4)]
    [InlineData(ImagePickerKey.Left, 0, 5, 0)]
    [InlineData(ImagePickerKey.Up, 0, 5, 0)]
    [InlineData(ImagePickerKey.Right, 4, 5, 4)]
    [InlineData(ImagePickerKey.Down, 4, 5, 4)]
    [InlineData(ImagePickerKey.Right, 0, 1, 0)]
    [InlineData(ImagePickerKey.Home, 0, 5, 0)]
    [InlineData(ImagePickerKey.End, 4, 5, 4)]
    [InlineData(ImagePickerKey.Enter, 2, 5, null)]
    [InlineData(ImagePickerKey.Escape, 2, 5, null)]
    [InlineData(ImagePickerKey.Other, 2, 5, null)]
    [InlineData(ImagePickerKey.Right, 0, 0, null)]
    [InlineData(ImagePickerKey.Right, -1, 5, null)]
    [InlineData(ImagePickerKey.Left, 5, 5, null)]
    public void ThePillsMoveWithTheArrowKeysHomeAndEndAndStayAtTheEndsWithoutWrapping(ImagePickerKey key, int current, int count, int? expected) =>
        Assert.Equal(expected, ImagePickerKeyboard.MovePill(key, current, count));

    [Fact]
    public void TheDialogSaysEachChangeOnceTheAnswerBeforeTheReviewAndNothingThatIsEmptyOrTheSame()
    {
        var announcer = new ImagePickerAnnouncer("", "Choose an image to continue.");

        Assert.Null(announcer.Take("", "Choose an image to continue."));
        Assert.Equal("Images shown: 12", announcer.Take("Images shown: 12", "Choose an image to continue."));
        Assert.Null(announcer.Take("Images shown: 12", "Choose an image to continue."));
        Assert.Equal("Image to pull: a", announcer.Take("Images shown: 12", "Image to pull: a"));
        Assert.Equal("Images shown: 3 Image to pull: b", announcer.Take("Images shown: 3", "Image to pull: b"));
        // A text that became empty says nothing, and it counts as said, so its return is a change again.
        Assert.Null(announcer.Take("", "Image to pull: b"));
        Assert.Equal("Images shown: 3", announcer.Take("Images shown: 3", "Image to pull: b"));
        Assert.Null(announcer.Take("Images shown: 3", ""));
        Assert.Equal("Image to pull: b", announcer.Take("Images shown: 3", "Image to pull: b"));
    }

    [Theory]
    [InlineData(640, 2.0, 560, 756, true, 388, 388)]
    [InlineData(640, 2.0, 560, 756, false, 0, 388)]
    [InlineData(1080, 1.0, 560, 756, true, 560, 560)]
    [InlineData(1080, 1.0, 560, 756, false, 0, 560)]
    [InlineData(1080, 1.0, 900, 756, true, 580, 580)]
    [InlineData(900, 4.0, 560, 756, true, 448, 448)]
    [InlineData(100, 1.0, 560, 756, true, 0, 0)]
    [InlineData(1080, 1.0, 0, 756, true, 0, 0)]
    public void TheBodyIsNeverTallerThanTheWindowTheTemplateOrItsOwnBoundAndNeverBelowNothing(
        double rootHeight, double textScale, double allowance, double templateMaxHeight, bool keepsHeight, double min, double max)
    {
        var fit = DialogBodyLayout.Fit(rootHeight, textScale, allowance, templateMaxHeight, keepsHeight);

        Assert.Equal((min, max), fit);
        Assert.True(fit.Max <= Math.Max(0, rootHeight - DialogBodyLayout.WindowMargin - DialogBodyLayout.ChromeAllowance(textScale)));
        Assert.True(fit.Max + DialogBodyLayout.ChromeAllowance(textScale) <= templateMaxHeight || fit.Max == 0);
    }

    // At 900 x 640 with 200% text the three buttons of Pull & run… wrap, so the row of buttons is a line higher than the allowance counts.
    // The body gives that up, so the line above the buttons stays in the window, and a height that is not a number takes nothing.
    [Theory]
    [InlineData(640, 2.0, 37, 351)]
    [InlineData(640, 2.0, 0, 388)]
    [InlineData(640, 2.0, -20, 388)]
    [InlineData(640, 2.0, double.NaN, 388)]
    [InlineData(640, 2.0, double.PositiveInfinity, 388)]
    [InlineData(1080, 1.0, 60, 520)]
    [InlineData(100, 2.0, 37, 0)]
    public void TheRowOfButtonsTakesWhatItNeedsBeyondOneLineFromTheBodyAndNeverMore(
        double rootHeight, double textScale, double chromeExtra, double max)
    {
        var fit = DialogBodyLayout.Fit(rootHeight, textScale, 560, 756, keepsHeight: true, chromeExtra);

        Assert.Equal((max, max), fit);
        var taken = double.IsFinite(chromeExtra) ? Math.Max(0, chromeExtra) : 0;
        Assert.True(fit.Max == 0 ||
            fit.Max + DialogBodyLayout.ChromeAllowance(textScale) + taken <= rootHeight - DialogBodyLayout.WindowMargin);
        Assert.True(fit.Max == 0 || fit.Max + DialogBodyLayout.ChromeAllowance(textScale) + taken <= 756);
    }
}

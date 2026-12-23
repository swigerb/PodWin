using System.Globalization;
using PodWin.Core.RegistryLookup;
using PodWin.Presentation;
using Xunit.Abstractions;

namespace PodWin.Core.Tests;

/// <summary>
/// What the line above the buttons of the Pull image dialog leaves the list, in every language, at 100% and 200% text and at the
/// heights of the smallest windows. The line holds the reference and at most one short note about the chosen image. The sentence
/// in full and the digest are in the review. When even that leaves the list less than one whole row, the note moves to the top of
/// the scrolling area, and <see cref="DialogBodyLayout.PlaceNotice"/> decides that.
/// </summary>
/// <remarks>
/// The heights are modeled, not measured: a text model (the one of <see cref="ImagesResultFitTests"/>, checked there against the
/// results measured in the VM) lays the real strings of each language out at the width of the dialog. The height of a line of text
/// (33.2 DIP for 14 px text at 200%) is the one measured in the VM; the 654 DIP of content is computed from the dialog's widest
/// size of 720 DIP, and the rest comes from the XAML. The review of the first version computed 70 DIP for the reference, 57 for the
/// architecture note and 142 for the digest line in English, 280 DIP together: the first test checks the model against them. The VM
/// run of <c>-ImagePicker -MinimumSize</c> at 200% text says what is.
/// </remarks>
public sealed class ImagePickerNoticeFitTests(ITestOutputHelper output)
{
    private const string mssql = "mcr.microsoft.com/mssql/server:2022-latest";

    // Segoe UI Variable text: a 14 px line is 16.6 DIP high and a 12 px line 14.2, times the text scale.
    private const double bodyLine = 16.6;
    private const double captionLine = 14.2;

    // The dialog is 720 DIP wide, which leaves 654 DIP for its content. The line above the buttons has a border and 8 DIP of padding
    // on each side. The scrolling area has a margin of 12 DIP for the scroll bar.
    private const double dialogContent = 654;
    private const double wellInset = 18;
    private const double listInset = 12;

    // A border and 4 DIP of padding above and below the text of the line, 4 DIP between its texts, and 12 DIP between the parts of the
    // body.
    private const double wellFrame = 10;
    private const double lineGap = 4;
    private const double sectionGap = 12;

    // The advance of Cascadia Mono, in em.
    private const double monospaceEm = 0.586;

    // Padding of 6 DIP above and below a row, and what the list item adds: the review computed 113 DIP for a tag row at 200%.
    private const double rowChrome = 23;

    private static readonly string[] locales = ["en-US", "de-DE", "es-ES", "fr-FR", "ja-JP"];

    public static TheoryData<string> Locales() => new(locales);

    public static TheoryData<string, double, double> Sizes()
    {
        var data = new TheoryData<string, double, double>();
        foreach (var locale in locales)
            foreach (var scale in new[] { 1.0, 2.0 })
                foreach (var root in new[] { 600.0, 640.0, 720.0, 800.0 })
                    data.Add(locale, scale, root);
        return data;
    }

    /// <summary>What a language says in the dialog about the x64-only starter on an ARM64 PC, and how tall it is.</summary>
    private sealed record Heights(
        string Locale, double Scale, double Root,
        double Body, double From, double Reference, double Short, int ShortLines, double Full, double Digest, double Row,
        double ViewportOld, double ViewportLine, double ViewportList)
    {
        public double ShortSpace => Short + lineGap;

        public override string ToString() =>
            $"{Locale} {Scale * 100:0}% root {Root:0}: body {Body:0}, From {From:0}, reference {Reference:0.0}, short {Short:0.0} " +
            $"({ShortLines} lines), full {Full:0.0}, digest {Digest:0.0}, row {Row:0.0}; the list keeps {ViewportOld:0} before, " +
            $"{ViewportLine:0} with the short note in the line, {ViewportList:0} with it in the list";
    }

    private static async Task<(IReadOnlyDictionary<string, string> Table, PickerFixture Fixture)> OpenAsync(string locale)
    {
        var table = OperationOutcomeTests.Resources(locale);
        var fixture = await PickerFixture.OpenAsync(RuntimeArchitecture.Arm64, strings: new ResourceStrings(key => table[key]));
        fixture.Picker.Choose(fixture.Row("mssql-server-2022"));
        return (table, fixture);
    }

    private static string Format(IReadOnlyDictionary<string, string> table, string key, params object[] arguments) =>
        string.Format(CultureInfo.InvariantCulture, table[key], arguments);

    private static int Lines(string text, double scale, double width) => ImagesResultFitTests.Lines(text, 12 * scale, width);

    private static double NoteHeight(string text, double scale, double width) => Lines(text, scale, width) * captionLine * scale;

    private static double ReferenceHeight(string prefix, string reference, double scale)
    {
        var used = ImagesResultFitTests.Width(prefix, 14 * scale) + reference.Length * monospaceEm * 14 * scale;
        return Math.Max(1, Math.Ceiling(used / (dialogContent - wellInset))) * bodyLine * scale;
    }

    // A tag row: the name, its architectures, and its size and date beside each other where they fit.
    private static double RowHeight(IReadOnlyDictionary<string, string> table, double scale)
    {
        var width = dialogContent - listInset - 8;
        var architectures = Format(table, "ImagePickerArchitectures", table["ImagePickerArchX64Only"]);
        var size = Format(table, "ImagePickerTagSize", "27 MB");
        var updated = Format(table, "ImagePickerTagUpdated", "12/22/2026");
        var together = ImagesResultFitTests.Width(size, 12 * scale) + 16 + ImagesResultFitTests.Width(updated, 12 * scale) <= width;
        var lines = Lines(architectures, scale, width) + (together ? 1 : 2);
        return rowChrome + bodyLine * scale + captionLine * scale * lines;
    }

    private static async Task<Heights> MeasureAsync(string locale, double scale, double root, string? reference = null)
    {
        var (table, fixture) = await OpenAsync(locale);
        var picker = fixture.Picker;
        var full = fixture.Pull.ChosenFacts!.ArchitectureNotice!;
        var digest = Format(table, "ImagePullConfirmationDigest", LiveFixture.Digest);
        var textWidth = dialogContent - wellInset;
        var referenceHeight = ReferenceHeight(picker.ReviewReferencePrefix, reference ?? picker.ReviewReference, scale);
        var shortLines = Lines(picker.ReviewNotice, scale, textWidth);
        var shortNote = shortLines * captionLine * scale;
        var fullNote = NoteHeight(full, scale, textWidth);
        var digestLine = NoteHeight(digest, scale, textWidth);
        // The combo box is as high as its text and its padding, and never less than 32 DIP.
        var from = Math.Max(32, bodyLine * scale + 14);
        var body = DialogBodyLayout.Fit(root, scale, allowance: 560, templateMaxHeight: 756, keepsHeight: true).Max;
        var room = body - from - 2 * sectionGap;
        return new Heights(
            locale, scale, root, body, from, referenceHeight, shortNote, shortLines, fullNote, digestLine, RowHeight(table, scale),
            ViewportOld: room - (wellFrame + referenceHeight + lineGap + fullNote + lineGap + digestLine),
            ViewportLine: room - (wellFrame + referenceHeight + lineGap + shortNote),
            ViewportList: room - (wellFrame + referenceHeight));
    }

    // What the dialog's code does with the answers, one layout pass at a time. The copy of the note in the other place is as wide as the
    // line or a few DIP wider, so it may measure up to a line less: that is what <paramref name="otherPlaceLess"/> is.
    private static NoticePlace Settle(NoticePlace start, double viewportInTheLine, double noticeSpace, double wholeRow, double otherPlaceLess)
    {
        var place = start;
        for (var pass = 0; pass < 6; pass++)
        {
            var inTheLine = place == NoticePlace.LineAboveTheButtons;
            // With the note out of the line, the scrolling area has the room that the note took.
            var viewport = inTheLine ? viewportInTheLine : viewportInTheLine + noticeSpace;
            var space = inTheLine ? noticeSpace : noticeSpace - otherPlaceLess;
            var next = DialogBodyLayout.PlaceNotice(place, viewport, space, wholeRow);
            if (next == place)
                return place;
            place = next;
        }
        throw new Xunit.Sdk.XunitException(
            $"The note kept moving between its two places: the list has {viewportInTheLine} with the note in the line, the note takes {noticeSpace}, " +
            $"a row is {wholeRow}, the other place measures {otherPlaceLess} less.");
    }

    private static NoticePlace Settle(NoticePlace start, Heights h, double otherPlaceLess) =>
        Settle(start, h.ViewportLine, h.ShortSpace, h.Row, otherPlaceLess);

    // ---- The heights

    [Fact]
    public async Task TheModelReproducesTheHeightsThatTheReviewComputedForEnglishAt200Percent()
    {
        var h = await MeasureAsync("en-US", 2, 640);
        output.WriteLine(h.ToString());

        // The review computed 70, 57 and 142 DIP, and about 280 DIP together with the frame and the gaps of the line. The digest line
        // is four or five lines, depending on where the long digest breaks.
        Assert.InRange(h.Reference, 62, 78);
        Assert.InRange(h.Full, 51, 63);
        Assert.InRange(h.Digest, 110, 156);
        Assert.InRange(h.Reference + h.Full + h.Digest + wellFrame + 2 * lineGap, 250, 300);
    }

    [Fact]
    public async Task TheLineOfTheFirstVersionLeftLessThanOneWholeRowAtTheSmallestWindowAndTheShortLineLeavesRoomForOneInEveryLanguage()
    {
        foreach (var locale in locales)
        {
            var h = await MeasureAsync(locale, 2, 640);
            output.WriteLine(h.ToString());

            Assert.True(h.ViewportOld < h.Row, $"The first version already left a whole row: {h}");
            Assert.True(h.ViewportLine >= h.Row, $"The short note leaves less than one whole row: {h}");
        }
    }

    [Theory]
    [MemberData(nameof(Locales))]
    public async Task TheShortNoteIsAtMostTwoLinesAtTheWidestTextAndShorterThanItsSentence(string locale)
    {
        var (table, fixture) = await OpenAsync(locale);
        var full = fixture.Pull.ChosenFacts!.ArchitectureNotice!;
        var none = Format(table, "ImagePickerNoticeShortNone", "ARM64");

        Assert.True(fixture.Picker.ReviewNotice.Length < full.Length, $"{locale}: {fixture.Picker.ReviewNotice}");
        Assert.Equal(Format(table, "ImagePickerNoticeShort", "x64", "ARM64"), fixture.Picker.ReviewNotice);
        Assert.Equal(Format(table, "ImagePickerArchitectureNotice", "x64", "ARM64"), full);
        Assert.Contains("x64", fixture.Picker.ReviewNotice, StringComparison.Ordinal);
        Assert.Contains("ARM64", fixture.Picker.ReviewNotice, StringComparison.Ordinal);
        Assert.Contains("ARM64", none, StringComparison.Ordinal);
        Assert.True(none.Length < Format(table, "ImagePickerArchitectureNoticeNone", "ARM64").Length);
        foreach (var scale in new[] { 1.0, 2.0 })
        {
            Assert.InRange(Lines(fixture.Picker.ReviewNotice, scale, dialogContent - wellInset), 1, 2);
            Assert.InRange(Lines(none, scale, dialogContent - wellInset), 1, 2);
        }
    }

    // ---- What the rule does with them

    [Theory]
    [MemberData(nameof(Sizes))]
    public async Task TheListKeepsOneWholeRowWhereverMovingTheNoteMakesRoomForItInEveryLanguageAndTextSize(string locale, double scale, double root)
    {
        var h = await MeasureAsync(locale, scale, root);

        var place = Settle(NoticePlace.LineAboveTheButtons, h, otherPlaceLess: 0);
        var kept = place == NoticePlace.LineAboveTheButtons ? h.ViewportLine : h.ViewportList;

        if (h.ViewportList >= h.Row)
            Assert.True(kept >= h.Row, $"A whole row was possible and the list kept {kept:0.0}: {h}");
        if (h.ViewportLine >= h.Row)
            Assert.Equal(NoticePlace.LineAboveTheButtons, place);
        else
            Assert.Equal(NoticePlace.TopOfTheList, place);
    }

    [Theory]
    [MemberData(nameof(Sizes))]
    public async Task TheNoteDoesNotMoveBackAndForthWhenItsOtherPlaceMeasuresALineLess(string locale, double scale, double root)
    {
        var h = await MeasureAsync(locale, scale, root);
        // The scrolling area is a few DIP wider than the line, so the note can take a line less there, never more, and never a
        // line less when it has only one.
        var oneLine = captionLine * scale;
        var measures = h.ShortLines >= 2 ? new[] { 0.0, oneLine } : new[] { 0.0 };

        foreach (var otherPlaceLess in measures)
        {
            // Settle throws when the note never comes to rest, and each rest must hold.
            var fromTheLine = Settle(NoticePlace.LineAboveTheButtons, h, otherPlaceLess);
            var fromTheList = Settle(NoticePlace.TopOfTheList, h, otherPlaceLess);
            Assert.Equal(fromTheLine, Settle(fromTheLine, h, otherPlaceLess));
            Assert.Equal(fromTheList, Settle(fromTheList, h, otherPlaceLess));
        }
    }

    // A reference at the length that the dialog accepts takes five lines at 200%, and the line then leaves less than one whole row
    // beside the note. This is the case that the move to the top of the list is for: the reference stays in the line, the buttons stay,
    // and the list keeps a whole row.
    [Fact]
    public async Task ALongReferenceAt200PercentMovesTheNoteToTheTopOfTheListAndTheListKeepsOneWholeRowInEveryLanguage()
    {
        var longReference = "docker.io/library/" + new string('a', 120) + ":latest";
        foreach (var locale in locales)
        {
            var h = await MeasureAsync(locale, 2, 640, longReference);
            var place = Settle(NoticePlace.LineAboveTheButtons, h, otherPlaceLess: 0);
            output.WriteLine($"{h} => {place}");

            Assert.True(h.ViewportLine < h.Row, $"The note would have left a whole row in the line: {h}");
            Assert.True(h.ViewportList >= h.Row, $"The window has no room for a whole row even without the note: {h}");
            Assert.Equal(NoticePlace.TopOfTheList, place);
            // It stays there while the window stays as it is: the line holds the reference alone.
            Assert.Equal(NoticePlace.TopOfTheList, Settle(NoticePlace.TopOfTheList, h, otherPlaceLess: 0));
        }
    }

    [Fact]
    public async Task ALongReferenceAt100PercentKeepsTheNoteInTheLineInEveryLanguage()
    {
        var longReference = "docker.io/library/" + new string('a', 120) + ":latest";
        foreach (var locale in locales)
        {
            var h = await MeasureAsync(locale, 1, 640, longReference);

            Assert.Equal(NoticePlace.LineAboveTheButtons, Settle(NoticePlace.LineAboveTheButtons, h, otherPlaceLess: 0));
            Assert.True(h.ViewportLine >= h.Row, h.ToString());
        }
    }

    // Wherever the room of the list falls, from far less than a row to a row and several notes more, the note comes to rest, however many
    // lines the note has and however much less (up to one line) the other place measures it. A note that took a line more or less in
    // the other place would otherwise jump back and forth.
    [Theory]
    [InlineData(2.0)]
    [InlineData(1.0)]
    public void TheNoteComesToRestForEveryRoomOfTheList(double scale)
    {
        var row = 56.5 * scale;
        var line = captionLine * scale;
        foreach (var lines in new[] { 1, 2, 3 })
        {
            var space = lines * line + lineGap;
            var lessMeasures = lines == 1 ? new[] { 0.0 } : new[] { 0.0, line };
            foreach (var otherPlaceLess in lessMeasures)
            {
                for (var room = row - 3 * space; room <= row + 3 * space; room += 0.5)
                {
                    var fromTheLine = Settle(NoticePlace.LineAboveTheButtons, room, space, row, otherPlaceLess);
                    var fromTheList = Settle(NoticePlace.TopOfTheList, room, space, row, otherPlaceLess);
                    // A note in the line stays while the list keeps a row. A note that moved needs the room of a row and the note.
                    if (room >= row + 2 * space)
                        Assert.Equal(NoticePlace.LineAboveTheButtons, fromTheList);
                    if (room < row)
                        Assert.Equal(NoticePlace.TopOfTheList, fromTheLine);
                }
            }
        }
    }

    // The review's case: an x64-only tag on an ARM64 PC, at the smallest window, at 100% and 200% text, in every language. The note stays
    // in the line, the line holds the reference and the note, and the list keeps one whole row.
    [Fact]
    public async Task AtTheSmallestWindowTheNoteStaysInTheLineInEveryLanguageAndTheListKeepsOneWholeRow()
    {
        foreach (var locale in locales)
        {
            foreach (var scale in new[] { 1.0, 2.0 })
            {
                var h = await MeasureAsync(locale, scale, 640);
                var place = Settle(NoticePlace.LineAboveTheButtons, h, otherPlaceLess: 0);
                output.WriteLine($"{h} => {place}");

                Assert.Equal(NoticePlace.LineAboveTheButtons, place);
                Assert.True(h.ViewportLine >= h.Row, h.ToString());
            }
        }
    }

    // A filter that matches nothing empties the list, and the next key fills it again. With a long reference at 200% text the note is at
    // the top of the list, and it stays there all along: it neither goes into the line while the list is empty nor needs to come back.
    // A note in the line stays in the line the same way.
    [Fact]
    public async Task AListThatEmptiesAndFillsAgainLeavesTheNoteWhereItWasInEveryLanguage()
    {
        var longReference = "docker.io/library/" + new string('a', 120) + ":latest";
        foreach (var locale in locales)
        {
            var long200 = await MeasureAsync(locale, 2, 640, longReference);
            Assert.Equal(NoticePlace.TopOfTheList, Settle(NoticePlace.LineAboveTheButtons, long200, otherPlaceLess: 0));

            var emptied = DialogBodyLayout.PlaceNotice(NoticePlace.TopOfTheList, long200.ViewportList, long200.ShortSpace, wholeRow: 0);
            Assert.Equal(NoticePlace.TopOfTheList, emptied);
            Assert.Equal(NoticePlace.TopOfTheList, Settle(emptied, long200, otherPlaceLess: 0));

            var usual = await MeasureAsync(locale, 2, 640);
            var kept = DialogBodyLayout.PlaceNotice(NoticePlace.LineAboveTheButtons, usual.ViewportLine, usual.ShortSpace, wholeRow: 0);
            Assert.Equal(NoticePlace.LineAboveTheButtons, kept);
            Assert.Equal(NoticePlace.LineAboveTheButtons, Settle(kept, usual, otherPlaceLess: 0));
        }
    }

    [Theory]
    // The note stays in the line while the list keeps one whole row, and the boundary is inclusive.
    [InlineData(NoticePlace.LineAboveTheButtons, 113, 33, 113, NoticePlace.LineAboveTheButtons)]
    [InlineData(NoticePlace.LineAboveTheButtons, 112.9, 33, 113, NoticePlace.TopOfTheList)]
    [InlineData(NoticePlace.LineAboveTheButtons, 400, 33, 113, NoticePlace.LineAboveTheButtons)]
    // It goes back only when the list would keep one whole row and room for the note once more.
    [InlineData(NoticePlace.TopOfTheList, 179, 33, 113, NoticePlace.LineAboveTheButtons)]
    [InlineData(NoticePlace.TopOfTheList, 178.9, 33, 113, NoticePlace.TopOfTheList)]
    [InlineData(NoticePlace.TopOfTheList, 120, 33, 113, NoticePlace.TopOfTheList)]
    // While no list is shown the note stays where it is: a list that empties for a moment, for example under a filter that matches
    // nothing, must not move it, and the next key must not move it back.
    [InlineData(NoticePlace.TopOfTheList, 10, 33, 0, NoticePlace.TopOfTheList)]
    [InlineData(NoticePlace.TopOfTheList, 400, 33, 0, NoticePlace.TopOfTheList)]
    [InlineData(NoticePlace.LineAboveTheButtons, 10, 33, 0, NoticePlace.LineAboveTheButtons)]
    // A note with no height yet stays where it is.
    [InlineData(NoticePlace.TopOfTheList, 10, 0, 113, NoticePlace.TopOfTheList)]
    [InlineData(NoticePlace.LineAboveTheButtons, 10, 0, 113, NoticePlace.LineAboveTheButtons)]
    // A measure that is not a number changes nothing.
    [InlineData(NoticePlace.TopOfTheList, double.NaN, 33, 113, NoticePlace.TopOfTheList)]
    [InlineData(NoticePlace.LineAboveTheButtons, 400, double.PositiveInfinity, 113, NoticePlace.LineAboveTheButtons)]
    [InlineData(NoticePlace.TopOfTheList, 400, 33, double.NaN, NoticePlace.TopOfTheList)]
    public void PlaceNoticeDecidesFromTheViewportTheNoteAndOneWholeRow(
        NoticePlace current, double viewport, double noticeSpace, double wholeRow, NoticePlace expected) =>
        Assert.Equal(expected, DialogBodyLayout.PlaceNotice(current, viewport, noticeSpace, wholeRow));

    // ---- What people read

    [Theory]
    [MemberData(nameof(Locales))]
    public async Task ThePickerCarriesTheShortNoteAndTheReviewCarriesTheSentenceAndTheDigestInEveryLanguage(string locale)
    {
        var (table, fixture) = await OpenAsync(locale);
        var shortNote = Format(table, "ImagePickerNoticeShort", "x64", "ARM64");

        Assert.Equal(shortNote, fixture.Picker.ReviewNotice);
        Assert.Equal($"{fixture.Picker.ReviewReferencePrefix}{mssql}{fixture.Picker.ReviewReferenceSuffix} {shortNote}", fixture.Picker.ReviewAnnouncement);
        Assert.Equal(Format(table, "ImagePickerArchitectureNotice", "x64", "ARM64"), fixture.Pull.ChosenFacts!.ArchitectureNotice);
        Assert.DoesNotContain(Format(table, "ImagePickerArchitectureNotice", "x64", "ARM64"), fixture.Picker.ReviewAnnouncement, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ATagWithNoLinuxBuildForThisPcGetsTheShortNoticeAndTheReviewKeepsTheSentenceAndTheDigest()
    {
        var live = await LiveFixture.OpenAsync(RuntimeArchitecture.Arm64);
        live.Hub.OnTags = (_, _, _, _) => Task.FromResult(LiveFixture.Tags(
            false, LiveFixture.Tag("windows-only", LiveFixture.Digest, "windows/amd64"), LiveFixture.Tag("both", LiveFixture.Digest, "linux/amd64", "linux/arm64")));
        live.Hub.OnAllowance = _ => Task.FromResult(new DockerHubPullAllowance(100, 87, TimeSpan.FromHours(6)));
        live.Select(ImagePickerSource.DockerHub);
        live.Picker.LiveQuery = "nginx";
        await live.Picker.SearchAsync();
        await live.Picker.AllowAndSearchAsync();

        Assert.True(live.Picker.ChooseTag(live.Picker.Live.Tags[0]));

        Assert.Equal("No Linux build for ARM64, so it may not run.", live.Picker.ReviewNotice);
        Assert.Equal(
            "This image has no Linux build for ARM64, the architecture of this PC, so it may not run.",
            live.Pull.ChosenFacts!.ArchitectureNotice);
        Assert.Equal(LiveFixture.Digest, live.Pull.ChosenFacts.Digest);
        Assert.DoesNotContain(LiveFixture.Digest, live.Picker.ReviewAnnouncement, StringComparison.Ordinal);
        var message = live.Pull.ConfirmationMessage(new ImagePullRequest(live.Pull.Reference, AllTags: false), new RuntimeSession(70, "PodWin"));
        Assert.Contains("This image has no Linux build for ARM64", message, StringComparison.Ordinal);
        Assert.Contains(LiveFixture.Digest, message, StringComparison.Ordinal);

        Assert.True(live.Picker.ChooseTag(live.Picker.Live.Tags[1]));

        Assert.Equal("", live.Picker.ReviewNotice);
    }
}

using PodWin.Presentation;

namespace PodWin.Core.Tests;

/// <summary>
/// What fits on the Images page while a pull or load result is open: every result, in every language, at both window
/// sizes, by the rule on <see cref="ImagesVerticalBudget"/>. The heights of the page and of the English results are
/// measured at 200% text in the VM (wave1e-t200, captures at 2 pixels per DIP). The other languages are modeled from
/// their real strings, with a text model that is checked against the measured English results, so their numbers say what
/// to expect and the VM run says what is.
/// </summary>
public sealed class ImagesResultFitTests
{
    // Measured at 200% text.
    private const double scale = 2;
    private const double buttonRowHeight = 46.5;
    private const double resultGap = 12;
    private const double barChrome = 96;
    private const double textLineHeight = 33.2;
    // A result's text starts 58 DIP inside the bar and ends 57 DIP before its right edge.
    private const double textInset = 115;
    // InfoBar leaves 18 DIP between its action button and its bottom edge.
    private const double barBottomPadding = 18;

    // The page is 465 DIP high at 1200 x 800, where the navigation pane is open and the page is 737 wide. At 900 x 640
    // the pane is compact, so the page is 312 high and 790 wide.
    private static readonly (string Name, double Host, double Width)[] windows =
        [("1200 x 800", 465, 737), ("900 x 640", 312, 790)];

    private static readonly string[] locales = ["en-US", "de-DE", "es-ES", "fr-FR", "ja-JP"];
    private static readonly RuntimeSession session = new(70, "PodWin");

    public static TheoryData<string> Locales() => new(locales);

    private sealed record Result(string Name, bool IsShort, string Title, string Message);

    // Everything a pull or a load can say on the result bar. Short results are the ones that the harness checks at the
    // smallest window: done, canceled and refresh failed.
    private static List<Result> Results(string locale)
    {
        var table = OperationOutcomeTests.Resources(locale);
        var strings = new ResourceStrings(key => table[key]);
        var results = new List<Result>();
        void Add(string name, bool isShort, OperationReport report, InventoryRefresh refresh = InventoryRefresh.NotRun,
            string? refreshedText = null)
        {
            var shown = OutcomeRule.Present(strings, report, refresh, refreshedText);
            results.Add(new(name, isShort, shown.Title, shown.Message));
        }
        string Text(string key) => strings.GetString(key);

        var pulled = new OperationReport(OperationResult.Succeeded, Text("ImagePullOutcomeSucceededTitle"));
        Add("pull done", true, pulled);
        Add("pull done, refresh failed", true, pulled, InventoryRefresh.Failed);
        Add("pull canceled", true, new(OperationResult.Canceled, Text("ImagePullOutcomeCanceledTitle"), Text("ImagePullCanceled")));
        foreach (var key in new[] { "ImagePullFailed", "OperationFailedUnavailable", "OperationFailedAccessDenied", "OperationFailedIo" })
            Add($"pull failed ({key})", false, new(OperationResult.Failed, Text("ImagePullOutcomeFailedTitle"), Text(key)));
        foreach (var key in new[]
                 {
                     "WslcFailurePodWinUpdateNeeded", "WslcFailureWslUpdateNeeded", "WslcFailureContainersBlocked",
                     "WslcFailureRegistryBlocked"
                 })
            Add($"pull refused ({key})", false,
                new(OperationResult.Failed, Text("ImagePullOutcomeFailedTitle"), Text(key), NothingChanged: true));
        Add("pull unknown", false, OperationReport.Unknown(strings, "example.invalid/podwin/pulled:fixture"));

        var loaded = new OperationReport(OperationResult.Succeeded, Text("ImageLoadSucceeded"));
        foreach (var key in new[] { "ImageLoadRefreshedNoChange", "ImageLoadRefreshedUnverified" })
            Add($"load done ({key})", false, loaded, InventoryRefresh.Succeeded, Text(key));
        Add("load done (changed)", false, loaded, InventoryRefresh.Succeeded,
            string.Format(System.Globalization.CultureInfo.CurrentCulture, Text("ImageLoadRefreshedChanged"), 3));
        Add("load done, refresh failed", false, loaded, InventoryRefresh.Failed);
        foreach (var key in new[] { "ImageLoadNothingLoaded", "ImageLoadCanceled", "ImageLoadCanceledBeforeDispatch" })
            Add($"load canceled ({key})", false,
                new(OperationResult.Canceled, Text("ImageLoadCanceledTitle"), Text(key), NothingChanged: key == "ImageLoadNothingLoaded"));
        foreach (var key in new[]
                 {
                     "ImageLoadRefusedBusy", "ImageLoadRefusedStale", "ImageLoadUnavailable", "ImageLoadSourceUnreadable",
                     "ImageLoadSourceRejected", "ImageLoadTooLarge", "ImageLoadUnsupportedFormat", "ImageLoadCopyFailed",
                     "WslcFailurePodWinUpdateNeeded", "WslcFailureWslUpdateNeeded", "WslcFailureContainersBlocked",
                     "WslcFailureRegistryBlocked"
                 })
            Add($"load not loaded ({key})", false,
                new(OperationResult.Failed, Text("ImageLoadFailedTitle"), Text(key), NothingChanged: true));
        Add("load failed", false, new(OperationResult.Failed, Text("ImageLoadFailedTitle"),
            string.Format(System.Globalization.CultureInfo.CurrentCulture, Text("ImageLoadFailed"), "0x80004005")));
        return results;
    }

    // ---- The text model

    // Segoe UI Variable Text advance widths in em for the common letters. Accented letters take their base letter's
    // width, and Japanese characters are one em wide. The Pull image dialog's tests use this model too.
    internal static double Advance(char c)
    {
        if (c == ' ')
            return 0.27;
        if (c >= 0x2E80 || c is >= '\uFF00' and <= '\uFFEF')
            return 1.0;
        if ("ijl.,:;!|'’".Contains(c))
            return 0.25;
        if ("frt()[]-/I".Contains(c))
            return 0.34;
        return c switch
        {
            'm' => 0.85,
            'w' => 0.75,
            'M' => 0.9,
            'W' => 0.95,
            _ when char.IsDigit(c) => 0.55,
            _ when char.IsUpper(c) => 0.64,
            _ => 0.5
        };
    }

    internal static double Width(string text, double fontSize) => text.Sum(Advance) * fontSize;

    // Greedy wrapping between words, and between Japanese characters. A word that is wider than a line wraps anywhere,
    // as the bar lets it.
    internal static int Lines(string text, double fontSize, double width)
    {
        var lines = 1;
        var used = 0.0;
        var space = Advance(' ') * fontSize;
        foreach (var token in Tokens(text))
        {
            var wide = Width(token, fontSize);
            var gap = used == 0 || token[0] >= 0x2E80 ? 0 : space;
            if (used + gap + wide <= width)
            {
                used += gap + wide;
                continue;
            }
            if (wide > width)
            {
                lines += (int)Math.Ceiling((used + gap + wide) / width) - 1;
                used = (used + gap + wide) % width;
                continue;
            }
            lines++;
            used = wide;
        }
        return lines;
    }

    private static IEnumerable<string> Tokens(string text)
    {
        var word = new System.Text.StringBuilder();
        foreach (var c in text)
        {
            if (c == ' ' || c >= 0x2E80)
            {
                if (word.Length > 0)
                    yield return word.ToString();
                word.Clear();
                if (c != ' ')
                    yield return c.ToString();
            }
            else
                word.Append(c);
        }
        if (word.Length > 0)
            yield return word.ToString();
    }

    private static double BarHeight(Result result, double pageWidth)
    {
        const double fontSize = 14 * scale;
        var width = pageWidth - textInset;
        // The title is semibold, which is a little wider.
        var lines = Lines(result.Title, fontSize * 1.06, width) + Lines(result.Message, fontSize, width);
        return barChrome + textLineHeight * lines;
    }

    private static ResultSpace SpaceOf(double bar) => new(buttonRowHeight + resultGap + bar, bar);

    // ---- What is measured

    // The model has to reproduce the heights that the VM measured for the English results at 1200 x 800, within the
    // 2 DIP that a capture can be read to.
    [Theory]
    [InlineData("pull done", 162.5)]
    [InlineData("pull done, refresh failed", 162.5)]
    [InlineData("pull canceled", 227.5)]
    [InlineData("pull failed (ImagePullFailed)", 261.5)]
    public void TheModelReproducesTheEnglishResultsThatWereMeasured(string name, double measured)
    {
        var result = Assert.Single(Results("en-US"), result => result.Name == name);

        Assert.InRange(BarHeight(result, 737), measured - 2, measured + 2);
    }

    // ---- What the rule does with them

    // Every pull and load result in English fits with its buttons at the size of the smoke window, which leaves the
    // list one whole row. The short results fit whole at the smallest window.
    [Fact]
    public void EveryEnglishResultFitsWithItsButtonsAtTheDefaultSizeAndTheShortOnesFitWholeAtTheSmallest()
    {
        foreach (var result in Results("en-US"))
        {
            var large = SpaceOf(BarHeight(result, 737));
            Assert.Equal(ResultFit.ButtonsAndResult, ImagesVerticalBudget.Fit(465, scale, rowsStacked: true, large));
            Assert.True(ImagesVerticalBudget.TryControlCap(465, scale, rowsStacked: true, large, out var cap));
            Assert.True(cap >= large.WithButtons - 0.01, result.Name);
            // One whole stacked row (88) and the gap above it stay for the list.
            Assert.True(465 - cap >= ImagesVerticalBudget.ListRoom(scale, rowsStacked: true) - 0.01, result.Name);

            if (!result.IsShort)
                continue;
            var small = SpaceOf(BarHeight(result, 790));
            Assert.NotEqual(ResultFit.ResultCutOff, ImagesVerticalBudget.Fit(312, scale, rowsStacked: true, small));
            Assert.True(ImagesVerticalBudget.TryControlCap(312, scale, rowsStacked: true, small, out var smallCap));
            Assert.True(smallCap >= small.Alone - 0.01, result.Name);
        }
    }

    // In every language the cap shows a result whole when the page can, keeps half a row for the list at least, and
    // never goes under the usual split.
    [Theory]
    [MemberData(nameof(Locales))]
    public void EveryResultInEveryLanguageGetsACapThatKeepsTheListAlive(string locale)
    {
        var results = Results(locale);
        Assert.True(results.Count >= 25);
        foreach (var (name, host, width) in windows)
        {
            var usual = ImagesVerticalBudget.ControlCap(host, scale, rowsStacked: true);
            foreach (var result in results)
            {
                var space = SpaceOf(BarHeight(result, width));
                Assert.True(ImagesVerticalBudget.TryControlCap(host, scale, rowsStacked: true, space, out var cap));
                var label = $"{locale}, {name}, {result.Name}: result {space.Alone}, cap {cap}";
                Assert.True(cap >= usual - 0.01, label);
                Assert.True(host - cap >= ImagesVerticalBudget.ListRoomAtFloor(scale, true) - 0.01, label);
                switch (ImagesVerticalBudget.Fit(host, scale, rowsStacked: true, space))
                {
                    case ResultFit.ButtonsAndResult:
                        Assert.True(cap >= space.WithButtons - 0.01, label);
                        Assert.True(host - cap >= ImagesVerticalBudget.ListRoom(scale, true) - 0.01, label);
                        break;
                    case ResultFit.ResultOnly:
                        Assert.True(cap >= space.Alone - 0.01, label);
                        break;
                    default:
                        Assert.True(cap < space.Alone, label);
                        break;
                }
            }
        }
    }

    // At the smallest window nothing fits beside its buttons and one whole row. The whole result with its Refresh
    // inventory button is what has to be there, in every language: at most the bar's own padding below the button may be
    // cut. (The long results in German, French and Japanese are cut more. The text starts at the top and the button is
    // reached by scrolling or by keyboard.)
    [Theory]
    [MemberData(nameof(Locales))]
    public void EveryShortResultKeepsItsRefreshButtonWholeAtTheSmallestWindowInEveryLanguage(string locale)
    {
        foreach (var result in Results(locale).Where(result => result.IsShort))
        {
            var space = SpaceOf(BarHeight(result, 790));
            Assert.True(ImagesVerticalBudget.TryControlCap(312, scale, rowsStacked: true, space, out var cap));
            Assert.True(cap + barBottomPadding >= space.Alone - 0.01, $"{locale}, {result.Name}: result {space.Alone}, cap {cap}");
        }
    }

    // The rule on ImagesVerticalBudget at the smallest window, for every result in every language. No result is shown
    // with its buttons. The whole result wins over the second half of the list's row. The list keeps one whole stacked
    // row wherever the result leaves the room for it: with a page of 312 and a row and its gap of 100, that is a result up
    // to 212 DIP. A taller one takes the list down to half a row, and one taller than 256 is cut off.
    [Theory]
    [MemberData(nameof(Locales))]
    public void AtTheSmallestWindowTheWholeResultWinsAndTheListKeepsAWholeRowWhereTheResultLeavesRoomForIt(string locale)
    {
        const double host = 312;
        var wholeRow = ImagesVerticalBudget.ListRoom(scale, rowsStacked: true);
        var halfRow = ImagesVerticalBudget.ListRoomAtFloor(scale, rowsStacked: true);
        Assert.Equal(100, wholeRow);
        Assert.Equal(56, halfRow);

        var keptAWholeRow = new List<string>();
        foreach (var result in Results(locale))
        {
            var space = SpaceOf(BarHeight(result, 790));
            Assert.True(ImagesVerticalBudget.TryControlCap(host, scale, rowsStacked: true, space, out var cap));
            var fit = ImagesVerticalBudget.Fit(host, scale, rowsStacked: true, space);
            var label = $"{locale}, {result.Name}: result {space.Alone}, cap {cap}, {fit}";
            var listLeft = host - cap;

            // Not even the shortest result leaves room for the button row as well.
            Assert.NotEqual(ResultFit.ButtonsAndResult, fit);
            if (space.Alone <= host - wholeRow)
            {
                Assert.Equal(ResultFit.ResultOnly, fit);
                Assert.Equal(space.Alone, cap, 0.01);
                Assert.True(listLeft >= wholeRow - 0.01, label);
                keptAWholeRow.Add(result.Name);
            }
            else if (space.Alone <= host - halfRow)
            {
                Assert.Equal(ResultFit.ResultOnly, fit);
                Assert.Equal(space.Alone, cap, 0.01);
                Assert.True(listLeft >= halfRow - 0.01 && listLeft < wholeRow, label);
            }
            else
            {
                Assert.Equal(ResultFit.ResultCutOff, fit);
                Assert.True(cap < space.Alone && listLeft >= halfRow - 0.01, label);
            }
        }

        Assert.NotEmpty(keptAWholeRow);
        if (locale == "en-US")
        {
            // The results that the harness shows whole at the smallest window, and that leave the list its row.
            Assert.Contains("pull done", keptAWholeRow);
            Assert.Contains("pull done, refresh failed", keptAWholeRow);
        }
    }

    // At the default window every English result keeps the button row with it, and the list one whole row.
    [Fact]
    public void AtTheDefaultWindowEveryEnglishResultKeepsItsButtonsAndTheListAWholeRow()
    {
        foreach (var result in Results("en-US"))
        {
            var space = SpaceOf(BarHeight(result, 737));
            Assert.True(ImagesVerticalBudget.TryControlCap(465, scale, rowsStacked: true, space, out var cap));
            Assert.Equal(ResultFit.ButtonsAndResult, ImagesVerticalBudget.Fit(465, scale, rowsStacked: true, space));
            Assert.True(cap >= space.WithButtons - 0.01, result.Name);
            Assert.True(465 - cap >= ImagesVerticalBudget.ListRoom(scale, rowsStacked: true) - 0.01, result.Name);
        }
    }
}

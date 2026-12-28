namespace PodWin.Presentation;

public static class DialogBodyLayout
{
    public const double MinBodyHeight = 640;
    public const double MaxBodyHeight = 820;
    public const double ChromeHeight = 176;
    public const double ChromeTextScaleGrowth = 44;
    public const double WindowMargin = 32;

    /// <summary>The part of <see cref="ChromeHeight"/> that is the template's row of buttons: one line and the space around it.</summary>
    public const double ButtonRowHeight = 80;

    /// <summary>How much the row of buttons grows from 100% to 200% text.</summary>
    public const double ButtonRowTextScaleGrowth = 15;

    /// <param name="hasDialogButtons">False for a dialog that has its buttons in its body. The template then shows no row of buttons.</param>
    public static double ChromeAllowance(double textScaleFactor, bool hasDialogButtons = true)
    {
        var growth = Math.Max(1, textScaleFactor) - 1;
        var buttons = hasDialogButtons ? 0 : ButtonRowHeight + growth * ButtonRowTextScaleGrowth;
        return ChromeHeight + growth * ChromeTextScaleGrowth - buttons;
    }

    /// <summary>The height of a one-line dialog title at 100% text. A title grows with the text.</summary>
    public const double FormTitleHeight = 36;

    /// <summary>The least a form body keeps, so that a field and its message always have room, however small the window.</summary>
    public const double MinFormBodyHeight = 160;

    /// <summary>
    /// The tallest body that a form dialog with a title may have in a window of this height. The whole dialog stays inside
    /// the window, so the buttons and the reason that Review is off stay in view, and the fields scroll inside the body.
    /// </summary>
    /// <param name="cap">The height that the form takes in a window with room to spare.</param>
    public static double FormBodyMax(double rootHeight, double textScaleFactor, double cap)
    {
        var scale = Math.Max(1, textScaleFactor);
        var room = rootHeight - WindowMargin - ChromeAllowance(scale) - FormTitleHeight * scale;
        return Math.Min(cap, Math.Max(MinFormBodyHeight, room));
    }

    public static (double Min, double Max) Bounds(
        double rootHeight, double textScaleFactor, double chromeExtra = 0, bool hasDialogButtons = true)
    {
        var max = Math.Min(
            MaxBodyHeight,
            Math.Max(0, rootHeight - WindowMargin - ChromeAllowance(textScaleFactor, hasDialogButtons) - Extra(chromeExtra)));
        return (Math.Min(MinBodyHeight, max), max);
    }

    /// <summary>What a data row is taken to need until the first one has been laid out.</summary>
    public const double UnmeasuredRowHeight = 120;

    /// <summary>
    /// How high the scrolled content of a dialog with a table may be. It is what the body leaves above its buttons, or more
    /// when the text above the table would leave less than one whole row. The content then scrolls, and the row stays whole.
    /// </summary>
    /// <param name="bodyMax">The height limit of the body, or infinity before the dialog opened.</param>
    /// <param name="below">What the body shows under the scrolled content, with the space between them.</param>
    /// <param name="aroundRow">What stands above and under the table in the scrolled content: the status, the heading, Details and the spaces.</param>
    /// <param name="row">The height of one whole row, or 0 while the table is empty.</param>
    public static double ContentWithRowRoom(double bodyMax, double below, double aroundRow, double row)
    {
        var room = Math.Min(MaxBodyHeight, double.IsNaN(bodyMax) ? MaxBodyHeight : bodyMax) - Extra(below);
        // Half a pixel of rounding must not cut the line under the row.
        var needed = row > 0 ? Math.Ceiling(Extra(aroundRow) + Extra(row)) + 1 : Extra(aroundRow);
        return Math.Max(Math.Max(0, room), needed);
    }

    // A height that is not a number, or is negative, takes nothing from the body.
    private static double Extra(double chromeExtra) => double.IsFinite(chromeExtra) ? Math.Max(0, chromeExtra) : 0;

    public static (double Min, double Max) Clamp(
        double allowance,
        double rootHeight,
        double textScaleFactor,
        bool hasDialogButtons = true)
    {
        var (min, max) = Bounds(rootHeight, textScaleFactor, hasDialogButtons: hasDialogButtons);
        max = Math.Min(max, Math.Max(0, allowance));
        return (Math.Min(min, max), max);
    }

    /// <summary>
    /// The body of a dialog that has a bound of its own, inside a window and inside the template of a content dialog. It is never
    /// taller than the window leaves room for, than its own bound, or than what the template leaves after its title and buttons.
    /// A dialog that keeps its height while a list changes gets that height as its least too, so it does not jump.
    /// </summary>
    /// <param name="chromeExtra">
    /// How much higher the row of buttons is than the one line that the allowance counts. Two buttons can wrap their text, and
    /// the row is as high as its highest button, so the body gives up what the row takes beyond one line.
    /// </param>
    public static (double Min, double Max) Fit(
        double rootHeight, double textScaleFactor, double allowance, double templateMaxHeight, bool keepsHeight,
        double chromeExtra = 0)
    {
        var (_, bounds) = Bounds(rootHeight, textScaleFactor, chromeExtra);
        var max = Math.Max(0, Math.Min(
            Math.Min(bounds, allowance), templateMaxHeight - ChromeAllowance(textScaleFactor) - Extra(chromeExtra)));
        return (keepsHeight ? max : 0, max);
    }

    /// <summary>
    /// Where the Pull image dialog shows the one short note about the chosen image. The line above the buttons never scrolls, so what
    /// it holds takes room from the list. The note stays in the line while the list keeps at least one whole row (a tag row is about
    /// 113 DIP at 200% text). When it would not, the note moves to the top of the scrolling area: the reference and both
    /// buttons stay where they are.
    /// </summary>
    /// <remarks>
    /// The note is laid out in two places that are a few DIP different in width, and it is measured in the place where it is, so it
    /// can take one line more or less in the other. The note therefore goes back to the line only when the list would keep one whole
    /// row and room for the note once more. That is more than the difference can be (a line fewer than the note has), so a note that
    /// has moved never moves back at once, and the dialog does not jump between the two.
    /// </remarks>
    /// <param name="current">Where the note is now.</param>
    /// <param name="viewport">The height of the scrolling area now, with the note where <paramref name="current"/> says.</param>
    /// <param name="noticeSpace">What the note takes in the line, its height and the gap above it, or 0 while it has no height.</param>
    /// <param name="wholeRow">The height of one whole row of the list in view, or 0 while the dialog shows no list. The note then stays where it is.</param>
    public static NoticePlace PlaceNotice(NoticePlace current, double viewport, double noticeSpace, double wholeRow)
    {
        if (!double.IsFinite(viewport) || !double.IsFinite(noticeSpace) || !double.IsFinite(wholeRow))
            return current;
        // With no list to keep room for, or a note that has no height yet (it is not shown, or not laid out), the note stays where it
        // is. A list that empties for a moment, for example under a filter that matches nothing, must not move it into the line, and
        // the next key must not have to move it back.
        if (wholeRow <= 0 || noticeSpace <= 0)
            return current;
        if (current == NoticePlace.LineAboveTheButtons)
            return viewport >= wholeRow ? NoticePlace.LineAboveTheButtons : NoticePlace.TopOfTheList;
        return viewport - noticeSpace >= wholeRow + noticeSpace ? NoticePlace.LineAboveTheButtons : NoticePlace.TopOfTheList;
    }
}

/// <summary>Where the Pull image dialog shows the one short note about the chosen image. See <see cref="DialogBodyLayout.PlaceNotice"/>.</summary>
public enum NoticePlace
{
    /// <summary>In the line above the buttons, under the reference.</summary>
    LineAboveTheButtons,

    /// <summary>At the top of the scrolling area, so the line holds only the reference.</summary>
    TopOfTheList
}

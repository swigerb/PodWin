namespace PodWin.Presentation;

/// <summary>What an open result needs in the scroll viewer of the controls, in DIP.</summary>
/// <param name="WithButtons">From the top of the button row that made the result to the bottom of the result.</param>
/// <param name="Alone">The height of the result.</param>
public readonly record struct ResultSpace(double WithButtons, double Alone);

/// <summary>How much of an open result the page can show next to its list. See <see cref="ImagesVerticalBudget"/>.</summary>
public enum ResultFit
{
    /// <summary>The button row and the whole result.</summary>
    ButtonsAndResult,

    /// <summary>The whole result with its own action, with the buttons above the view.</summary>
    ResultOnly,

    /// <summary>The page is too short. The result's text starts at the top, and the rest is reached by scrolling.</summary>
    ResultCutOff
}

/// <summary>
/// The vertical room of the Images page, shared by its controls (the buttons, the filters and an open result) and its
/// list. The controls' scroll viewer is capped, so that the list always keeps room.
/// </summary>
/// <remarks>
/// <para>
/// <b>What the page shows of an open result.</b> A result is the next step, so the page shows it as its room allows. This
/// is the one place that says how (decided for 2.0.0, measured at 200% text; the tests and the smoke harness refer to it).
/// </para>
/// <list type="bullet">
/// <item>At the default window (1200 x 800, a page 465 DIP high) the button row that made the result and the whole result
/// are in view together. In English that holds for every pull and load result at every text size. The button row is the
/// first line of the toolbar that holds the Pull image or Load archive button. That is the last line, unless long labels
/// wrap the toolbar so that the Pull image button is higher up.</item>
/// <item>At the smallest supported window (900 x 640, a page 312 DIP high) the whole result with its own action (Refresh
/// inventory) wins. The buttons above it may be scrolled out of view, but they stay reachable with the keyboard and by
/// scrolling. No result fits there with its buttons.</item>
/// <item>The list keeps one whole stacked row in both cases whenever the result leaves the room for it. A result taller
/// than the page minus one row (212 DIP at the smallest window) still wins over the list's second half: the list keeps
/// half a row at the least, its name line with the actions. A result taller than the page minus that half row is cut off:
/// its text starts at the top of the view and the rest is reached by scrolling.</item>
/// </list>
/// <para><see cref="ResultFit"/> names the three outcomes, and <see cref="Fit"/> says which one applies.</para>
/// </remarks>
public static class ImagesVerticalBudget
{
    public const double ShareOfHost = 0.6;
    public const double HeaderHeight = 40;
    public const double RowHeight = 56;
    public const double StackedRowHeight = 60;
    public const double RowSpacing = 20;
    public const double MinimumControlsHeight = 48;

    /// <summary>The gap between the controls and the list, which is the page's row spacing.</summary>
    public const double RowGap = 12;

    // A stacked row at 200% text is 87 DIP high (wave1e-t200, image-row-actions-double-click.png). Its padding and the
    // gap between its two lines stay the same, and its text and buttons grow with the text size.
    public const double StackedRowBaseHeight = 40;
    public const double StackedRowTextHeight = 24;

    /// <summary>How much of one row the list always keeps: the name line with its actions.</summary>
    public const double ListFloorShare = 0.5;

    public static double ControlCap(double hostHeight, double textScaleFactor, bool rowsStacked = false)
    {
        return TryControlCap(hostHeight, textScaleFactor, rowsStacked, out var cap) ? cap : 0;
    }

    public static bool TryControlCap(double hostHeight, double textScaleFactor, bool rowsStacked, out double cap)
    {
        if (!double.IsFinite(hostHeight) || hostHeight <= 0)
        {
            cap = 0;
            return false;
        }

        var scale = NormalizeScale(textScaleFactor);
        // Stacked rows are taller, but they have no column header above them.
        var listRoom = ((rowsStacked ? StackedRowHeight : HeaderHeight + RowHeight) + RowSpacing) * scale;
        // On a short page both parts scroll in what is left. Neither may collapse, or its actions can't be reached.
        var floor = Math.Min(MinimumControlsHeight * scale, hostHeight / 2);
        cap = Math.Max(floor, Math.Min(hostHeight * ShareOfHost, hostHeight - listRoom));
        return true;
    }

    /// <summary>
    /// The cap while a result is open, by the rule on <see cref="ImagesVerticalBudget"/>: the button row and the whole
    /// result where the list can still keep one whole row, and otherwise the whole result alone, with the list kept at half
    /// a row at the least. The cap never drops below the usual split.
    /// </summary>
    /// <param name="result">What the open result needs, or null when no result is open or measured.</param>
    public static bool TryControlCap(
        double hostHeight, double textScaleFactor, bool rowsStacked, ResultSpace? result, out double cap)
    {
        if (!TryControlCap(hostHeight, textScaleFactor, rowsStacked, out var usual))
        {
            cap = 0;
            return false;
        }

        cap = usual;
        if (result is not { } space || !IsMeasured(space))
            return true;

        var scale = NormalizeScale(textScaleFactor);
        var wanted = space.WithButtons <= hostHeight - ListRoom(scale, rowsStacked)
            ? space.WithButtons
            : Math.Min(space.Alone, hostHeight - ListRoomAtFloor(scale, rowsStacked));
        cap = Math.Max(usual, wanted);
        return true;
    }

    /// <summary>What the page can show of an open result at this size.</summary>
    public static ResultFit Fit(double hostHeight, double textScaleFactor, bool rowsStacked, ResultSpace result)
    {
        var scale = NormalizeScale(textScaleFactor);
        if (result.WithButtons <= hostHeight - ListRoom(scale, rowsStacked))
            return ResultFit.ButtonsAndResult;
        return result.Alone <= hostHeight - ListRoomAtFloor(scale, rowsStacked)
            ? ResultFit.ResultOnly
            : ResultFit.ResultCutOff;
    }

    /// <summary>One whole row of the list and the gap above it.</summary>
    public static double ListRoom(double textScaleFactor, bool rowsStacked) =>
        RowGap + OneRow(NormalizeScale(textScaleFactor), rowsStacked);

    /// <summary>Half a row of the list and the gap above it. The list never keeps less while a result is open.</summary>
    public static double ListRoomAtFloor(double textScaleFactor, bool rowsStacked) =>
        RowGap + ListFloorShare * OneRow(NormalizeScale(textScaleFactor), rowsStacked);

    private static double OneRow(double scale, bool rowsStacked) => rowsStacked
        ? StackedRowBaseHeight + StackedRowTextHeight * scale
        : (HeaderHeight + RowHeight) * scale;

    private static bool IsMeasured(ResultSpace space) =>
        double.IsFinite(space.WithButtons) && double.IsFinite(space.Alone) && space.Alone > 0 &&
        space.WithButtons >= space.Alone;

    /// <summary>
    /// Whether what an open result needs is not what the page last measured, so that the page has to give the controls
    /// another cap. A result that opens while the page around it still settles is measured in a layout that is not final,
    /// and the toolbar above it can grow after that without the result changing size at all.
    /// </summary>
    /// <param name="measured">What the page was last told, or null when it was told nothing or the result was not laid out.</param>
    /// <param name="now">What the result needs now, or null when it is not laid out.</param>
    public static bool SpaceChanged(ResultSpace? measured, ResultSpace? now)
    {
        if (measured is not { } before || now is not { } after)
            return measured.HasValue != now.HasValue;
        return Math.Abs(before.WithButtons - after.WithButtons) >= spaceTolerance ||
            Math.Abs(before.Alone - after.Alone) >= spaceTolerance;
    }

    private const double spaceTolerance = 0.5;

    public static bool ShouldRecomputeForScaleChange(
        double appliedTextScaleFactor,
        double newTextScaleFactor)
    {
        if (double.IsNaN(appliedTextScaleFactor))
            return true;

        var applied = NormalizeScale(appliedTextScaleFactor);
        var next = NormalizeScale(newTextScaleFactor);
        return Math.Abs(applied - next) > 0.0001;
    }

    private static double NormalizeScale(double textScaleFactor)
    {
        if (!double.IsFinite(textScaleFactor))
            return 1;
        return Math.Max(1, textScaleFactor);
    }
}

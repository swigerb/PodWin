using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ContainersHeightBudgetCalculatorTests
{
    private const double pageSpacing = 12;
    private const double contentSpacing = 12;
    private const double selectionBar = 38;
    private const double selectionStackSpacing = 8;
    private const double selectionHeading = 24;
    private const double selectionChrome = 34;

    [Fact]
    public void MinimumNarrowWindowPreservesARealizedRowAndInspectorFloor()
    {
        var budget = Calculate(viewport: 374, controls: 158.5, status: 28, scale: 2,
            header: 40, realizedRow: 92, rowMin: 72, wide: false, actualContent: 374);

        var listViewport = budget.ContentHeight - 158.5 - 28 - (2 * pageSpacing) -
            contentSpacing - selectionChrome - budget.SelectionViewportMaxHeight;

        Assert.True(listViewport >= 40 + 92, $"List viewport was {listViewport:F1}");
        Assert.True(budget.SelectionViewportMaxHeight >=
            selectionBar + selectionStackSpacing + 96,
            $"Selection viewport was {budget.SelectionViewportMaxHeight:F1}");
        Assert.True(budget.NeedsPageScroll);
    }

    [Fact]
    public void ToolbarIsNeverSacrificed()
    {
        var budget = Calculate(viewport: 374, controls: 158.5, status: 120, scale: 2,
            header: 40, realizedRow: 92, rowMin: 72, wide: false, actualContent: 374);
        var listFloor = 40 + 92;
        var selectionFloor = selectionChrome + selectionBar + 96 +
            selectionStackSpacing;

        Assert.True(budget.ContentHeight >= 158.5 + 120 + (2 * pageSpacing) +
            listFloor + contentSpacing + selectionFloor,
            $"Content height {budget.ContentHeight:F1} did not preserve all floors.");
    }

    [Fact]
    public void StaleSnapshotStatusDoesNotReduceControlsOrRowFloor()
    {
        var budget = Calculate(viewport: 496, controls: 158.5, status: 120, scale: 1,
            header: 40, realizedRow: 92, rowMin: 72, wide: false, actualContent: 496);
        var listViewport = budget.ContentHeight - 158.5 - 120 - (2 * pageSpacing) -
            contentSpacing - selectionChrome - budget.SelectionViewportMaxHeight;

        Assert.True(listViewport >= 40 + 92,
            $"List viewport was {listViewport:F1}; controls or row floor was reduced.");
        Assert.True(budget.ContentHeight >= 158.5);
    }

    [Fact]
    public void LargeWideWindowUsesFullContentAndCapsSelectionToRealRoom()
    {
        var budget = Calculate(viewport: 1000, controls: 158.5, status: 28, scale: 1,
            header: 40, realizedRow: 92, rowMin: 72, wide: true, actualContent: 1000);
        var realRoom = 1000 - selectionChrome;

        Assert.Equal(1000, budget.ContentHeight);
        Assert.False(budget.NeedsPageScroll);
        Assert.True(budget.SelectionViewportMaxHeight <= realRoom);
        Assert.True(budget.SelectionViewportMaxHeight >= selectionBar + 20);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(-1)]
    public void EveryDoubleInputProducesFiniteNonNegativeOutput(double badValue)
    {
        foreach (var inputIndex in Enumerable.Range(0, 14))
        {
            var inputs = new[]
            {
                374d, 158.5d, 28d, pageSpacing, 40d, 92d, 72d, 2d,
                contentSpacing, 374d, selectionBar, selectionStackSpacing,
                selectionHeading, selectionChrome
            };
            inputs[inputIndex] = badValue;
            var budget = ContainersHeightBudgetCalculator.Calculate(
                inputs[0], inputs[1], inputs[2], inputs[3], inputs[4], inputs[5],
                inputs[6], inputs[7], inputs[8], inputs[9], inputs[10], inputs[11],
                inputs[12], inputs[13], true, true, true, false);

            AssertFiniteAndNonNegative(budget.ContentHeight);
            AssertFiniteAndNonNegative(budget.ListFloor);
            AssertFiniteAndNonNegative(budget.SelectionViewportMaxHeight);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(double.NaN)]
    public void MissingRealizedRowUsesTextScaledMinimumFloor(double realizedRow)
    {
        var budget = Calculate(viewport: 374, controls: 158.5, status: 28, scale: 2,
            header: 40, realizedRow: realizedRow, rowMin: 72, wide: false, actualContent: 374);

        Assert.True(budget.ListFloor >= 40 + (72 * 2));
    }

    [Fact]
    public void HiddenListUsesDocumentedEmptyFloor()
    {
        var budget = Calculate(viewport: 374, controls: 158.5, status: 28, scale: 1,
            header: 40, realizedRow: 92, rowMin: 72, wide: false, actualContent: 374,
            listVisible: false);

        Assert.Equal(ResponsiveToolbar.MinEmptyStateHeight, budget.ListFloor);
    }

    [Fact]
    public void NoSelectionUsesNoSelectionFloor()
    {
        var budget = Calculate(viewport: 374, controls: 158.5, status: 28, scale: 1,
            header: 40, realizedRow: 92, rowMin: 72, wide: false, actualContent: 374,
            hasSelection: false);

        Assert.Equal(0, budget.SelectionViewportMaxHeight);
    }

    private static ContainersHeightBudget Calculate(
        double viewport, double controls, double status, double scale,
        double header, double realizedRow, double rowMin, bool wide,
        double actualContent, bool listVisible = true, bool hasSelection = true)
        => ContainersHeightBudgetCalculator.Calculate(
            viewport, controls, status, pageSpacing, header, realizedRow, rowMin,
            scale, contentSpacing, actualContent, selectionBar, selectionStackSpacing,
            selectionHeading, selectionChrome, listVisible, hasSelection,
            hasSelection, wide);

    private static void AssertFiniteAndNonNegative(double value)
    {
        Assert.True(double.IsFinite(value));
        Assert.True(value >= 0);
    }
}

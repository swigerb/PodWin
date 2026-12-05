using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ImagesFocusRestorationTests
{
    [Fact]
    public void ExistingRowPrefersItsActionsControl()
    {
        var row = CreateRow("a", "alpha", rowKey: "stable");

        var target = ImagesFocusRestoration.SelectTarget(
            row, [row],
            _ => "actions",
            _ => "row",
            "fallback");

        Assert.Equal("actions", target);
    }

    [Fact]
    public void RefreshedRowIsResolvedByStableAutomationKey()
    {
        var original = CreateRow("a", "alpha", rowKey: "stable");
        var replacement = CreateRow("a", "alpha-renamed", rowKey: "stable");

        var target = ImagesFocusRestoration.SelectTarget(
            original, [replacement],
            candidate => ReferenceEquals(candidate, replacement) ? "replacement-actions" : null,
            _ => "replacement-row",
            "fallback");

        Assert.Equal("replacement-actions", target);
    }

    [Fact]
    public void RefreshedRowFallsBackToIdentityWhenItsKeyChanged()
    {
        var original = CreateRow("a", "alpha", rowKey: "old");
        var replacement = CreateRow("a", "alpha", rowKey: "new");

        var target = ImagesFocusRestoration.SelectTarget(
            original, [replacement],
            _ => "replacement-actions",
            _ => "replacement-row",
            "fallback");

        Assert.Equal("replacement-actions", target);
    }

    [Fact]
    public void MissingActionsControlUsesTheReplacementRow()
    {
        var original = CreateRow("a", "alpha", rowKey: "stable");
        var replacement = CreateRow("a", "alpha", rowKey: "stable");

        var target = ImagesFocusRestoration.SelectTarget(
            original, [replacement],
            _ => null,
            candidate => ReferenceEquals(candidate, replacement) ? "replacement-row" : null,
            "fallback");

        Assert.Equal("replacement-row", target);
    }

    [Fact]
    public void MissingReplacementUsesTheKnownFocusableFallback()
    {
        var original = CreateRow("a", "alpha", rowKey: "stable");

        var target = ImagesFocusRestoration.SelectTarget(
            original, [],
            _ => "actions",
            _ => "row",
            "search");

        Assert.Equal("search", target);
    }

    [Fact]
    public void UnrealizedReplacementUsesTheKnownFocusableFallback()
    {
        var original = CreateRow("a", "alpha", rowKey: "stable");
        var replacement = CreateRow("a", "alpha", rowKey: "stable");

        var target = ImagesFocusRestoration.SelectTarget(
            original, [replacement],
            _ => null,
            _ => null,
            "search");

        Assert.Equal("search", target);
    }

    private static ImageListItem CreateRow(string idTail, string repository, string? rowKey = null)
    {
        var id = "sha256:" + idTail + new string('0', 63);
        return new ImageListItem(
            new ImageSummary(id, repository, "latest", "1 MB"),
            0,
            "created",
            "unused",
            RowKey: rowKey ?? "",
            UsageHelp: "");
    }
}

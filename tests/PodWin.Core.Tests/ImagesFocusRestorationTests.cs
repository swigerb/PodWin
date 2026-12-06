using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ImagesFocusRestorationTests
{
    [Fact]
    public void ExistingRowPrefersItsActionsControl()
    {
        var row = CreateRow("a", "alpha", rowKey: "stable");
        var equalKey = CreateRow("b", "beta", rowKey: "stable");

        var target = ImagesFocusRestoration.SelectTarget(
            row, [equalKey, row],
            candidate => ReferenceEquals(candidate, row) ? "actions" : "wrong-actions",
            _ => "row",
            "fallback");

        Assert.Equal("actions", target);
    }

    [Fact]
    public void RefreshedRowIsResolvedByStableAutomationKey()
    {
        var original = CreateRow("a", "alpha", rowKey: "stable");
        var sameIdentity = CreateRow("a", "alpha", rowKey: "other");
        var replacement = CreateRow("b", "alpha-renamed", rowKey: "stable");
        var decoy = CreateRow("c", "decoy", rowKey: "decoy");

        var target = ImagesFocusRestoration.SelectTarget(
            original, [decoy, sameIdentity, replacement],
            candidate => ReferenceEquals(candidate, replacement) ? "replacement-actions" : null,
            _ => "replacement-row",
            "fallback");

        Assert.Equal("replacement-actions", target);
    }

    [Fact]
    public void RefreshedRowFallsBackToIdentityWhenItsKeyChanged()
    {
        var original = CreateRow("a", "alpha", tag: "latest", rowKey: "old");
        var sameIdAndRepository = CreateRow("a", "alpha", tag: "other", rowKey: "other");
        var replacement = CreateRow("a", "alpha", tag: "latest", rowKey: "new");
        var decoy = CreateRow("b", "beta", rowKey: "decoy");

        var target = ImagesFocusRestoration.SelectTarget(
            original, [decoy, sameIdAndRepository, replacement],
            candidate => ReferenceEquals(candidate, replacement) ? "replacement-actions" : null,
            _ => "replacement-row",
            "fallback");

        Assert.Equal("replacement-actions", target);
    }

    [Fact]
    public void RefreshedRowIdentityFallbackUsesRepository()
    {
        var original = CreateRow("a", "alpha", tag: "latest", rowKey: "old");
        var differentRepository = CreateRow("a", "beta", tag: "latest", rowKey: "other");
        var replacement = CreateRow("a", "alpha", tag: "latest", rowKey: "new");

        var target = ImagesFocusRestoration.SelectTarget(
            original, [differentRepository, replacement],
            candidate => ReferenceEquals(candidate, replacement) ? "replacement-actions" : null,
            _ => "replacement-row",
            "fallback");

        Assert.Equal("replacement-actions", target);
    }

    [Fact]
    public void MissingActionsControlUsesTheReplacementRow()
    {
        var original = CreateRow("a", "alpha", rowKey: "stable");
        var decoy = CreateRow("b", "beta", rowKey: "decoy");
        var replacement = CreateRow("a", "alpha", rowKey: "stable");

        var target = ImagesFocusRestoration.SelectTarget(
            original, [decoy, replacement],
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

    private static ImageListItem CreateRow(
        string idTail,
        string repository,
        string tag = "latest",
        string? rowKey = null)
    {
        var id = "sha256:" + idTail + new string('0', 63);
        return new ImageListItem(
            new ImageSummary(id, repository, tag, "1 MB"),
            0,
            "created",
            "unused",
            RowKey: rowKey ?? "",
            UsageHelp: "");
    }
}

using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PodWin.Core.Tests;

// The -RetainedStorage journey walks the retained section with Tab and names every stop. The order that a keyboard user gets is the
// order of the markup, and a control that moves, appears or is turned off changes it. The first hosted run of the journey failed
// because it still expected the order from before the check boxes and Select all were there.
public sealed class RetainedStorageTabOrderTests
{
    private const string automationId = "AutomationProperties.AutomationId";

    // The controls of the retained section that can take the keyboard, in the order of the page. A card of the list is one pass
    // through the template, so its controls come after the toolbar and in the order of the card.
    private static List<string> PageOrder()
    {
        XNamespace ui = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        var page = XDocument.Parse(SourceTree.Read(@"src\PodWin.App\AgentSandboxesPage.xaml"));
        var heading = page.Descendants(ui + "TextBlock")
            .Single(element => (string?)element.Attribute(automationId) == "AgentSandboxesRetainedHeading");
        var section = heading.Ancestors(ui + "StackPanel").First();
        return [.. section.DescendantsAndSelf()
            .Where(element => element.Name == ui + "Button" || element.Name == ui + "CheckBox")
            .Select(element => (string?)element.Attribute(automationId) ?? "")
            .Select(id => id switch
            {
                _ when id.Contains("SelectAutomationId", StringComparison.Ordinal) => "Select",
                _ when id.Contains("RemoveAutomationId", StringComparison.Ordinal) => "Remove",
                _ when id.Contains("CancelAutomationId", StringComparison.Ordinal) => "Cancel",
                _ when id.Contains("CopyPathAutomationId", StringComparison.Ordinal) => "CopyPath",
                _ => id
            })];
    }

    [Fact]
    public void TheRetainedSectionHasTheStopsAndTheOrderThatTheJourneyWalks()
    {
        // The toolbar comes first, then each card: its check box, Remove, the Cancel of a removal that runs, and Copy path.
        Assert.Equal(
        [
            "AgentSandboxesRetainedRefresh", "AgentSandboxesRetainedSelectAll", "AgentSandboxesRetainedClearSelection",
            "AgentSandboxesRetainedRemoveSelected", "AgentSandboxesRetainedBatchCancel",
            "Select", "Remove", "Cancel", "CopyPath"
        ], PageOrder());
    }

    [Fact]
    public void TheJourneyNamesOnlyTheStopsThatAreOnAndInThePageOrder()
    {
        var harness = HarnessSource.ReadOutput().ReplaceLineEndings("\n");
        var start = harness.IndexOf("$tabStops = @(", StringComparison.Ordinal);
        var end = harness.IndexOf("foreach ($stop in $tabStops)", start, StringComparison.Ordinal);
        Assert.True(start > 0 && end > start, "the list of Tab stops of the retained journey");
        var stops = harness[start..end];

        var named = Regex.Matches(stops, @"AgentSandboxesRetained\w+|RetainedSandbox(?:Select|Remove|CopyPath|Cancel)_")
            .Select(match => match.Value switch
            {
                "RetainedSandboxSelect_" => "Select",
                "RetainedSandboxRemove_" => "Remove",
                "RetainedSandboxCopyPath_" => "CopyPath",
                "RetainedSandboxCancel_" => "Cancel",
                var other => other
            })
            .ToList();

        // Select all is on in this state. Clear selection and Remove selected are off while nothing is selected, and the Cancel of
        // a removal is off while none runs. A control that is off is no stop. The cards D and E offer no check box and no Remove.
        Assert.Equal(["AgentSandboxesRetainedSelectAll", "Select", "Remove", "CopyPath", "CopyPath"], named);
        var page = PageOrder();
        var positions = named.Take(4).Select(stop => page.IndexOf(stop)).ToList();
        Assert.DoesNotContain(-1, positions);
        Assert.Equal(positions.Order().ToList(), positions);
    }
}

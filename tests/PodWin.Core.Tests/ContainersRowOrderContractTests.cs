using System.Xml.Linq;

namespace PodWin.Core.Tests;

public sealed class ContainersRowOrderContractTests
{
    [Fact]
    public void ContainersRowOrderContractRemainsInBaselineKeyboardAndAutomationOrder()
    {
        var baseline = LoadContainersPage();
        Assert.Empty(CheckContract(baseline));

        AssertMutationFails(
            baseline,
            "reordered row columns",
            mutation: document =>
            {
                var row = FindRow(document);
                var name = DirectChild(row, "0");
                var state = DirectChild(row, "1");
                state.Remove();
                name.AddBeforeSelf(state);
            });

        AssertMutationFails(
            baseline,
            "changed tab indices",
            mutation: document =>
            {
                var row = FindRow(document);
                var details = row.Descendants().Single(element =>
                    (string?)element.Attribute("AutomationProperties.AutomationId") ==
                    "{x:Bind local:ContainerRowText.DetailsId(Id)}");
                var actions = row.Descendants().Single(element =>
                    (string?)element.Attribute("AutomationProperties.AutomationId") ==
                    "{x:Bind local:ContainerRowText.ActionsId(Id)}");
                details.SetAttributeValue("TabIndex", "2");
                actions.SetAttributeValue("TabIndex", "1");
            });

        AssertMutationFails(
            baseline,
            "changed tab focus navigation",
            mutation: document =>
            {
                var inventory = document.Descendants()
                    .Single(element => (string?)element.Attribute("AutomationProperties.AutomationId") ==
                                       "ContainerInventory");
                inventory.SetAttributeValue("TabFocusNavigation", "Once");
            });

        AssertMutationFails(
            baseline,
            "removed details automation id",
            mutation: document =>
            {
                var row = FindRow(document);
                row.Descendants().Single(element =>
                        (string?)element.Attribute("AutomationProperties.AutomationId") ==
                        "{x:Bind local:ContainerRowText.DetailsId(Id)}")
                    .Attribute("AutomationProperties.AutomationId")!
                    .Remove();
            });

        AssertMutationFails(
            baseline,
            "removed flyout automation id",
            mutation: document =>
            {
                var row = FindRow(document);
                row.Descendants().Single(element =>
                        (string?)element.Attribute("AutomationProperties.AutomationId") ==
                        "{x:Bind local:ContainerRowText.CopyIdActionId(Id)}")
                    .Attribute("AutomationProperties.AutomationId")!
                    .Remove();
            });
    }

    private static XDocument LoadContainersPage() =>
        XDocument.Parse(SourceTree.Read(@"src\PodWin.App\ContainersPage.xaml"));

    private static void AssertMutationFails(
        XDocument baseline,
        string mutationName,
        Action<XDocument> mutation)
    {
        var copy = XDocument.Parse(baseline.ToString(SaveOptions.DisableFormatting));
        mutation(copy);

        var diagnostics = CheckContract(copy);
        Assert.True(
            diagnostics.Count > 0,
            $"Mutation '{mutationName}' did not fail the Containers row order contract.");
    }

    private static List<string> CheckContract(XDocument document)
    {
        var errors = new List<string>();

        void Require(bool condition, string diagnostic)
        {
            if (!condition)
                errors.Add(diagnostic);
        }

        var inventory = document.Descendants()
            .SingleOrDefault(element => (string?)element.Attribute("AutomationProperties.AutomationId") ==
                                         "ContainerInventory");
        Require(inventory is not null, "Containers: missing ContainerList");
        if (inventory is null)
            return errors;

        Require((string?)inventory.Attribute("SelectionMode") == "Multiple",
            "ContainerList: selection mode");
        Require(inventory.Attribute("TabIndex") is null &&
                inventory.Attribute("TabNavigation") is null &&
                inventory.Attribute("TabFocusNavigation") is null,
            "ContainerList: no explicit tab navigation override");

        var itemTemplate = inventory.Descendants()
            .SingleOrDefault(element => element.Name.LocalName == "ItemsStackPanel");
        Require(itemTemplate is not null,
            "ContainerList: row order panel is ItemsStackPanel");

        var row = FindRow(document);
        Require(row is not null, "Containers: missing row template");
        if (row is null)
            return errors;

        Require(row.Descendants().Attributes().All(attribute =>
                    attribute.Name.LocalName is not ("TabIndex" or "TabNavigation" or "TabFocusNavigation")),
            "Container row: no explicit tab-index or navigation override");

        var columnChildren = row.Elements()
            .Select(element => (GridColumn: (string?)element.Attribute("Grid.Column"),
                                Element: element))
            .Where(entry => entry.GridColumn is not null)
            .Select(entry => entry.Element)
            .ToArray();

        Require(columnChildren.Length == 4,
            "Container row: four primary column elements");
        if (columnChildren.Length == 4)
        {
            Require(columnChildren.Select(element => (string?)element.Attribute("Grid.Column"))
                    .SequenceEqual(["0", "1", "2", "3"]),
                "Container row: primary column order is Name, State, Ports, Actions");

            Require((string?)columnChildren[0].Attribute("AutomationProperties.AutomationId") ==
                    "{x:Bind local:ContainerRowText.NameCellId(Id)}",
                "Container row: Name cell AutomationId");
            Require((string?)columnChildren[1].Attribute("AutomationProperties.AutomationId") ==
                    "{x:Bind local:ContainerRowText.StateCellId(Id)}",
                "Container row: State cell AutomationId");
            Require((string?)columnChildren[2].Attribute("AutomationProperties.AutomationId") ==
                    "{x:Bind local:ContainerRowText.PortsCellId(Id)}",
                "Container row: Ports cell AutomationId");
            Require((string?)columnChildren[3].Attribute("AutomationProperties.AutomationId") ==
                    "{x:Bind local:ContainerRowText.ActionsCellId(Id)}",
                "Container row: Actions cell AutomationId");

            Require((string?)columnChildren[0].Attribute("AutomationProperties.Name") ==
                    "{x:Bind local:ContainerRowText.Display(Name)}",
                "Container row: Name cell accessible name");
            Require((string?)columnChildren[1].Attribute("AutomationProperties.Name") ==
                    "{x:Bind local:ContainerRowText.StateLabel(State)}",
                "Container row: State cell accessible name");
            Require((string?)columnChildren[3].Attribute("AutomationProperties.Name") ==
                    "{x:Bind local:ContainerRowText.ActionName(Name, Id)}",
                "Container row: Actions cell accessible name");
        }

        var actionControls = columnChildren.Length == 4
            ? columnChildren[3].Elements()
                .Where(element => element.Name.LocalName == "Button")
                .ToArray()
            : [];

        Require(actionControls.Length == 2,
            "Container row: Details then Actions interactive control order");
        if (actionControls.Length == 2)
        {
            Require(actionControls
                    .Select(element => (string?)element.Attribute("AutomationProperties.AutomationId"))
                    .SequenceEqual([
                        "{x:Bind local:ContainerRowText.DetailsId(Id)}",
                        "{x:Bind local:ContainerRowText.ActionsId(Id)}"]),
                "Container row: Details/Actions AutomationId order");
            Require(actionControls
                    .Select(element => (string?)element.Attribute("AutomationProperties.Name"))
                    .SequenceEqual([
                        "{x:Bind local:ContainerRowText.DetailsName(Name, Id)}",
                        "{x:Bind local:ContainerRowText.ActionName(Name, Id)}"]),
                "Container row: Details/Actions accessible name order");
            Require(actionControls.All(element =>
                    element.Attribute("TabIndex") is null &&
                    element.Attribute("TabNavigation") is null &&
                    element.Attribute("TabFocusNavigation") is null &&
                    (string?)element.Attribute("IsTabStop") != "False"),
                "Container row: Details/Actions remain keyboard reachable");
        }

        var flyoutItems = columnChildren.Length == 4
            ? columnChildren[3].Descendants()
                .Where(element => element.Name.LocalName == "MenuFlyoutItem")
                .ToArray()
            : [];

        var expectedFlyoutIds = new[]
        {
            "{x:Bind local:ContainerRowText.CopyIdActionId(Id)}",
            "{x:Bind local:ContainerRowText.LogsActionId(Id)}",
            "{x:Bind local:ContainerRowText.CopyFromActionId(Id)}",
            "{x:Bind local:ContainerRowText.CopyToActionId(Id)}",
            "{x:Bind local:ContainerRowText.ShellActionId(Id)}",
            "{x:Bind local:ContainerRowText.ShellReasonId(Id)}",
            "{x:Bind local:ContainerRowText.StartActionId(Id)}",
            "{x:Bind local:ContainerRowText.StopActionId(Id)}",
            "{x:Bind local:ContainerRowText.RestartActionId(Id)}",
            "{x:Bind local:ContainerRowText.DeleteActionId(Id)}",
            "{x:Bind local:ContainerRowText.ActionReasonId(Id)}"
        };

        Require(flyoutItems.Length == expectedFlyoutIds.Length,
            "Container row: complete flyout action inventory");
        if (flyoutItems.Length == expectedFlyoutIds.Length)
        {
            Require(flyoutItems
                    .Select(element => (string?)element.Attribute("AutomationProperties.AutomationId"))
                    .SequenceEqual(expectedFlyoutIds),
                "Container row: flyout AutomationId order");
            // The two reason items are hidden until a reason exists. Every action keeps its baseline order and stays reachable.
            var actionItems = flyoutItems.Where(element =>
                (string?)element.Attribute("AutomationProperties.AutomationId") is not
                    ("{x:Bind local:ContainerRowText.ShellReasonId(Id)}" or "{x:Bind local:ContainerRowText.ActionReasonId(Id)}"))
                .ToArray();
            Require(actionItems.Length == 9 && actionItems.All(element =>
                    element.Attribute("TabIndex") is null &&
                    element.Attribute("TabNavigation") is null &&
                    element.Attribute("TabFocusNavigation") is null &&
                    (string?)element.Attribute("IsEnabled") != "False" &&
                    (string?)element.Attribute("Visibility") != "Collapsed"),
                "Container row: flyout actions remain keyboard reachable in baseline order");
        }

        return errors;
    }

    private static XElement FindRow(XDocument document)
    {
        return document.Descendants()
            .Where(element => element.Name.LocalName == "Grid")
            .Single(element =>
            {
                var gridColumns = element.Elements()
                    .Select(child => (string?)child.Attribute("Grid.Column"))
                    .Where(value => value is not null)
                    .ToArray();
                return gridColumns.Length >= 4 &&
                       element.Descendants().Any(child =>
                           (string?)child.Attribute("AutomationProperties.AutomationId") ==
                           "{x:Bind local:ContainerRowText.NameCellId(Id)}");
            });
    }

    private static XElement DirectChild(XElement row, string gridColumn) =>
        row.Elements()
            .Single(element => (string?)element.Attribute("Grid.Column") == gridColumn);
}

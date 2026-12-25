using System.Xml.Linq;

namespace PodWin.Core.Tests;

public sealed class ContainersMultiSelectCheckboxContractTests
{
    private static readonly XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly XNamespace presentation =
        "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    [Fact]
    public void ContainerListHidesCheckboxAffordanceWithoutDisablingMultipleSelection()
    {
        var baseline = LoadContainersPage();
        var code = LoadContainersPageCode();

        Assert.Empty(CheckContract(baseline, code));

        AssertMutationFails(
            baseline,
            code,
            "removed ListView checkbox setting",
            document =>
                FindContainerList(document)
                    .Attribute("IsMultiSelectCheckBoxEnabled")!
                    .Remove());

        AssertMutationFails(
            baseline,
            code,
            "enabled ListView checkboxes",
            document =>
                FindContainerList(document)
                    .SetAttributeValue("IsMultiSelectCheckBoxEnabled", "True"));

        AssertMutationFails(
            baseline,
            code,
            "changed selection mode to Single",
            document =>
                FindContainerList(document)
                    .SetAttributeValue("SelectionMode", "Single"));

        AssertMutationFails(
            baseline,
            code,
            "changed selection mode to None",
            document =>
                FindContainerList(document)
                    .SetAttributeValue("SelectionMode", "None"));

        AssertMutationFails(
            baseline,
            code,
            "restored resource-only checkbox suppression",
            document =>
            {
                FindContainerList(document)
                    .Attribute("IsMultiSelectCheckBoxEnabled")!
                    .Remove();
                var resources = document.Descendants(presentation + "Page.Resources").Single();
                resources.Add(new XElement(
                    xaml + "Boolean",
                    new XAttribute(xaml + "Key", "ListViewItemSelectionCheckMarkVisualEnabled"),
                    "False"));
            });

        AssertMutationFails(
            baseline,
            code,
            "replaced the default item template",
            document =>
            {
                var list = FindContainerList(document);
                list.Attribute("ItemContainerStyle")!.Remove();
                list.AddFirst(new XElement(
                    presentation + "ListView.ItemContainerStyle",
                    new XElement(
                        presentation + "Style",
                        new XAttribute("TargetType", "ListViewItem"),
                        new XElement(
                            presentation + "Setter",
                            new XAttribute("Property", "Template"),
                            new XElement(
                                presentation + "Setter.Value",
                                new XElement(
                                    presentation + "ControlTemplate",
                                    new XAttribute("TargetType", "ListViewItem")))))));
            });

        // The list takes the shared table item style, so that style is what must keep the default template.
        AssertResourceMutationFails(
            baseline,
            code,
            "replaced the default item template of the shared table item style",
            resources =>
                Assert.Single(resources.Root!.Elements(presentation + "Style"), style =>
                    (string?)style.Attribute(xaml + "Key") == "PodWinTableItemStyle")
                    .Add(new XElement(
                        presentation + "Setter",
                        new XAttribute("Property", "Template"),
                        new XElement(
                            presentation + "Setter.Value",
                            new XElement(
                                presentation + "ControlTemplate",
                                new XAttribute("TargetType", "ListViewItem"))))));

        AssertMutationFails(
            baseline,
            code,
            "left the shared table item style",
            document =>
                FindContainerList(document).Attribute("ItemContainerStyle")!.Remove());

        AssertMutationFails(
            baseline,
            code,
            "removed selection-changed wiring",
            document =>
                FindContainerList(document)
                    .Attribute("SelectionChanged")!
                    .Remove());

        AssertMutationFails(
            baseline,
            code.Replace(
                "ViewModel.SetSelection(ContainerList.SelectedItems.Cast<ContainerSummary>());",
                "",
                StringComparison.Ordinal),
            "removed view-model selection update",
            static _ => { });
    }

    private static XDocument LoadContainersPage() =>
        XDocument.Parse(SourceTree.Read(@"src\PodWin.App\ContainersPage.xaml"));

    private static string LoadContainersPageCode() =>
        SourceTree.Read(@"src\PodWin.App\ContainersPage.xaml.cs");

    private static XDocument LoadDesignResources() =>
        XDocument.Parse(SourceTree.Read(@"src\PodWin.App\Styles\DesignResources.xaml"));

    private static void AssertMutationFails(
        XDocument baseline,
        string code,
        string mutationName,
        Action<XDocument> mutation)
    {
        var copy = XDocument.Parse(baseline.ToString(SaveOptions.DisableFormatting));
        mutation(copy);

        var diagnostics = CheckContract(copy, code);
        Assert.True(
            diagnostics.Count > 0,
            $"Mutation '{mutationName}' did not fail the Containers multi-select checkbox contract.");
    }

    private static void AssertResourceMutationFails(
        XDocument baseline,
        string code,
        string mutationName,
        Action<XDocument> mutation)
    {
        var resources = LoadDesignResources();
        mutation(resources);

        var diagnostics = CheckContract(baseline, code, resources);
        Assert.True(
            diagnostics.Count > 0,
            $"Mutation '{mutationName}' did not fail the Containers multi-select checkbox contract.");
    }

    private static List<string> CheckContract(XDocument document, string code, XDocument? resources = null)
    {
        var errors = new List<string>();

        void Require(bool condition, string diagnostic)
        {
            if (!condition)
                errors.Add(diagnostic);
        }

        var list = document.Descendants()
            .SingleOrDefault(element =>
                (string?)element.Attribute(xaml + "Name") == "ContainerList");
        Require(list is not null, "Containers: missing ContainerList");
        if (list is null)
            return errors;

        Require(
            string.Equals(
                (string?)list.Attribute("IsMultiSelectCheckBoxEnabled"),
                "False",
                StringComparison.Ordinal),
            "ContainerList: ListView multi-select checkboxes must be disabled");
        Require(
            (string?)list.Attribute("SelectionMode") == "Multiple",
            "ContainerList: multiple selection must remain enabled");
        Require(
            (string?)list.Attribute("SelectionChanged") == "Containers_SelectionChanged",
            "ContainerList: SelectionChanged must remain wired");

        // The container style is one of the list or the shared table item style. Either keeps the default template.
        var itemStyle = list.Descendants(presentation + "ListView.ItemContainerStyle")
            .SingleOrDefault()
            ?.Element(presentation + "Style");
        if (itemStyle is null &&
            (string?)list.Attribute("ItemContainerStyle") == "{StaticResource PodWinTableItemStyle}")
            itemStyle = (resources ?? LoadDesignResources()).Root!
                .Elements(presentation + "Style")
                .SingleOrDefault(style => (string?)style.Attribute(xaml + "Key") == "PodWinTableItemStyle");
        Require(itemStyle is not null, "ContainerList: missing ListViewItem container style");
        if (itemStyle is not null)
        {
            Require(
                (string?)itemStyle.Attribute("TargetType") == "ListViewItem",
                "ContainerList: item style must retain the ListViewItem path");
            Require(
                !itemStyle.Descendants(presentation + "ControlTemplate").Any() &&
                !itemStyle.Elements(presentation + "Setter").Any(setter =>
                    (string?)setter.Attribute("Property") == "Template"),
                "ContainerList: item style must not replace the default selection template");
        }

        Require(
            !document.Descendants(xaml + "Boolean").Any(resource =>
                (string?)resource.Attribute(xaml + "Key") ==
                "ListViewItemSelectionCheckMarkVisualEnabled"),
            "Containers: rejected resource-only selection check mark override must remain absent");

        Require(
            code.Contains(
                "private void Containers_SelectionChanged",
                StringComparison.Ordinal),
            "Containers: missing selection-changed handler");
        Require(
            code.Contains(
                "ViewModel.SetSelection(ContainerList.SelectedItems.Cast<ContainerSummary>());",
                StringComparison.Ordinal),
            "Containers: selected items must flow to the view model");
        Require(
            code.Contains(
                "ContainerList.SelectedItems.Remove(row);",
                StringComparison.Ordinal) &&
            code.Contains(
                "ContainerList.SelectedItems.Add(row);",
                StringComparison.Ordinal),
            "Containers: view-model selection must continue synchronizing back to the ListView");
        Require(
            code.Contains(
                "AutomationProperties.SetName(args.ItemContainer,",
                StringComparison.Ordinal) &&
            code.Contains(
                "AutomationProperties.SetAutomationId(args.ItemContainer,",
                StringComparison.Ordinal),
            "Containers: row containers must retain UI Automation name and identifier wiring");

        return errors;
    }

    private static XElement FindContainerList(XDocument document) =>
        document.Descendants()
            .Single(element =>
                (string?)element.Attribute(xaml + "Name") == "ContainerList");
}

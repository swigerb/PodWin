using System.Xml.Linq;

namespace PodWin.Core.Tests;

public sealed class ContainersSelectionBarOrderContractTests
{
    [Fact]
    public void ContainersSelectionBarOrderContractRemainsInBaselineKeyboardAndAutomationOrder()
    {
        var baseline = LoadContainersPage();
        Assert.Empty(CheckContract(baseline));

        AssertMutationFails(
            baseline,
            "restore old Clear-first order",
            mutation: document =>
            {
                var actions = FindActions(document);
                var clear = FindDirectButton(actions, "ContainerClearSelection");
                var logs = FindDirectButton(actions, "ContainerInspectorLogs");
                clear.Remove();
                logs.AddBeforeSelf(clear);
            });

        AssertMutationFails(
            baseline,
            "swap Logs and Inspect",
            mutation: document =>
            {
                var actions = FindActions(document);
                var logs = FindDirectButton(actions, "ContainerInspectorLogs");
                var inspect = FindDirectButton(actions, "ContainerInspectorInspect");
                logs.Remove();
                inspect.AddAfterSelf(logs);
            });

        AssertMutationFails(
            baseline,
            "add TabIndex to a bar button",
            mutation: document =>
                FindDirectButton(FindActions(document), "ContainerInspectorLogs")
                    .SetAttributeValue("TabIndex", "1"));

        AssertMutationFails(
            baseline,
            "make duplicate target visible by attribute",
            mutation: document =>
                FindElement(document, "ContainerSelectionTarget")
                    .SetAttributeValue("Visibility", "Visible"));

        AssertMutationFails(
            baseline,
            "make duplicate target visible by VisualState Setter",
            mutation: document =>
            {
                var visualState = document.Descendants()
                    .Where(element => element.Name.LocalName == "VisualState")
                    .First(element => element.Elements()
                        .Any(child => child.Name.LocalName == "VisualState.Setters"));
                var setters = visualState.Element(
                    visualState.Name.Namespace + "VisualState.Setters") ??
                    visualState.Elements()
                        .Single(element => element.Name.LocalName == "VisualState.Setters");
                setters.Add(new XElement(document.Root!.Name.Namespace + "Setter",
                    new XAttribute("Target", "ContainerSelectionTarget.Visibility"),
                    new XAttribute("Value", "Visible")));
            });

        AssertMutationFails(
            baseline,
            "move multi-selection Clear before Count",
            mutation: document =>
            {
                var actions = FindElement(document, "ContainerSelectionActions");
                var count = actions.Descendants()
                    .Single(element => (string?)element.Attribute("AutomationProperties.AutomationId") ==
                                       "ContainerSelectionCount");
                var clear = actions.Elements()
                    .Single(element => (string?)element.Attribute("AutomationProperties.AutomationId") ==
                                       "ContainerClearSelection");
                var multiGroup = count.Ancestors()
                    .Single(element => element.Parent == actions);
                clear.Remove();
                multiGroup.AddBeforeSelf(clear);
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
            $"Mutation '{mutationName}' did not fail the Containers selection bar contract.");
    }

    private static List<string> CheckContract(XDocument document)
    {
        var errors = new List<string>();

        void Require(bool condition, string diagnostic)
        {
            if (!condition)
                errors.Add(diagnostic);
        }

        var pane = document.Descendants()
            .SingleOrDefault(element => GetXName(element) == "ContainerSelectionPane");
        Require(pane is not null, "Containers: missing ContainerSelectionPane");
        if (pane is null)
            return errors;

        var stack = pane.Descendants()
            .SingleOrDefault(element => GetXName(element) == "ContainerSelectionStack");
        Require(stack is not null, "Containers: missing ContainerSelectionStack");
        if (stack is null)
            return errors;

        var stackChildren = stack.Elements().ToArray();
        Require(stackChildren.Length >= 5,
            "ContainerSelectionPane: selection stack has heading, duplicate target, actions, details, and inspector");
        if (stackChildren.Length >= 5)
        {
            Require(GetXName(stackChildren[0]) == "ContainerSelectionHeading",
                "ContainerSelectionPane: heading is first");
            Require(GetXName(stackChildren[1]) == "ContainerSelectionTarget",
                "ContainerSelectionPane: duplicate target remains in its baseline location");
            Require(GetXName(stackChildren[2]) == "ContainerSelectionActions",
                "ContainerSelectionPane: selection actions follow the duplicate target");
            Require((string?)stackChildren[3].Attribute("AutomationProperties.AutomationId") == "ContainerSelectionDetails",
                "ContainerSelectionPane: details follow selection actions");
            Require(GetXName(stackChildren[4]) == "ContainerInspector",
                "ContainerSelectionPane: inspector follows details");
        }

        var identity = pane.Descendants()
            .SingleOrDefault(element => GetXName(element) == "ContainerSingleSelectionIdentity");
        var actions = FindActions(document);
        Require(identity is not null, "Containers: missing ContainerSingleSelectionIdentity");
        Require(actions is not null, "Containers: missing ContainerInspectorActions");
        if (identity is not null && actions is not null)
        {
            var selectionActions = FindElement(document, "ContainerSelectionActions");
            var selectionActionChildren = selectionActions.Elements().ToArray();
            Require(Array.IndexOf(selectionActionChildren, identity) <
                    Array.IndexOf(selectionActionChildren, actions),
                "ContainerSelectionPane: identity precedes inspector actions");

            Require(identity.Descendants()
                    .SingleOrDefault(element =>
                        (string?)element.Attribute("AutomationProperties.AutomationId") ==
                        "ContainerInspectorName") is not null,
                "ContainerSelectionPane: identity contains ContainerInspectorName");

            var barButtons = actions.Elements()
                .Where(element => element.Name.LocalName == "Button")
                .ToArray();
            Require(barButtons.Length == 3,
                "ContainerSelectionPane: three single-selection bar buttons");
            if (barButtons.Length == 3)
            {
                Require(barButtons
                        .Select(element => (string?)element.Attribute("AutomationProperties.AutomationId"))
                        .SequenceEqual([
                            "ContainerInspectorLogs",
                            "ContainerInspectorInspect",
                            "ContainerClearSelection"]),
                    "ContainerSelectionPane: Logs, Inspect, Clear");
            }
        }

        var multiStack = pane.Descendants()
            .SingleOrDefault(element => element.Elements()
                .Any(child => (string?)child.Attribute("AutomationProperties.AutomationId") ==
                              "ContainerSelectionCount"));
        Require(multiStack is not null, "Containers: missing multi-selection group");
        if (multiStack is not null)
        {
            var multiChildren = multiStack.Elements().ToArray();
            Require(multiChildren.Length == 2,
                "ContainerSelectionPane: count and Copy IDs share the left multi-selection group");
            if (multiChildren.Length == 2)
            {
                Require((string?)multiChildren[0].Attribute("AutomationProperties.AutomationId") ==
                        "ContainerSelectionCount",
                    "ContainerSelectionPane: Count precedes Copy IDs");
                Require((string?)multiChildren[1].Attribute("AutomationProperties.AutomationId") ==
                        "ContainerCopyIds",
                    "ContainerSelectionPane: Copy IDs follows Count");
            }

            var multiClear = pane.Descendants()
                .Single(element => GetXName(element) == "ContainerClearMultiSelection");
            Require((string?)multiClear.Attribute("AutomationProperties.AutomationId") ==
                    "ContainerClearSelection",
                "ContainerSelectionPane: multi-selection Clear AutomationId");
            var selectionActions = multiClear.Parent!;
            var count = multiChildren.Length == 2 ? multiChildren[0] : null;
            var copy = multiChildren.Length == 2 ? multiChildren[1] : null;
            if (count is not null && copy is not null)
            {
                var actionChildren = selectionActions.Elements().ToArray();
                Require(actionChildren.IndexOf(multiStack) < actionChildren.IndexOf(multiClear),
                    "ContainerSelectionPane: multi-selection Count/Copy IDs precede Clear");
            }
        }

        Require(pane.Descendants().Attributes().All(attribute =>
                    attribute.Name.LocalName is not (
                        "TabIndex" or "TabNavigation" or "TabFocusNavigation") &&
                    !attribute.Name.LocalName.StartsWith("XYFocus", StringComparison.Ordinal) &&
                    (attribute.Name.LocalName != "IsTabStop" ||
                     (string?)attribute != "False")),
            "ContainerSelectionPane: no keyboard or focus navigation overrides");

        var barButtonElements = actions?.Elements()
                                   .Where(element => element.Name.LocalName == "Button")
                                   .ToArray() ?? [];
        Require(barButtonElements.All(button =>
                    (string?)button.Attribute("AutomationProperties.AccessibilityView") != "Raw"),
            "ContainerSelectionPane: bar buttons are not AccessibilityView Raw");

        var target = pane.Descendants()
            .SingleOrDefault(element => GetXName(element) == "ContainerSelectionTarget");
        Require(target is not null, "Containers: missing ContainerSelectionTarget");
        if (target is not null)
        {
            Require((string?)target.Attribute("Visibility") == "Collapsed",
                "ContainerSelectionPane: duplicate target stays collapsed");
        }

        Require(document.Descendants()
                .Where(element => element.Name.LocalName == "Setter")
                .All(setter =>
                    (string?)setter.Attribute("Target") != "ContainerSelectionTarget.Visibility"),
            "Containers: no VisualState Setter makes duplicate target visible");

        var code = SourceTree.ReadCode(@"src\PodWin.App\ContainersPage.xaml.cs");
        Require(!code.Contains("ContainerSelectionTarget", StringComparison.Ordinal),
            "ContainersPage.xaml.cs: no duplicate target reference");

        return errors;
    }

    private static XElement FindActions(XDocument document) =>
        document.Descendants()
            .Single(element => GetXName(element) == "ContainerInspectorActions");

    private static XElement FindElement(XDocument document, string xName) =>
        document.Descendants()
            .Single(element => GetXName(element) == xName);

    private static string? GetXName(XElement element)
    {
        var xNamespace = element.GetNamespaceOfPrefix("x");
        if (xNamespace is null)
            return null;

        return (string?)element.Attribute(xNamespace + "Name");
    }

    private static XElement FindDirectButton(XElement actions, string automationId) =>
        actions.Elements()
            .Single(element => element.Name.LocalName == "Button" &&
                               (string?)element.Attribute("AutomationProperties.AutomationId") == automationId);
}

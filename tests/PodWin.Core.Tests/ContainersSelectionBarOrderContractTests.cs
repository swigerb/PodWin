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
                var actions = FindActions(FindPane(document));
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
                var actions = FindActions(FindPane(document));
                var logs = FindDirectButton(actions, "ContainerInspectorLogs");
                var inspect = FindDirectButton(actions, "ContainerInspectorInspect");
                logs.Remove();
                inspect.AddAfterSelf(logs);
            });

        AssertMutationFails(
            baseline,
            "add TabIndex to a bar button",
            mutation: document =>
                FindDirectButton(FindActions(FindPane(document)), "ContainerInspectorLogs")
                    .SetAttributeValue("TabIndex", "1"));

        AssertMutationFails(
            baseline,
            "make duplicate target visible by attribute",
            mutation: document =>
                FindElement(FindPane(document), "ContainerSelectionTarget")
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
            "make duplicate target visible by parenthesized Setter",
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
                    new XAttribute("Target", "ContainerSelectionTarget.(UIElement.Visibility)"),
                    new XAttribute("Value", "Visible")));
            });

        AssertMutationFails(
            baseline,
            "disable bar button tab stop with wrong case",
            mutation: document =>
                FindDirectButton(FindActions(FindPane(document)), "ContainerInspectorLogs")
                    .SetAttributeValue("IsTabStop", "false"));

        AssertMutationFails(
            baseline,
            "add a page-level TabIndex Setter",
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
                    new XAttribute("Target", "ContainerClearSelection.TabIndex"),
                    new XAttribute("Value", "0")));
            });

        AssertMutationFails(
            baseline,
            "move identity deeper inside selection actions",
            mutation: document =>
            {
                var pane = FindPane(document);
                var selectionActions = FindElement(pane, "ContainerSelectionActions");
                var identity = FindElement(pane, "ContainerSingleSelectionIdentity");
                identity.Remove();
                var wrapper = new XElement(document.Root!.Name.Namespace + "Border");
                wrapper.Add(identity);
                selectionActions.Add(wrapper);
            });

        AssertMutationFails(
            baseline,
            "move multi-selection Clear before Count",
            mutation: document =>
            {
                var actions = FindElement(FindPane(document), "ContainerSelectionActions");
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

        var documentOrder = pane.Descendants().Prepend(pane).ToArray();
        var heading = documentOrder.FirstOrDefault(element => GetXName(element) == "ContainerSelectionHeading");
        var selectionActions = documentOrder.FirstOrDefault(element => GetXName(element) == "ContainerSelectionActions");
        var details = documentOrder.FirstOrDefault(element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "ContainerSelectionDetails");
        var inspector = documentOrder.FirstOrDefault(element => GetXName(element) == "ContainerInspector");

        Require(heading is not null, "ContainerSelectionPane: missing ContainerSelectionHeading");
        Require(selectionActions is not null, "ContainerSelectionPane: missing ContainerSelectionActions");
        Require(details is not null, "ContainerSelectionPane: missing ContainerSelectionDetails");
        Require(inspector is not null, "ContainerSelectionPane: missing ContainerInspector");
        if (heading is not null && selectionActions is not null && details is not null && inspector is not null)
        {
            Require(Array.IndexOf(documentOrder, heading) < Array.IndexOf(documentOrder, selectionActions),
                "ContainerSelectionPane: heading precedes selection actions");
            Require(Array.IndexOf(documentOrder, selectionActions) < Array.IndexOf(documentOrder, details),
                "ContainerSelectionPane: selection actions precede details");
            Require(Array.IndexOf(documentOrder, details) < Array.IndexOf(documentOrder, inspector),
                "ContainerSelectionPane: details precede inspector");
        }

        var identity = pane.Descendants()
            .SingleOrDefault(element => GetXName(element) == "ContainerSingleSelectionIdentity");
        var actions = pane.Descendants()
            .SingleOrDefault(element => GetXName(element) == "ContainerInspectorActions");
        Require(identity is not null, "Containers: missing ContainerSingleSelectionIdentity");
        Require(actions is not null, "Containers: missing ContainerInspectorActions");
        if (identity is not null && actions is not null)
        {
            var selectionActionsElement = FindElement(pane, "ContainerSelectionActions");
            var selectionActionChildren = selectionActionsElement.Elements().ToArray();
            Require(selectionActionChildren.Contains(identity),
                "ContainerSelectionPane: identity must be a direct child of selection actions");
            Require(selectionActionChildren.Contains(actions),
                "ContainerSelectionPane: inspector actions must be direct children of selection actions");
            if (selectionActionChildren.Contains(identity) && selectionActionChildren.Contains(actions))
            {
                Require(Array.IndexOf(selectionActionChildren, identity) <
                        Array.IndexOf(selectionActionChildren, actions),
                    "ContainerSelectionPane: identity precedes inspector actions");
            }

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
            var multiSelectionActions = multiClear.Parent!;
            var count = multiChildren.Length == 2 ? multiChildren[0] : null;
            var copy = multiChildren.Length == 2 ? multiChildren[1] : null;
            if (count is not null && copy is not null)
            {
                var actionChildren = multiSelectionActions.Elements().ToArray();
                Require(actionChildren.IndexOf(multiStack) < actionChildren.IndexOf(multiClear),
                    "ContainerSelectionPane: multi-selection Count/Copy IDs precede Clear");
            }
        }

        Require(pane.Descendants().Attributes().All(attribute =>
                    !IsFocusOverrideAttribute(attribute.Name.LocalName)),
            "ContainerSelectionPane: no keyboard or focus navigation overrides");

        var paneNames = pane.Descendants()
            .Select(GetXName)
            .Where(name => name is not null)
            .Cast<string>()
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        Require(document.Descendants()
                .Where(element => element.Name.LocalName == "Setter")
                .Select(setter => (string?)setter.Attribute("Target"))
                .All(target => target is null ||
                               !SetterTargetsPaneElementWithFocusProperty(target, paneNames)),
            "Containers: no Setter adds keyboard or focus navigation overrides");

        var barButtonElements = actions?.Elements()
                                   .Where(element => element.Name.LocalName == "Button")
                                   .ToArray() ?? [];
        Require(barButtonElements.All(button =>
                    (string?)button.Attribute("AutomationProperties.AccessibilityView") != "Raw"),
            "ContainerSelectionPane: bar buttons are not AccessibilityView Raw");

        var target = pane.Descendants()
            .SingleOrDefault(element => GetXName(element) == "ContainerSelectionTarget");
        if (target is not null)
        {
            Require(string.Equals((string?)target.Attribute("Visibility"), "Collapsed",
                    StringComparison.OrdinalIgnoreCase),
                "ContainerSelectionPane: duplicate target stays collapsed");
        }

        Require(document.Descendants()
                .Where(element => element.Name.LocalName == "Setter")
                .All(setter =>
                    !SetterMakesDuplicateTargetVisible((string?)setter.Attribute("Target"))),
            "Containers: no VisualState Setter makes duplicate target visible");

        var code = SourceTree.ReadCode(@"src\PodWin.App\ContainersPage.xaml.cs");
        Require(!code.Contains("ContainerSelectionTarget", StringComparison.Ordinal),
            "ContainersPage.xaml.cs: no duplicate target reference");

        return errors;
    }

    private static XElement FindActions(XElement pane) =>
        pane.Descendants()
            .SingleOrDefault(element => GetXName(element) == "ContainerInspectorActions")
        ?? throw new InvalidOperationException(
            "Containers: missing ContainerInspectorActions within ContainerSelectionPane.");

    private static XElement FindPane(XDocument document) =>
        document.Descendants()
            .Single(element => GetXName(element) == "ContainerSelectionPane");

    private static XElement FindElement(XElement pane, string xName) =>
        pane.Descendants()
            .Single(element => GetXName(element) == xName);

    private static string? GetXName(XElement element)
    {
        var xNamespace = element.GetNamespaceOfPrefix("x");
        if (xNamespace is null)
            return null;

        return (string?)element.Attribute(xNamespace + "Name");
    }

    private static bool IsFocusOverrideAttribute(string name) =>
        name.Equals("TabIndex", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("TabNavigation", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("TabFocusNavigation", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("IsTabStop", StringComparison.OrdinalIgnoreCase) ||
        name.StartsWith("XYFocus", StringComparison.OrdinalIgnoreCase);

    private static bool SetterTargetsPaneElementWithFocusProperty(
        string target,
        IReadOnlySet<string> paneNames)
    {
        var normalized = target
            .Replace("(", " ")
            .Replace(")", " ")
            .Replace(".", " ")
            .Replace("/", " ");
        var words = normalized.Split(
            [' ', '\t', '\r', '\n'],
            StringSplitOptions.RemoveEmptyEntries);

        return paneNames.Any(name =>
                   words.Any(word => word.Equals(name, StringComparison.OrdinalIgnoreCase))) &&
               words.Any(word =>
                   word.Equals("TabIndex", StringComparison.OrdinalIgnoreCase) ||
                   word.Equals("IsTabStop", StringComparison.OrdinalIgnoreCase) ||
                   word.Equals("TabNavigation", StringComparison.OrdinalIgnoreCase) ||
                   word.Equals("TabFocusNavigation", StringComparison.OrdinalIgnoreCase) ||
                   word.StartsWith("XYFocus", StringComparison.OrdinalIgnoreCase));
    }

    private static bool SetterMakesDuplicateTargetVisible(string? target)
    {
        if (target is null)
            return false;

        var trimmed = target.Trim();
        if (!trimmed.StartsWith("ContainerSelectionTarget", StringComparison.OrdinalIgnoreCase))
            return false;

        return trimmed.Contains("Visibility", StringComparison.OrdinalIgnoreCase);
    }

    private static XElement FindDirectButton(XElement actions, string automationId) =>
        actions.Elements()
            .Single(element => element.Name.LocalName == "Button" &&
                               (string?)element.Attribute("AutomationProperties.AutomationId") == automationId);
}

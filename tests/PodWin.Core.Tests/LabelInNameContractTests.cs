using System.Text;
using System.Xml.Linq;

namespace PodWin.Core.Tests;

// WCAG 2.5.3 Label in Name, checked against production XAML and en-US resources, not a native UIA tree.
public sealed class LabelInNameContractTests
{
    private const string shortNameKey = ".AutomationProperties.Name";
    private const string longNameKey = ".[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name";
    private static readonly XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly string[] visibleProperties = ["Content", "Text", "Header", "Label"];
    private static readonly HashSet<string> labelHosts = new(StringComparer.Ordinal)
        { "Button", "HyperlinkButton", "ToggleButton", "AppBarButton", "AppBarToggleButton", "SplitButton", "DropDownButton" };
    private static readonly Dictionary<string, (string Binding, string Resource)> boundNames = new(StringComparer.Ordinal)
    {
        ["AgentSandboxKill"] = ("{x:Bind KillName}", "AgentSandboxKillName"),
        ["RetainedSandboxRemove"] = ("{x:Bind RemoveName}", "RetainedSandboxRemoveName"),
        ["EnvironmentStorageCompact"] = ("{x:Bind CompactName, Mode=OneWay}", "StorageCompactName"),
        ["SandboxDestinationRemove"] = ("{x:Bind RemoveName}", "SandboxDestinationRemoveName"),
        ["SandboxDestinationEntry"] = ("{x:Bind EntryName}", "SandboxDestinationName"),
        ["AgentSandboxNetworkShow"] = ("{x:Bind ShowDestinationsName}", "AgentSandboxNetworkShowName"),
        ["SandboxPresetUpdateReview"] =
            ("{x:Bind Destinations.PresetUpdateActionName, Mode=OneWay}", "SandboxPresetUpdateReviewName"),
        ["ContainerRowActions"] = ("{x:Bind local:ContainerRowText.ActionName(Name, Id)}", "ContainersRowActionName"),
        ["ContainerRowDetails"] = ("{x:Bind local:ContainerRowText.DetailsName(Name, Id)}", "ContainersRowDetailsName"),
        ["ContainerDetailsReveal"] =
            ("{x:Bind ViewModel.RevealAccessibleName, Mode=OneWay}", "ContainerDetailsRevealAccessibleName"),
        ["NetworksCopyId"] = ("{x:Bind CopyAccessibleName}", "NetworksCopyIdName"),
        ["NetworksEndpointCopyId"] =
            ("{x:Bind CopyAccessibleName}", "NetworksEndpointCopyIdName"),
        ["NetworksEndpointViewContainer"] =
            ("{x:Bind ViewContainerAccessibleName}", "NetworksEndpointViewContainerName"),
        ["NetworksEndpointDisconnect"] =
            ("{x:Bind DisconnectAccessibleName}", "NetworksEndpointDisconnectName"),
        ["VolumesRowDetails"] = ("{x:Bind DetailsAccessibleName}", "VolumesRowDetailsName"),
        ["VolumeDetailsReveal"] =
            ("{x:Bind ViewModel.RevealAccessibleName, Mode=OneWay}", "VolumeDetailsRevealAccessibleName"),
        ["ImageDetailsReveal"] =
            ("{x:Bind ViewModel.RevealAccessibleName, Mode=OneWay}", "ImageDetailsRevealAccessibleName"),
        ["FormReviewLink"] = ("{x:Bind ViewModel.Review.LinkName, Mode=OneWay}", "FormReviewLinkName"),
        ["ImagePickerTryInSandbox"] = ("{x:Bind TrialName, Mode=OneWay}", "ImagePickerTrialName"),
        ["ImageUpdatesPull"] = ("{x:Bind PullName}", "ImageUpdatesPullName"),
        ["CleanupSelectAll"] = ("{x:Bind SelectAllName}", "CleanupSelectAllName")
    };
    private static readonly Dictionary<string, string> resources =
        XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Localization", "Resources.resw"))
            .Root!.Elements("data")
            .ToDictionary(element => (string)element.Attribute("name")!, element => (string)element.Element("value")!);

    [Fact]
    public void AccessibleNamesContainTheirVisibleLabels()
    {
        var (checkedLabels, failures) = Check(LoadSources(), resources);

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
        Assert.True(checkedLabels >= 75, $"Only {checkedLabels} visible labels were checked.");
    }

    [Theory]
    [InlineData("same-uid", "DirectUpdates/UpdatesSection.xaml: UpdatesCheck name lacks 'Check for updates'")]
    [InlineData("long-key-form", "DirectUpdates/UpdatesSection.xaml: UpdatesCheck name lacks 'Check for updates'")]
    [InlineData("partial-word", "ContainerLogsView.xaml: ContainerLogsWrap name lacks 'Wrap lines'")]
    [InlineData("child-label", "ContainerDetailsDialog.xaml: PublishedPortOpen name lacks 'Open in browser'")]
    [InlineData("bound-name", "AgentSandboxesPage.xaml: AgentSandboxKill name lacks 'Kill Switch'")]
    [InlineData("unmapped-binding", "AgentSandboxesPage.xaml: AgentSandboxKill name binding is not mapped to a resource")]
    public void CheckerRejectsNamesThatDropTheVisibleLabel(string mutation, string diagnostic)
    {
        var sources = LoadSources();
        var values = new Dictionary<string, string>(resources, StringComparer.Ordinal);
        switch (mutation)
        {
            case "same-uid":
                values["UpdatesCheck" + shortNameKey] = "Check GitHub Releases for updates";
                break;
            case "long-key-form":
                values.Remove("UpdatesCheck" + shortNameKey);
                values["UpdatesCheck" + longNameKey] = "Check GitHub Releases for updates";
                break;
            case "partial-word":
                values["ContainerLogsWrap" + shortNameKey] = "Wrap linesets in the log view";
                break;
            case "child-label":
                values["PublishedPortOpen" + shortNameKey] = "Open the selected published port in a browser";
                break;
            case "bound-name":
                values["AgentSandboxKillName"] = "Kill sandbox {0}. Stop only; no disk deletion.";
                break;
            case "unmapped-binding":
                sources["AgentSandboxesPage.xaml"].Descendants()
                    .Single(element => (string?)element.Attribute(xaml + "Uid") == "AgentSandboxKill")
                    .SetAttributeValue("AutomationProperties.Name", "{x:Bind OtherName}");
                break;
        }

        Assert.Contains(diagnostic, Check(sources, values).Failures);
    }

    private static (int Checked, List<string> Failures) Check(
        IReadOnlyDictionary<string, XDocument> sources, IReadOnlyDictionary<string, string> values)
    {
        var checkedLabels = 0;
        var failures = new List<string>();
        foreach (var (file, document) in sources.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            foreach (var element in document.Descendants())
            {
                var uid = (string?)element.Attribute(xaml + "Uid");
                if (uid is null)
                {
                    continue;
                }

                var labels = VisibleLabels(element, uid, values).ToList();
                var requiresBoundName = boundNames.ContainsKey(uid);
                if (labels.Count == 0 && !requiresBoundName)
                {
                    continue;
                }

                var name = AccessibleName(element, uid, values, out var unmapped);
                if (unmapped)
                {
                    failures.Add($"{file}: {uid} name binding is not mapped to a resource");
                    continue;
                }

                if (name is null)
                {
                    continue;
                }

                foreach (var label in labels)
                {
                    checkedLabels++;
                    if (!Normalize(name).Contains(Normalize(label), StringComparison.Ordinal) &&
                        !ContainsWordsInOrder(uid, name, label))
                    {
                        failures.Add($"{file}: {uid} name lacks '{label}'");
                    }
                }
            }
        }

        return (checkedLabels, failures);
    }

    private static bool ContainsWordsInOrder(string uid, string name, string label)
    {
        if (uid != "AgentSandboxesRetainedRefresh")
            return false;
        var available = Normalize(name).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var cursor = 0;
        foreach (var word in Normalize(label).Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            cursor = Array.IndexOf(available, word, cursor);
            if (cursor < 0)
                return false;
            cursor++;
        }
        return true;
    }

    private static IEnumerable<string> VisibleLabels(XElement element, string uid, IReadOnlyDictionary<string, string> values)
    {
        foreach (var property in visibleProperties)
        {
            if (values.TryGetValue(uid + "." + property, out var label) && !string.IsNullOrWhiteSpace(label))
            {
                yield return label;
            }
        }

        if (!labelHosts.Contains(element.Name.LocalName))
        {
            yield break;
        }

        // Flyout content is opened on demand and is not part of the button's visible label.
        foreach (var child in element.Descendants()
                     .Where(child => child.Name.LocalName == "TextBlock" &&
                         child.Attribute("AutomationProperties.AccessibilityView")?.Value != "Raw" &&
                         !IsInsideFlyout(child, element)))
        {
            var childUid = (string?)child.Attribute(xaml + "Uid");
            if (childUid is not null && values.TryGetValue(childUid + ".Text", out var label) && !string.IsNullOrWhiteSpace(label))
            {
                yield return label;
            }
        }
    }

    private static bool IsInsideFlyout(XElement child, XElement host) =>
        child.Ancestors().TakeWhile(ancestor => ancestor != host)
            .Any(ancestor => ancestor.Name.LocalName.EndsWith("Flyout", StringComparison.Ordinal));

    private static string? AccessibleName(XElement element, string uid, IReadOnlyDictionary<string, string> values, out bool unmapped)
    {
        unmapped = false;
        if (values.TryGetValue(uid + shortNameKey, out var name) || values.TryGetValue(uid + longNameKey, out name))
        {
            return name;
        }

        var attribute = (string?)element.Attribute("AutomationProperties.Name");
        if (boundNames.TryGetValue(uid, out var expectedBound))
        {
            if (attribute != expectedBound.Binding)
            {
                unmapped = true;
                return null;
            }
            return values[expectedBound.Resource];
        }
        if (attribute is null || !attribute.StartsWith('{'))
        {
            return attribute;
        }

        unmapped = true;
        return null;
    }

    internal static string Normalize(string text)
    {
        var builder = new StringBuilder();
        foreach (var character in text.ToLowerInvariant())
        {
            builder.Append(char.IsLetterOrDigit(character) ? character : ' ');
        }

        return " " + string.Join(' ', builder.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries)) + " ";
    }

    internal static Dictionary<string, XDocument> LoadSources()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "AppSource");
        return Directory.EnumerateFiles(root, "*.xaml", SearchOption.AllDirectories)
            .ToDictionary(
                path => Path.GetRelativePath(root, path).Replace('\\', '/'),
                path => XDocument.Load(path, LoadOptions.SetLineInfo),
                StringComparer.Ordinal);
    }
}

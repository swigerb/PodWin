using System.Text.RegularExpressions;
using System.Xml.Linq;
using PodWin.Core.Egress;

namespace PodWin.Core.Tests;

public sealed class SandboxDestinationsCardWiringTests
{
    private static readonly string[] cardKeys =
    [
        "SandboxDestinationsHeader.Text",
        "SandboxDestinationsDescription.Text",
        "SandboxDestinationsEmpty.Text",
        "SandboxDestinationsInput.PlaceholderText",
        "SandboxDestinationsInput.AutomationProperties.Name",
        "SandboxDestinationsList.AutomationProperties.Name",
        "SandboxDestinationsAdd.Content",
        "SandboxDestinationsAdd.AutomationProperties.Name",
        "SandboxDestinationEntry.Text",
        "SandboxDestinationWildcardPill.Text",
        "SandboxDestinationCountText.Text",
        "SandboxDestinationWildcardPill.AutomationProperties.Name",
        "SandboxDestinationInputError.Text",
        "SandboxDestinationStatus.Text",
        "SandboxDestinationRemove.Content",
    ];

    [Fact]
    public void FeatureGateKeepsDestinationViewModelOutOfBothCompositionsWhileDisabled()
    {
        Assert.False(SandboxEgressFeature.IsEnabled);
        var smoke = SourceTree.Read(@"src\PodWin.App\AppServices.cs").ReplaceLineEndings("\n");
        Assert.Matches(new Regex(
            @"if \(SandboxEgressFeature\.IsEnabled\)\s*\{\s*" +
            @"services\.AddSingleton<SandboxDestinationsViewModel>\(\);",
            RegexOptions.CultureInvariant), smoke);
        Assert.Contains("services.AddSingleton<AgentSandboxesViewModel>();", smoke, StringComparison.Ordinal);

        // The shipped composition asks the one answer that the dialogs ask as well, which is the switch unless a caller says
        // otherwise. SandboxDestinationsCompositionTests builds these registrations and checks the behavior.
        var shipped = SourceTree.Read(@"src\PodWin.App\AppServices.Sandboxes.cs").ReplaceLineEndings("\n");
        Assert.Matches(new Regex(
            @"if \(destinations\.IsAvailable\)\s*\{\s*" +
            @"services\.AddSingleton<SandboxDestinationsViewModel>\(\);",
            RegexOptions.CultureInvariant), shipped);
        Assert.Contains("destinations ??= new SandboxDestinationsAvailability(static () => SandboxEgressFeature.IsEnabled);",
            shipped, StringComparison.Ordinal);
        Assert.Contains("services.AddSingleton<AgentSandboxesViewModel>();", shipped, StringComparison.Ordinal);
    }

    [Fact]
    public void SettingsCardUsesBoundLocalizedAndAccessibleControls()
    {
        var page = XDocument.Parse(SourceTree.Read(@"src\PodWin.App\SettingsPage.xaml"));
        XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        var card = Assert.Single(page.Descendants(presentation + "Border"),
            element => (string?)element.Attribute(xaml + "Name") == "SandboxDestinationsCard");

        Assert.Equal("{x:Bind DestinationCardVisibility, Mode=OneWay}",
            (string?)card.Attribute("Visibility"));
        Assert.DoesNotContain(card.DescendantsAndSelf(),
            element => ((string?)element.Attribute("Background") ??
                        (string?)element.Attribute("Foreground") ??
                        "").StartsWith('#'));
        var input = Assert.Single(card.Descendants(presentation + "AutoSuggestBox"));
        Assert.Equal("{x:Bind Destinations.Input, Mode=TwoWay, UpdateSourceTrigger=PropertyChanged}",
            (string?)input.Attribute("Text"));
        Assert.Equal("SandboxDestinationsInput", (string?)input.Attribute(xaml + "Uid"));
        Assert.Equal("SettingsSandboxDestinationInput",
            (string?)input.Attribute("AutomationProperties.AutomationId"));
        Assert.Equal("{x:Bind Destinations.Items, Mode=OneWay}",
            (string?)Assert.Single(card.Descendants(presentation + "ItemsControl"),
                element => (string?)element.Attribute(xaml + "Name") == "SandboxDestinationsList")
                .Attribute("ItemsSource"));
        var remove = Assert.Single(card.Descendants(presentation + "Button"),
            element => (string?)element.Attribute("AutomationProperties.Name") ==
                "{x:Bind RemoveName}");
        var entry = Assert.Single(card.Descendants(presentation + "TextBlock"),
            element => (string?)element.Attribute(xaml + "Uid") == "SandboxDestinationEntry");
        Assert.Equal("{x:Bind EntryName}", (string?)entry.Attribute("AutomationProperties.Name"));
        Assert.Equal("{x:Bind presentation:SandboxDestinationItemViewModel.EntryAutomationId(Entry)}",
            (string?)entry.Attribute("AutomationProperties.AutomationId"));
        var pillText = Assert.Single(card.Descendants(presentation + "TextBlock"),
            element => (string?)element.Attribute(xaml + "Uid") == "SandboxDestinationWildcardPill");
        Assert.Equal("{x:Bind presentation:SandboxDestinationItemViewModel.WildcardAutomationId(Entry)}",
            (string?)pillText.Attribute("AutomationProperties.AutomationId"));
        Assert.Equal("{StaticResource PodWinCaptionStyle}", (string?)pillText.Attribute("Style"));
        var pill = Assert.IsType<XElement>(pillText.Parent);
        Assert.Equal("Border", pill.Name.LocalName);
        Assert.Equal("{StaticResource PodWinPillStyle}", (string?)pill.Attribute("Style"));
        Assert.Equal("{x:Bind IsWildcard}", (string?)pill.Attribute("Visibility"));
        var count = Assert.Single(card.Descendants(presentation + "TextBlock"),
            element => (string?)element.Attribute("AutomationProperties.AutomationId") ==
                "SettingsSandboxDestinationCount");
        Assert.Equal("{x:Bind Destinations.CountText, Mode=OneWay}", (string?)count.Attribute("Text"));
        Assert.Equal("Polite", (string?)count.Attribute("AutomationProperties.LiveSetting"));
        Assert.Equal("Wrap", (string?)count.Attribute("TextWrapping"));
        // A Collapsed count leaves the UIA tree, so the native smoke could never see it.
        Assert.Null(count.Attribute("Visibility"));
        Assert.Equal("1", (string?)pill.Attribute("Grid.Column"));
        Assert.Equal("{x:Bind RemoveCommand}", (string?)remove.Attribute("Command"));
        Assert.Equal("{x:Bind presentation:SandboxDestinationItemViewModel.RemoveAutomationId(Entry)}",
            (string?)remove.Attribute("AutomationProperties.AutomationId"));
    }

    // The rows are updated where they stand, so what a choice changes must be bound OneWay. OneTime bindings would leave the
    // row showing the state from before the choice.
    [Fact]
    public void ThePresetRowsBindWhatAChoiceChangesOneWay()
    {
        var page = SourceTree.Read(@"src\PodWin.App\SettingsPage.xaml");

        foreach (var property in new[] { "HasState", "StateText", "Description", "HasAction" })
        {
            Assert.Contains("{x:Bind " + property + ", Mode=OneWay}", page, StringComparison.Ordinal);
            Assert.DoesNotContain("{x:Bind " + property + "}", page, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void CountChangesRaisePoliteLiveRegionEventOnlyWhileNavigatedTo()
    {
        var source = SourceTree.Read(@"src\PodWin.App\SettingsPage.xaml.cs").ReplaceLineEndings("\n");
        var xaml = SourceTree.Read(@"src\PodWin.App\SettingsPage.xaml");
        Assert.Matches(new Regex(@"<TextBlock x:Name=""SandboxDestinationCount""\s+x:Uid=""SandboxDestinationCountText""",
            RegexOptions.CultureInvariant), xaml);
        Assert.Contains(
            "            Destinations.AttachConfirmation(new SandboxDestinationConfirmation(this));\n" +
            "            Destinations.PropertyChanged -= Destinations_PropertyChanged;\n" +
            "            Destinations.PropertyChanged += Destinations_PropertyChanged;\n",
            source, StringComparison.Ordinal);
        Assert.Contains(
            "        Destinations?.AttachConfirmation(null);\n" +
            "        if (Destinations is not null)\n" +
            "        {\n" +
            "            Destinations.PropertyChanged -= Destinations_PropertyChanged;\n" +
            "            Destinations.ChangeEnded -= Destinations_ChangeEnded;\n" +
            "        }\n",
            source, StringComparison.Ordinal);
        Assert.Contains(
            "        if (e.PropertyName != nameof(SandboxDestinationsViewModel.CountText))\n" +
            "            return;\n" +
            "        // Let the x:Bind update the text first so the announcement reads the new count.\n" +
            "        DispatcherQueue.TryEnqueue(() =>\n" +
            "            (FrameworkElementAutomationPeer.FromElement(SandboxDestinationCount)\n" +
            "                ?? FrameworkElementAutomationPeer.CreatePeerForElement(SandboxDestinationCount))\n" +
            "                ?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged));\n",
            source, StringComparison.Ordinal);
    }

    [Fact]
    public void PageOwnsExactlyOneDestinationConfirmationLifetime()
    {
        var source = SourceTree.Read(@"src\PodWin.App\SettingsPage.xaml.cs");
        Assert.True(Regex.Count(source,
            @"Destinations\.AttachConfirmation\(new SandboxDestinationConfirmation\(this\)\);",
            RegexOptions.CultureInvariant) == 1);
        Assert.True(Regex.Count(source,
            @"Destinations\?\.AttachConfirmation\(null\);",
            RegexOptions.CultureInvariant) == 1);
        Assert.Contains("ContentDialogPresenter.ConfirmAsync(root, content, token)",
            source, StringComparison.Ordinal);
    }

    [Fact]
    public void CardKeysMatchAcrossEveryLocalizedResourceFile()
    {
        foreach (var locale in new[] { "en-US", "de-DE", "es-ES", "fr-FR", "ja-JP" })
        {
            var path = Path.Combine(SourceTree.Root(), "src", "PodWin.App", "Strings",
                locale, "Resources.resw");
            var keys = XDocument.Load(path).Descendants("data")
                .Select(element => (string?)element.Attribute("name"))
                .Where(name => name is not null)
                .ToHashSet(StringComparer.Ordinal);
            Assert.True(keys.IsSupersetOf(cardKeys), $"{locale} is missing a card key.");
            Assert.Contains("SandboxDestinationRemoveName", keys);
        }
    }
}

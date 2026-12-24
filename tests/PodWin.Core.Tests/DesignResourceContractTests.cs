using System.Buffers.Binary;
using System.Xml.Linq;

namespace PodWin.Core.Tests;

// Source contracts only: these do not load WinUI or verify native rendering.
public sealed class DesignResourceContractTests
{
    private static readonly XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly string source = Path.Combine(AppContext.BaseDirectory, "AppSource");
    private static readonly string[] paletteElements = ["Color", "SolidColorBrush"];
    private static XElement Read(string file) => XElement.Load(Path.Combine(source, file));
    private static XElement Resources => Read(Path.Combine("Styles", "DesignResources.xaml"));
    private static XElement Style(string key) =>
        Resources.Elements().Single(e => (string?)e.Attribute(xaml + "Key") == key);
    private static string? Setter(string style, string property) => (string?)Style(style).Elements()
        .Single(e => (string?)e.Attribute("Property") == property).Attribute("Value");
    private static void Consumes(string file, string element, string style) =>
        Assert.Contains(Read(file).DescendantsAndSelf(), e => e.Name.LocalName == element
            && (string?)e.Attribute("Style") == $"{{StaticResource {style}}}");

    [Fact]
    public void SharedDictionaryFollowsNativeControlsAndStylesUseNativeRampAndSurfaces()
    {
        var merged = Read("App.xaml").Descendants()
            .Single(e => e.Name.LocalName == "ResourceDictionary.MergedDictionaries").Elements().ToArray();
        Assert.Equal(2, merged.Length);
        Assert.Equal("XamlControlsResources", merged[0].Name.LocalName);
        Assert.Equal("Styles/DesignResources.xaml", (string?)merged[1].Attribute("Source"));
        foreach (var (key, native) in new[]
        {
            ("PodWinTitleStyle", "TitleTextBlockStyle"),
            ("PodWinSectionTitleStyle", "SubtitleTextBlockStyle"),
            ("PodWinDescriptionStyle", "BodyTextBlockStyle"),
            ("PodWinCaptionStyle", "CaptionTextBlockStyle"),
            ("PodWinSettingsHeaderStyle", "BodyTextBlockStyle"),
            ("PodWinValueStyle", "BodyTextBlockStyle"),
            ("PodWinMetricValueStyle", "SubtitleTextBlockStyle"),
        })
            Assert.Equal($"{{StaticResource {native}}}", (string?)Style(key).Attribute("BasedOn"));
        Assert.Equal("{StaticResource PodWinDescriptionStyle}", (string?)Style("PodWinUnknownValueStyle").Attribute("BasedOn"));
        Assert.Equal("Italic", Setter("PodWinUnknownValueStyle", "FontStyle"));
        Assert.Equal("320", Style("PodWinInspectorPaneWidth").Value);
        Assert.Equal("164", Style("PodWinPropertyLabelMaxWidth").Value);
        Assert.Equal("164", Style("PodWinPropertyGridLabelColumnWidth").Value.Trim());
        Assert.Equal("Cascadia Mono, Consolas", Style("PodWinMonospaceFont").Value.Trim());
        Assert.Equal("16", Setter("PodWinCardHeaderIconStyle", "FontSize"));
        Assert.Equal("Segoe Fluent Icons", Setter("PodWinCardHeaderIconStyle", "FontFamily"));
        Assert.NotNull(Resources.Elements().SingleOrDefault(element =>
            element.Name.LocalName == "FontFamily" &&
            (string?)element.Attribute(xaml + "Key") == "PodWinMonospaceFont"));
        Assert.Equal("{ThemeResource SystemFillColorSuccessBrush}",
            Setter("PodWinSuccessIconStyle", "Foreground"));
        Consumes("EnvironmentPage.xaml", "TextBlock", "PodWinUnknownValueStyle");
        Assert.Equal("8,4", Style("PodWinValueWellPadding").Value);
        Assert.Equal("{StaticResource PodWinValueWellPadding}", Setter("PodWinValueWellStyle", "Padding"));
        Assert.Equal("{ThemeResource CardBackgroundFillColorSecondaryBrush}",
            Setter("PodWinValueWellStyle", "Background"));
        Assert.Equal("{ThemeResource CardStrokeColorDefaultBrush}", Setter("PodWinValueWellStyle", "BorderBrush"));
        Assert.Equal("{ThemeResource ControlCornerRadius}", Setter("PodWinValueWellStyle", "CornerRadius"));
        Assert.Equal("1", Setter("PodWinValueWellStyle", "BorderThickness"));
        Assert.Equal("{ThemeResource CardBackgroundFillColorDefaultBrush}", Setter("PodWinCardStyle", "Background"));
        Assert.Equal("{ThemeResource CardStrokeColorDefaultBrush}", Setter("PodWinCardStyle", "BorderBrush"));
        Assert.Equal("{ThemeResource OverlayCornerRadius}", Setter("PodWinCardStyle", "CornerRadius"));
        Assert.Equal("{ThemeResource TextFillColorPrimaryBrush}", Setter("PodWinPageStyle", "Foreground"));
        Assert.Equal("{ThemeResource ContentControlThemeFontFamily}", Setter("PodWinPageStyle", "FontFamily"));
        Assert.Equal("{ThemeResource ControlContentThemeFontSize}", Setter("PodWinPageStyle", "FontSize"));
        Assert.Equal("20", Style("PodWinSettingsIconSize").Value);
        Assert.Equal("Segoe Fluent Icons", Setter("PodWinSettingsIconStyle", "FontFamily"));
        Assert.Equal("{StaticResource PodWinSettingsIconSize}",
            Setter("PodWinSettingsIconStyle", "FontSize"));
        Assert.Equal("{ThemeResource TextFillColorPrimaryBrush}",
            Setter("PodWinSettingsIconStyle", "Foreground"));
        Consumes("SettingsPage.xaml", "FontIcon", "PodWinSettingsIconStyle");
    }

    [Theory]
    [InlineData("Containers")]
    [InlineData("Images")]
    [InlineData("Volumes")]
    [InlineData("Networks")]
    [InlineData("Compose")]
    [InlineData("Environment")]
    [InlineData("Settings")]
    [InlineData("AgentSandboxes")]
    public void EveryExistingPageConsumesTheSharedPageStyle(string page) =>
        Assert.Equal("{StaticResource PodWinPageStyle}", (string?)Read(page + "Page.xaml").Attribute("Style"));

    [Fact]
    public void LayoutTokensAndSemanticStylesHaveProductionConsumers()
    {
        foreach (var (style, property, token) in new[]
        {
            ("PodWinPageLayoutStyle", "Padding", "PodWinPagePadding"),
            ("PodWinPageLayoutStyle", "RowSpacing", "PodWinSpaceLarge"),
            ("PodWinInventoryLayoutStyle", "RowSpacing", "PodWinSpaceMedium"),
            ("PodWinCommandLayoutStyle", "ColumnSpacing", "PodWinSpaceMedium"),
            ("PodWinCommandLayoutStyle", "RowSpacing", "PodWinSpaceSmall"),
            ("PodWinCardStyle", "Padding", "PodWinCardPadding"),
            ("PodWinSettingsGroupStyle", "Spacing", "PodWinSpaceSmall"),
            ("PodWinSettingsCardLayoutStyle", "ColumnSpacing", "PodWinSpaceLarge"),
        })
        {
            Assert.NotNull(Style(token));
            Assert.Equal($"{{StaticResource {token}}}", Setter(style, property));
        }

        foreach (var (element, style) in new[]
        {
            ("Grid", "PodWinPageLayoutStyle"), ("Grid", "PodWinCommandLayoutStyle"),
            ("TextBlock", "PodWinTitleStyle"), ("TextBlock", "PodWinDescriptionStyle"),
            ("TextBlock", "PodWinCaptionStyle"),
        })
            Consumes("MainWindow.xaml", element, style);
        Consumes("ContainersPage.xaml", "Grid", "PodWinCommandLayoutStyle");
        Consumes("ContainersPage.xaml", "Border", "PodWinCardStyle");
        foreach (var (style, background) in new[]
        {
            ("PodWinStateRunningPillStyle", "SystemFillColorSuccessBackgroundBrush"),
            ("PodWinStateAttentionPillStyle", "SystemFillColorCautionBackgroundBrush"),
            ("PodWinStateNeutralPillStyle", "SystemFillColorNeutralBackgroundBrush"),
        })
        {
            Assert.Equal("{StaticResource PodWinContainerStatePillStyle}",
                (string?)Style(style).Attribute("BasedOn"));
            Assert.Equal($"{{ThemeResource {background}}}", Setter(style, "Background"));
            Consumes("ContainersPage.xaml", "Border", style);
        }
        foreach (var page in new[] { "Containers", "Images" })
            Consumes(page + "Page.xaml", "Grid", "PodWinInventoryLayoutStyle");
        Consumes("SettingsPage.xaml", "StackPanel", "PodWinReadingLayoutStyle");
        foreach (var (element, style) in new[]
        {
            ("StackPanel", "PodWinSettingsGroupStyle"), ("Grid", "PodWinSettingsCardLayoutStyle"),
            ("TextBlock", "PodWinSettingsHeaderStyle"), ("FontIcon", "PodWinSettingsIconStyle"),
        })
            Consumes("SettingsPage.xaml", element, style);
    }

    [Fact]
    public void VolumeActionsAndDetailsUseSharedLayoutTokens()
    {
        Assert.Equal("128", Style("PodWinVolumeActionsColumnMinWidth").Value.Trim());
        Assert.Equal("Auto", Style("PodWinVolumeActionsColumnWidth").Value.Trim());
        Assert.Equal("0,0,0,16", Style("PodWinVolumeDetailsScrollContentPadding").Value.Trim());

        var page = Read("VolumesPage.xaml");
        var columns = page.Descendants().Where(element =>
            element.Name.LocalName == "ColumnDefinition" &&
            (string?)element.Attribute("Width") == "{StaticResource PodWinVolumeActionsColumnWidth}")
            .ToArray();
        Assert.Equal(2, columns.Length);
        Assert.All(columns, column => Assert.Equal(
            "{StaticResource PodWinVolumeActionsColumnMinWidth}", (string?)column.Attribute("MinWidth")));

        var dialog = Read("VolumeDetailsDialog.xaml");
        var content = dialog.Descendants().Single(element =>
            (string?)element.Attribute("Padding") ==
                "{StaticResource PodWinVolumeDetailsScrollContentPadding}");
        Assert.Equal("StackPanel", content.Name.LocalName);
    }

    [Fact]
    public void PageLayoutFillsALeftAnchoredColumnAndUsesTheSharedPagePadding()
    {
        Assert.Equal("24,16,24,24", Style("PodWinPagePadding").Value);
        Assert.Equal("1728", Style("PodWinShellMaxWidth").Value);
        Assert.Equal("1072", Style("PodWinReadingMaxWidth").Value);
        Assert.Equal("{StaticResource PodWinPagePadding}", Setter("PodWinPageLayoutStyle", "Padding"));
        Assert.Equal("Stretch", Setter("PodWinPageLayoutStyle", "HorizontalAlignment"));
        Assert.DoesNotContain(Style("PodWinPageLayoutStyle").Elements(),
            setter => (string?)setter.Attribute("Property") == "MaxWidth");
        Assert.Equal("Stretch", Setter("PodWinReadingLayoutStyle", "HorizontalAlignment"));
        Assert.DoesNotContain(Style("PodWinReadingLayoutStyle").Elements(),
            setter => (string?)setter.Attribute("Property") == "MaxWidth");

        var layout = Read("MainWindow.xaml").Descendants().Single(element =>
            (string?)element.Attribute("Style") == "{StaticResource PodWinPageLayoutStyle}");
        var column = Assert.Single(Assert.Single(layout.Parent!.Elements(),
            element => element.Name.LocalName == "Grid.ColumnDefinitions").Elements());
        Assert.Equal("*", (string?)column.Attribute("Width"));
        Assert.Equal("{StaticResource PodWinShellMaxWidth}", (string?)column.Attribute("MaxWidth"));
    }

    [Fact]
    public void AboutHeaderUsesGeneratedThirtyTwoDipIconWithoutANestedCard()
    {
        Assert.Equal("32", Style("PodWinAboutIconSize").Value);
        var about = Read("AboutSection.xaml");
        Assert.Equal("StackPanel", Assert.Single(about.Elements()).Name.LocalName);
        Assert.DoesNotContain(about.Descendants(), element =>
            (string?)element.Attribute("Style") == "{StaticResource PodWinCardStyle}");
        var image = Assert.Single(about.Descendants(), element => element.Name.LocalName == "Image");
        Assert.Equal("ms-appx:///Assets/AboutIcon.png", (string?)image.Attribute("Source"));
        Assert.Equal("{StaticResource PodWinAboutIconSize}", (string?)image.Attribute("Width"));
        Assert.Equal("{StaticResource PodWinAboutIconSize}", (string?)image.Attribute("Height"));
        Assert.Equal("Raw", (string?)image.Attribute("AutomationProperties.AccessibilityView"));
        Assert.Contains("math.ceil(32 * scale / 100)",
            SourceTree.Read(@"tools\Generate-Branding.py"), StringComparison.Ordinal);

        var assets = Path.Combine(SourceTree.Root(), "src", "PodWin.App", "Assets");
        foreach (var (scale, expectedSize) in new[]
        {
            (100, 32), (125, 40), (150, 48), (200, 64), (250, 80), (300, 96), (400, 128)
        })
        {
            var path = Path.Combine(assets, $"AboutIcon.scale-{scale}.png");
            var header = File.ReadAllBytes(path).AsSpan(0, 24);
            Assert.True(header[..8].SequenceEqual(
                new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }), path);
            Assert.Equal(expectedSize, BinaryPrimitives.ReadInt32BigEndian(header[16..20]));
            Assert.Equal(expectedSize, BinaryPrimitives.ReadInt32BigEndian(header[20..24]));
        }
    }

    // Windows Settings pattern: stacked by default, with one described row per card at the wide breakpoint.
    [Fact]
    public void SettingsPagePutsEachSettingInOneDescribedCard()
    {
        static bool Styled(XElement element, string style) =>
            (string?)element.Attribute("Style") == $"{{StaticResource {style}}}";
        var strings = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Localization", "Resources.resw"))
            .Root!.Elements("data").Select(data => (string)data.Attribute("name")!).ToHashSet(StringComparer.Ordinal);
        var page = Read("SettingsPage.xaml");
        var cards = page.Descendants().Where(e => e.Name.LocalName == "Border" && Styled(e, "PodWinCardStyle")).ToArray();
        var controls = page.Descendants().Where(e =>
            e.Name.LocalName is "AutoSuggestBox" or "ComboBox" or "NumberBox" or "Button").ToArray();
        Assert.NotEmpty(controls);
        var wide = page.Descendants().Single(e => e.Name.LocalName == "VisualState"
            && (string?)e.Attribute(xaml + "Name") == "WideSettingsCards");
        Assert.Equal("1008", (string?)wide.Descendants().Single(e => e.Name.LocalName == "AdaptiveTrigger")
            .Attribute("MinWindowWidth"));
        var setters = wide.Descendants().Where(e => e.Name.LocalName == "Setter")
            .ToDictionary(e => (string)e.Attribute("Target")!, e => (string?)e.Attribute("Value"));

        foreach (var card in cards)
        {
            var texts = card.Descendants().Where(e => e.Name.LocalName == "TextBlock").ToArray();
            var header = Assert.Single(texts, text => Styled(text, "PodWinSettingsHeaderStyle"));
            Assert.Same(texts[0], header);
            Assert.Contains(texts, text => Styled(text, "PodWinCaptionStyle"));
            Assert.All(texts.Skip(1), text => Assert.True(Styled(text, "PodWinCaptionStyle")));
            var owned = controls.Where(control => control.Ancestors().Contains(card)).ToArray();
            if ((string?)card.Attribute(xaml + "Name") == "SandboxDestinationsCard")
            {
                // The input, Add, Remove, the choose button of a preset row and the review button of the changed-list notice.
                Assert.Equal(5, owned.Length);
                continue;
            }
            Assert.True(owned.Length <= 1);
            if (owned.Length == 0)
                continue;
            var layout = Assert.Single(card.Elements());
            Assert.True(Styled(layout, "PodWinSettingsCardLayoutStyle"));
            Assert.Equal("Auto,Auto", (string?)layout.Attribute("RowDefinitions"));
            Assert.Equal("*,Auto", (string?)layout.Attribute("ColumnDefinitions"));
            Assert.Same(layout, owned[0].Parent);
            Assert.Equal("1", (string?)owned[0].Attribute("Grid.Row"));
            Assert.Equal("0", (string?)owned[0].Attribute("Grid.Column"));
            Assert.Equal("Left", (string?)owned[0].Attribute("HorizontalAlignment"));
            Assert.Null(header.Parent!.Attribute("Grid.Row"));
            Assert.Null(owned[0].Attribute("Width"));
            Assert.DoesNotContain((string?)owned[0].Attribute(xaml + "Uid") + ".Header", strings);

            var name = (string)owned[0].Attribute(xaml + "Name")!;
            Assert.Equal("0", setters[$"{name}.(Grid.Row)"]);
            Assert.Equal("1", setters[$"{name}.(Grid.Column)"]);
            Assert.Equal("Right", setters[$"{name}.HorizontalAlignment"]);
        }
        Assert.All(controls, control => Assert.Contains(control.Ancestors(), cards.Contains));
        Assert.Equal(15, setters.Count);
        var destinationCard = Assert.Single(cards,
            card => (string?)card.Attribute(xaml + "Name") == "SandboxDestinationsCard");
        Assert.All(controls.Where(control => !control.Ancestors().Contains(destinationCard)), control =>
        {
            var name = (string)control.Attribute(xaml + "Name")!;
            Assert.Contains($"{name}.(Grid.Row)", setters.Keys);
            Assert.Contains($"{name}.(Grid.Column)", setters.Keys);
            Assert.Contains($"{name}.HorizontalAlignment", setters.Keys);
        });
        Assert.Contains(page.Descendants().Where(e => e.Name.LocalName == "TextBlock"),
            text => (string?)text.Attribute(xaml + "Uid") == "AgentSandboxSettingsDefaultsNote"
                && Styled(text, "PodWinCaptionStyle"));
    }

    // The Distribution sections use the same card: header and description beside the primary control, then status,
    // notices and step actions below. The Settings group title names them, so they carry no section title.
    [Theory]
    [InlineData("DirectUpdates", "UpdatesSection.xaml", "StackPanel")]
    [InlineData(@"DirectStartup\Views", "StartupSection.xaml", "ToggleSwitch")]
    [InlineData("StoreStartup", "LaunchAtSignInSection.xaml", "ToggleSwitch")]
    public void DistributionSectionIsOneDescribedCard(string folder, string file, string primary)
    {
        static bool Styled(XElement element, string style) =>
            (string?)element.Attribute("Style") == $"{{StaticResource {style}}}";
        var card = Assert.Single(Read(Path.Combine(folder, file)).Elements());
        Assert.Equal("Border", card.Name.LocalName);
        Assert.True(Styled(card, "PodWinCardStyle"));
        var layout = Assert.Single(card.Elements()).Elements().First();
        Assert.True(Styled(layout, "PodWinSettingsCardLayoutStyle"));
        Assert.Equal(["*", "Auto"], layout.Elements().Single(e => e.Name.LocalName == "Grid.ColumnDefinitions")
            .Elements().Select(column => (string?)column.Attribute("Width")));
        var texts = card.Descendants().Where(e => e.Name.LocalName == "TextBlock").ToArray();
        var header = Assert.Single(texts, text => Styled(text, "PodWinSettingsHeaderStyle"));
        Assert.Same(texts[0], header);
        Assert.Same(layout, header.Parent!.Parent);
        Assert.Null(header.Parent.Attribute("Grid.Column"));
        Assert.Same(header.Parent, texts[1].Parent);
        Assert.True(Styled(texts[1], "PodWinCaptionStyle"));
        var control = Assert.Single(layout.Elements(), e => e.Name.LocalName != "Grid.ColumnDefinitions" && e != header.Parent);
        Assert.Equal(primary, control.Name.LocalName);
        Assert.Equal("1", (string?)control.Attribute("Grid.Column"));
        if (primary == "StackPanel")
        {
            Assert.Equal("Horizontal", (string?)control.Attribute("Orientation"));
            Assert.Contains(control.Elements(), element => element.Name.LocalName == "Button");
        }
        if (primary == "ToggleSwitch")
        {
            Assert.Equal((string?)header.Attribute("Text"), (string?)control.Attribute("AutomationProperties.Name"));
            // The default 154-epx MinWidth leaves blank space after the On/Off text, so the switch and its text
            // would stop short of the right edge the other cards' controls share.
            Assert.Equal("0", (string?)control.Attribute("MinWidth"));
        }
        Assert.DoesNotContain(card.Descendants(), e => Styled(e, "PodWinSectionTitleStyle"));
    }

    // The Store channel has no update action, so its Distribution card is text only: a header and a description.
    [Fact]
    public void StoreUpdatesCardIsAHeaderAndDescriptionWithoutControls()
    {
        static bool Styled(XElement element, string style) =>
            (string?)element.Attribute("Style") == $"{{StaticResource {style}}}";
        var card = Assert.Single(Read(Path.Combine("StoreUpdates", "StoreUpdatesCard.xaml")).Elements());
        Assert.Equal("Border", card.Name.LocalName);
        Assert.True(Styled(card, "PodWinCardStyle"));
        var panel = Assert.Single(card.Elements());
        Assert.Equal("StackPanel", panel.Name.LocalName);
        var texts = panel.Elements().ToArray();
        Assert.Equal(["TextBlock", "TextBlock"], texts.Select(text => text.Name.LocalName));
        Assert.True(Styled(texts[0], "PodWinSettingsHeaderStyle"));
        Assert.True(Styled(texts[1], "PodWinCaptionStyle"));
        Assert.Equal(["StoreUpdatesHeader", "StoreUpdatesDescription"], texts.Select(text => (string?)text.Attribute(xaml + "Uid")));
    }

    // ContentControl left-aligns its content by default, so a hosted section card would shrink to its text and
    // break the right edge the page's own cards share.
    [Fact]
    public void SettingsSectionHostsStretchTheirCardsToTheReadingColumn()
    {
        var hosts = Read("SettingsPage.xaml").Descendants().Where(e => e.Name.LocalName == "ContentControl").ToArray();
        Assert.Equal(["DistributionContent", "StartupContent", "AboutContent"],
            hosts.Select(host => (string?)host.Attribute(xaml + "Name")));
        Assert.All(hosts, host => Assert.Equal("Stretch", (string?)host.Attribute("HorizontalContentAlignment")));
    }

    private static void AssertThemeNative(string file)
    {
        string[] colors = ["Background", "Foreground", "BorderBrush", "Fill", "Stroke", "Color"];
        foreach (var element in XElement.Load(file).DescendantsAndSelf())
        {
            Assert.DoesNotContain(element.Name.LocalName, paletteElements);
            Assert.Null(element.Attribute("RequestedTheme"));
            foreach (var attribute in element.Attributes().Where(a => colors.Contains(a.Name.LocalName)))
                Assert.StartsWith("{ThemeResource ", attribute.Value);
            if (element.Name.LocalName == "Setter" && colors.Contains((string?)element.Attribute("Property") ?? ""))
                Assert.StartsWith("{ThemeResource ", (string?)element.Attribute("Value") ?? "");
        }
    }

    [Fact]
    public void XamlUsesThemeNativeColorsWithoutCustomPaletteOrForcedTheme()
    {
        foreach (var file in Directory.EnumerateFiles(source, "*.xaml", SearchOption.AllDirectories))
            AssertThemeNative(file);
    }

    [Fact]
    public void SubfolderXamlUsesThemeResourcesOnly()
    {
        var files = Directory.EnumerateFiles(source, "*.xaml", SearchOption.AllDirectories)
            .Where(file => Path.GetDirectoryName(file) != source && !file.EndsWith(Path.Combine("Styles", Path.GetFileName(file)), StringComparison.Ordinal))
            .Select(file => Path.GetFileName(file)).Order().ToArray();
        Assert.Equal(["ContainerStatePill.xaml", "EmptyStateView.xaml", "LaunchAtSignInSection.xaml", "OutcomeBar.xaml", "PropertyGridControl.xaml", "StartupSection.xaml", "StorageCard.xaml", "StoreUpdatesCard.xaml", "UpdatesSection.xaml", "UsageChart.xaml"], files);
        foreach (var file in Directory.EnumerateFiles(source, "*.xaml", SearchOption.AllDirectories)
            .Where(file => Path.GetFileName(file) is "ContainerStatePill.xaml" or "EmptyStateView.xaml" or "LaunchAtSignInSection.xaml" or "StartupSection.xaml"
                or "OutcomeBar.xaml" or "PropertyGridControl.xaml" or "StorageCard.xaml" or "StoreUpdatesCard.xaml" or "UpdatesSection.xaml" or "UsageChart.xaml"))
            AssertThemeNative(file);
    }

    [Fact]
    public void AgentSandboxesPageUsesSpacingTokensNotLiteralMargins()
    {
        var page = Read("AgentSandboxesPage.xaml");
        var margins = page.Descendants()
            .Where(e => e.Name.LocalName == "Border" && e.Attribute("Margin") is not null
                && e.Ancestors().Any(a => a.Name.LocalName == "DataTemplate"))
            .Select(e => (string?)e.Attribute("Margin"));
        Assert.NotEmpty(margins);
        Assert.All(margins, value => Assert.Equal("{StaticResource PodWinListItemSpacing}", value));
        Assert.All(page.DescendantsAndSelf().Select(e => (string?)e.Attribute("Margin")).Where(v => v is not null),
            value => Assert.StartsWith("{StaticResource ", value));
        Assert.NotNull(Style("PodWinListItemSpacing"));
    }

    [Fact]
    public void ContainerStateDotStylesAreThemeAware()
    {
        string[] keys = ["PodWinStateRunningDotStyle", "PodWinStateAttentionDotStyle", "PodWinStateNeutralDotStyle"];
        var page = Read("ContainersPage.xaml");
        foreach (var key in keys)
        {
            Assert.Equal("Ellipse", (string?)Style(key).Attribute("TargetType"));
            // A ThemeResource brush only: a hex or named color literal would fail this pattern.
            Assert.Matches(@"^\{ThemeResource \w+Brush\}$", Setter(key, "Fill")!);
            Assert.Contains(page.Descendants(), e => e.Name.LocalName == "Ellipse"
                && (string?)e.Attribute("Style") == $"{{StaticResource {key}}}");
        }
    }

    [Fact]
    public void ContainerStatePillsUseTokenizedHuggingCapsulesAroundTheirLabels()
    {
        Assert.Equal("8,2", Style("PodWinStatePillPadding").Value.Trim());
        Assert.Equal("4", Style("PodWinStatePillCornerRadius").Value.Trim());
        Assert.Equal("24", Style("PodWinStatePillMinHeight").Value.Trim());
        Assert.Equal("{StaticResource PodWinPillStyle}",
            (string?)Style("PodWinContainerStatePillStyle").Attribute("BasedOn"));
        Assert.Equal("Left", Setter("PodWinContainerStatePillStyle", "HorizontalAlignment"));
        Assert.Equal("{StaticResource PodWinStatePillPadding}",
            Setter("PodWinContainerStatePillStyle", "Padding"));
        Assert.Equal("{StaticResource PodWinStatePillCornerRadius}",
            Setter("PodWinContainerStatePillStyle", "CornerRadius"));
        Assert.Equal("{StaticResource PodWinStatePillMinHeight}",
            Setter("PodWinContainerStatePillStyle", "MinHeight"));

        var control = Read(Path.Combine("Controls", "ContainerStatePill.xaml"));
        var borders = control.Descendants().Where(element => element.Name.LocalName == "Border").ToArray();
        Assert.Equal(3, borders.Length);
        Assert.All(borders, border =>
        {
            var label = Assert.Single(border.Elements());
            Assert.Equal("TextBlock", label.Name.LocalName);
            Assert.Equal("{x:Bind State, Mode=OneWay}", (string?)label.Attribute("Text"));
            Assert.Null(label.Attribute("Margin"));
        });
    }

    [Fact]
    public void ContentHuggingPillBordersAlwaysOwnTheirContent()
    {
        var styleParents = Resources.Elements()
            .Where(element => element.Name.LocalName == "Style")
            .Select(element => new
            {
                Key = (string?)element.Attribute(xaml + "Key"),
                Parent = StaticResourceKey((string?)element.Attribute("BasedOn"))
            })
            .Where(style => style.Key is not null)
            .ToDictionary(style => style.Key!, style => style.Parent);
        var violations = Directory.EnumerateFiles(source, "*.xaml", SearchOption.AllDirectories)
            .SelectMany(file => XElement.Load(file).DescendantsAndSelf()
                .Where(element => element.Name.LocalName == "Border" &&
                    !element.Elements().Any() &&
                    HugsContainerState(StaticResourceKey((string?)element.Attribute("Style")), styleParents))
                .Select(element =>
                    $"{Path.GetRelativePath(source, file)}:{(string?)element.Attribute("Style")}"));

        Assert.Empty(violations);
    }

    private static string? StaticResourceKey(string? value)
    {
        const string prefix = "{StaticResource ";
        return value is not null &&
               value.StartsWith(prefix, StringComparison.Ordinal) &&
               value.EndsWith('}')
            ? value[prefix.Length..^1]
            : null;
    }

    private static bool HugsContainerState(string? style, Dictionary<string, string?> styleParents)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        while (style is not null && visited.Add(style))
        {
            if (style == "PodWinContainerStatePillStyle")
                return true;
            styleParents.TryGetValue(style, out style);
        }
        return false;
    }

    [Fact]
    public void AgentSandboxesUsesTheSharedMonospaceFontForTheEndpoint()
    {
        Assert.Equal("Cascadia Mono, Consolas", Style("PodWinMonospaceFont").Value);
        var endpoint = Assert.Single(Read("AgentSandboxesPage.xaml").Descendants(), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "AgentMcpEndpoint");
        Assert.Equal("{StaticResource PodWinMonospaceFont}", (string?)endpoint.Attribute("FontFamily"));
    }

    [Fact]
    public void AgentSandboxPillsUseSemanticThemeResources()
    {
        foreach (var (key, background) in new[]
        {
        ("PodWinStateRunningPillStyle", "SystemFillColorSuccessBackgroundBrush"),
        ("PodWinStateAttentionPillStyle", "SystemFillColorCautionBackgroundBrush")
        })
        {
        Assert.Equal("{StaticResource PodWinContainerStatePillStyle}",
            (string?)Style(key).Attribute("BasedOn"));
        Assert.Equal("{ThemeResource " + background + "}", Setter(key, "Background"));
        }
        Assert.Equal("{StaticResource CaptionTextBlockStyle}",
        (string?)Style("PodWinSemanticPillTextStyle").Attribute("BasedOn"));
        Assert.Equal("{ThemeResource TextFillColorPrimaryBrush}",
        Setter("PodWinSemanticPillTextStyle", "Foreground"));
    }

    [Fact]
    public void CriticalButtonForegroundOverridesStateColorsButNotHighContrastOrDisabled()
    {
        var resources = Read(Path.Combine("Styles", "CriticalButtonResources.xaml"));
        var dictionaries = resources.Elements().Single(element =>
        element.Name.LocalName == "ResourceDictionary.ThemeDictionaries").Elements()
        .ToDictionary(element => (string)element.Attribute(xaml + "Key")!);
        foreach (var theme in new[] { "Default", "Light" })
        {
        var dictionary = dictionaries[theme]!;
        foreach (var key in new[] { "ButtonForeground", "ButtonForegroundPointerOver", "ButtonForegroundPressed" })
        {
            var resource = Assert.Single(dictionary.Elements(), element =>
                (string?)element.Attribute(xaml + "Key") == key);
            Assert.Equal("SystemFillColorCriticalBrush", (string?)resource.Attribute("ResourceKey"));
        }
        Assert.DoesNotContain(dictionary.Elements(), element =>
            (string?)element.Attribute(xaml + "Key") == "ButtonForegroundDisabled");
        }
        var highContrast = dictionaries["HighContrast"]!;
        Assert.All(highContrast.Elements(), element =>
        Assert.DoesNotContain("Critical", (string?)element.Attribute("ResourceKey"), StringComparison.Ordinal));
        Assert.Equal("SystemColorButtonTextColorBrush",
        (string?)Assert.Single(highContrast.Elements(), element =>
            (string?)element.Attribute(xaml + "Key") == "ButtonForeground").Attribute("ResourceKey"));
        Assert.Equal("{StaticResource DefaultButtonStyle}",
        (string?)Style("PodWinStopOnlyButtonStyle").Attribute("BasedOn"));
    }

    [Fact]
    public void StatusGlyphsShareOneStyle()
    {
        Assert.Equal("FontIcon", (string?)Style("PodWinStatusGlyphStyle").Attribute("TargetType"));
        Assert.Equal("Segoe Fluent Icons", Setter("PodWinStatusGlyphStyle", "FontFamily"));
        Assert.Equal("24", Setter("PodWinStatusGlyphStyle", "FontSize"));
        Assert.Equal("{ThemeResource TextFillColorSecondaryBrush}", Setter("PodWinStatusGlyphStyle", "Foreground"));
        Assert.Equal("FontIcon", (string?)Style("PodWinCautionStatusGlyphStyle").Attribute("TargetType"));
        Assert.Equal("{StaticResource PodWinStatusGlyphStyle}",
            (string?)Style("PodWinCautionStatusGlyphStyle").Attribute("BasedOn"));
        Assert.Equal("{ThemeResource SystemFillColorCautionBrush}",
            Setter("PodWinCautionStatusGlyphStyle", "Foreground"));
        foreach (var page in new[] { "NetworksPage.xaml", "VolumesPage.xaml" })
        {
            Assert.DoesNotContain(Read(page).Descendants().Where(e => e.Name.LocalName == "FontIcon"), e =>
                e.Attribute("FontSize") is not null || e.Attribute("Foreground") is not null);
        }
        Assert.Contains(Read("VolumesPage.xaml").Descendants().Where(e => e.Name.LocalName == "FontIcon"),
            glyph => (string?)glyph.Attribute("Style") ==
                "{StaticResource PodWinCautionStatusGlyphStyle}");
    }
}

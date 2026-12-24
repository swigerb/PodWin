using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class VolumeUiContractTests
{
    private static readonly XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Fact]
    public void ProductionPageHasStableBoundedReadOnlyAutomationAndBindings()
    {
        var page = Load("VolumesPage.xaml");
        Assert.Empty(VolumePageErrors(page));

        var list = Assert.Single(page.Descendants(presentation + "ListView"));
        Assert.Equal("VolumeInventory", (string?)list.Attribute("AutomationProperties.AutomationId"));
        Assert.Equal("VolumesList", (string?)list.Attribute(xaml + "Uid"));
        Assert.Equal("Single", (string?)list.Attribute("SelectionMode"));
        Assert.Equal("{x:Bind ViewModel.IsListVisible, Mode=OneWay}",
            (string?)list.Parent!.Attribute("Visibility"));
        var remove = Assert.Single(page.Descendants(), element =>
            element.Name.LocalName == "MenuFlyoutItem" &&
            (string?)element.Attribute(xaml + "Uid") == "VolumesRowDelete");
        Assert.Equal("Delete_Click", (string?)remove.Attribute("Click"));
        Assert.DoesNotContain(page.Descendants(), element =>
            element.Name.LocalName is "Button" or "MenuFlyoutItem" &&
            new[] { "Prune_Click", "Remove_Click" }
                .Contains((string?)element.Attribute("Click"), StringComparer.Ordinal));
        var create = Assert.Single(page.Descendants(presentation + "Button"), element =>
            (string?)element.Attribute("Click") == "CreateVolume_Click");
        Assert.Equal("VolumesCreate", (string?)create.Attribute(xaml + "Uid"));
        Assert.Equal("VolumesCreateButton", (string?)create.Attribute("AutomationProperties.AutomationId"));
        Assert.Equal("{x:Bind ViewModel.CanCreate, Mode=OneWay}", (string?)create.Attribute("IsEnabled"));
        Assert.Equal("VolumesToolbar", (string?)create.Parent!.Attribute(xaml + "Name"));
    }

    [Fact]
    public void MissingPageReadyAutomationIdIsARejectedMutation()
    {
        var page = Load("VolumesPage.xaml");
        Assert.Empty(VolumePageErrors(page));
        page.Root!.DescendantsAndSelf()
            .Single(element =>
                (string?)element.Attribute("AutomationProperties.AutomationId") == "VolumesPageReady")
            .Attribute("AutomationProperties.AutomationId")!.Remove();

        Assert.Contains("VolumesPageReady", VolumePageErrors(page));
    }

    [Fact]
    public void NavigationIsBoundedAndDoesNotReadWithoutExplicitRefresh()
    {
        var code = SourceTree.Read(@"src\PodWin.App\VolumesPage.xaml.cs")
            .ReplaceLineEndings("\n");
        Assert.Contains("BoundedViewport.Attach(VolumesControlsViewport, VolumesLayout);", code);
        Assert.Contains("RefreshFocusReturn.Attach(RefreshButton);", code);
        var refreshClick = MethodBody(code, "private async void Refresh_Click(object sender, RoutedEventArgs e)");
        Assert.Contains("target.UpdateLayout();", refreshClick);
        var markup = XDocument.Load(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "VolumesPage.xaml"));
        var list = Assert.Single(markup.Descendants(presentation + "ListView"),
            element => (string?)element.Attribute(xaml + "Name") == "VolumeList");
        Assert.Equal("True", (string?)list.Attribute("IsTabStop"));
        var navigation = MethodBody(code, "protected override void OnNavigatedTo(NavigationEventArgs e)");
        Assert.DoesNotContain("RefreshVolumesAsync", navigation);
        Assert.DoesNotContain("ReadInventory", navigation);
        Assert.Contains("private async void Refresh_Click", code);

        var shell = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs").ReplaceLineEndings("\n");
        var refresh = MethodBody(shell, "private async Task RefreshVolumesAsync()");
        var guard = refresh.IndexOf("connectedSession is not", StringComparison.Ordinal);
        var read = refresh.IndexOf("ReadVolumesAsync(session, token)", StringComparison.Ordinal);
        Assert.True(guard >= 0 && read > guard);
    }

    [Fact]
    public void ClearConnectionResetsTheVolumeSnapshot()
    {
        var shell = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs")
            .ReplaceLineEndings("\n");
        var apply = MethodBody(shell, "private void ApplyInventory(Inventory snapshot)");
        var clear = MethodBody(shell, "private void ClearConnection()");

        Assert.Contains("viewModel.Volumes.SetSessionConnected(true, connectedSession);", apply);
        Assert.Contains("viewModel.Volumes.SetSessionConnected(false);", clear);
    }

    [Fact]
    public void ConnectionServiceMapsVolumeReadsToTheReviewedCliGates()
    {
        var source = SourceTree.Read(@"src\PodWin.Presentation\ConnectionService.cs")
            .ReplaceLineEndings("\n");
        var list = MethodBody(source,
            "public async Task<IReadOnlyList<VolumeSummary>> ReadVolumesAsync(");
        var inspect = MethodBody(source,
            "public async Task<VolumeInspect> ReadVolumeInspectAsync(");

        Assert.Contains("RuntimeOperation.Inventory", list);
        Assert.Contains("client.ReadVolumesAsync", list);
        Assert.Contains("RuntimeOperation.Inspect", inspect);
        Assert.Contains("client.InspectVolumeAsync", inspect);
    }

    [Fact]
    public void DetailsDialogHasStableControlsAndOnlyBindsProjectedRedactedFields()
    {
        var dialog = Load("VolumeDetailsDialog.xaml");
        foreach (var id in new[]
        {
            "VolumeDetailsHeaderName", "VolumeDetailsHeaderBadge", "VolumeDetailsHeaderClose",
            "VolumeDetailsStatus", "VolumeDetailsReveal", "VolumeDetailsOverview",
            "VolumeDetailsOptions", "VolumeDetailsLabels", "VolumeDetailsInspectStatus"
        })
        {
            Assert.Single(dialog.Descendants(), element =>
                (string?)element.Attribute("AutomationProperties.AutomationId") == id);
        }
        Assert.DoesNotContain(dialog.Descendants().Attributes(),
            attribute => attribute.Value.Contains("Inspect.Options", StringComparison.Ordinal) ||
                attribute.Value.Contains("Inspect.Labels", StringComparison.Ordinal) ||
                attribute.Value.Contains("Inspect.Status", StringComparison.Ordinal));
        var code = SourceTree.Read(@"src\PodWin.App\VolumeDetailsDialog.xaml.cs");
        Assert.Contains(
            "new DialogViewport(this, DialogBody, DialogHeader, null, DialogSectionsRow)",
            code);
        Assert.Contains("ViewModel.Discard()", code);
    }

    [Fact]
    public void ActionsCellGivesDetailsAndMoreTheirDesiredWidths()
    {
        var page = Load("VolumesPage.xaml");
        var actionCell = Assert.Single(page.Descendants(), element =>
            (string?)element.Attribute(xaml + "Uid") == "VolumesRowActionsCell");
        var columns = Assert.Single(actionCell.Elements(), element =>
            element.Name.LocalName == "Grid.ColumnDefinitions").Elements().ToArray();
        Assert.Equal(["Auto", "*", "Auto"], columns.Select(column => (string?)column.Attribute("Width")));
        Assert.All(actionCell.Descendants(presentation + "Button"),
            button => Assert.Null(button.Attribute("Width")));
        var details = Assert.Single(actionCell.Descendants(presentation + "Button"), button =>
            (string?)button.Attribute(xaml + "Uid") == "VolumesRowDetails");
        Assert.Equal("RowDetails_Click", (string?)details.Attribute("Click"));
        Assert.Equal("{x:Bind DetailsAccessibleName}", (string?)details.Attribute("AutomationProperties.Name"));
    }

    [Fact]
    public void DetailsDeleteUsesLocalizedCriticalIconContentAndSafeBindings()
    {
        var dialog = Load("VolumeDetailsDialog.xaml");
        var button = Assert.Single(dialog.Descendants(presentation + "Button"), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "VolumeDetailsDelete");
        Assert.Equal("Delete_Click", (string?)button.Attribute("Click"));
        Assert.Equal("{x:Bind ViewModel.CanDelete}", (string?)button.Attribute("IsEnabled"));
        Assert.Null(button.Attribute("Content"));
        Assert.Contains(button.Descendants(), element =>
            element.Name.LocalName == "ResourceDictionary" &&
            (string?)element.Attribute("Source") == "Styles/CriticalButtonResources.xaml");
        var criticalButtons = DiscoverCriticalButtons();
        Assert.Equal(
            [
                "AgentSandboxesRetainedRemoveSelected", "AgentSandboxKill", "RetainedSandboxRemove", "TerminateOwnedSessionButton",
                "VolumeDetailsDelete"
            ],
            criticalButtons.Select(item => item.Identity).Order().ToArray());
        var appStyles = CriticalButtonStyles();
        foreach (var item in criticalButtons)
        {
            var styleProperty = item.Button.Element(presentation + "Button.Style");
            Assert.True(styleProperty is null,
                $"{item.File}: {item.Identity} uses a Button.Style property element.");
            var style = (string?)item.Button.Attribute("Style");
            if (style is null)
                continue;

            Assert.True(TryResourceKey(style, out var key),
                $"{item.File}: {item.Identity} uses unsupported Style value {style}.");
            Assert.True(StyleReachesDefaultButton(key, appStyles, []),
                $"{item.File}: {item.Identity} uses style {key}, which does not resolve to DefaultButtonStyle.");
        }
        var glyph = Assert.Single(button.Descendants(), element =>
            element.Name.LocalName == "FontIcon");
        Assert.Equal("\uE74D", glyph.Attribute("Glyph")?.Value);
        Assert.Equal("Raw", (string?)glyph.Attribute("AutomationProperties.AccessibilityView"));
        var label = Assert.Single(button.Descendants(), element =>
            (string?)element.Attribute(xaml + "Uid") == "VolumeDetailsDeleteLabel");
        Assert.Equal("TextBlock", label.Name.LocalName);

        foreach (var locale in new[] { "en-US", "es-ES", "fr-FR", "ja-JP", "de-DE" })
        {
            var values = XDocument.Load(Path.Combine(
                    SourceTree.Root(), "src", "PodWin.App", "Strings", locale, "Resources.resw"))
                .Root!.Elements("data")
                .ToDictionary(data => (string)data.Attribute("name")!, data => (string)data.Element("value")!);
            Assert.False(string.IsNullOrWhiteSpace(values["VolumeDetailsDeleteLabel.Text"]));
            var name = values["VolumeDetailsDelete.AutomationProperties.Name"];
            Assert.False(string.IsNullOrWhiteSpace(name));
            Assert.Contains(values["VolumeDetailsDeleteLabel.Text"], name, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void DetailsDialogReflectsRevealStateAndUsesThePropertyGrid()
    {
        var dialog = Load("VolumeDetailsDialog.xaml");
        var overview = Assert.Single(dialog.Descendants(), element =>
            element.Name.LocalName == "PropertyGridControl" &&
            (string?)element.Attribute("AutomationProperties.AutomationId") == "VolumeDetailsOverview");
        Assert.Equal("{x:Bind ViewModel.OverviewRows, Mode=OneWay}",
            (string?)overview.Attribute("ItemsSource"));

        var notice = Assert.Single(dialog.Descendants(), element =>
            (string?)element.Attribute(xaml + "Uid") == "VolumeDetailsSensitiveNotice");
        Assert.Equal("{x:Bind ViewModel.IsSensitiveNoticeVisible, Mode=OneWay}",
            (string?)notice.Attribute("Visibility"));
        var reveal = Assert.Single(dialog.Descendants(), element =>
            (string?)element.Attribute(xaml + "Uid") == "VolumeDetailsReveal");
        Assert.Equal("{x:Bind ViewModel.RevealAccessibleName, Mode=OneWay}",
            (string?)reveal.Attribute("AutomationProperties.Name"));
        Assert.All(new[]
        {
            ("VolumeDetailsRevealLockGlyph", "{x:Bind ViewModel.IsSensitiveNoticeVisible, Mode=OneWay}"),
            ("VolumeDetailsRevealCheckGlyph", "{x:Bind ViewModel.ValuesRevealed, Mode=OneWay}")
        }, expected =>
        {
            var glyph = Assert.Single(dialog.Descendants(), element =>
                (string?)element.Attribute("AutomationProperties.AutomationId") == expected.Item1);
            Assert.Equal(expected.Item2, (string?)glyph.Attribute("Visibility"));
            Assert.Equal("Raw", (string?)glyph.Attribute("AutomationProperties.AccessibilityView"));
        });

        var valueGrids = dialog.Descendants().Where(element =>
            element.Name.LocalName == "PropertyGridControl" &&
            (string?)element.Attribute("AutomationIdPrefix") is
                "VolumeDetailsOptions" or "VolumeDetailsLabels" or "VolumeDetailsInspectStatus")
            .ToArray();
        Assert.Equal(3, valueGrids.Length);
        Assert.All(valueGrids, element =>
            Assert.Equal("{StaticResource PodWinCardStyle}",
                (string?)element.Ancestors(presentation + "Border").First().Attribute("Style")));
        Assert.DoesNotContain(dialog.ToString(), "Cascadia Code, Consolas", StringComparison.Ordinal);

        var viewModel = SourceTree.Read(@"src\PodWin.Presentation\VolumeDetailsViewModel.cs");
        Assert.Contains("\"VolumeDetailsRevealActionLabel\"", viewModel);
        Assert.DoesNotContain("\"VolumeDetailsRevealLabel.Text\"", viewModel);
        Assert.Equal("Reveal values", LocalizationTests.English.GetString("VolumeDetailsRevealActionLabel"));
    }

    [Fact]
    public void DetailsRevealFocusUsesTheNonSelectableOptionsHeading()
    {
        var dialog = Load("VolumeDetailsDialog.xaml");
        var optionsHeading = Assert.Single(dialog.Descendants(), element =>
            (string?)element.Attribute(xaml + "Name") == "VolumeDetailsOptionsFocus");
        Assert.NotEqual("True", (string?)optionsHeading.Attribute("IsTextSelectionEnabled"));
        Assert.Equal("True", (string?)optionsHeading.Attribute("IsTabStop"));
        Assert.Equal("VolumeDetailsOptions",
            (string?)optionsHeading.Attribute("AutomationProperties.AutomationId"));

        var code = SourceTree.Read(@"src\PodWin.App\VolumeDetailsDialog.xaml.cs");
        Assert.Contains(
            "ViewModel.RevealValues();\n        VolumeDetailsOptionsFocus.Focus(FocusState.Programmatic);",
            code.ReplaceLineEndings("\n"), StringComparison.Ordinal);
    }

    [Fact]
    public void DetailsDialogHasAStableWidthAcrossRevealStates()
    {
        var dialogBody = Assert.Single(Load("VolumeDetailsDialog.xaml").Descendants(), element =>
            (string?)element.Attribute(xaml + "Name") == "DialogBody");

        Assert.Equal("560", (string?)dialogBody.Attribute("Width"));
        Assert.Equal("560", (string?)dialogBody.Attribute("MinWidth"));
    }

    [Fact]
    public void VolumePageUsesOneCaptionAndSharesAllDetailsEntryPoints()
    {
        var page = Load("VolumesPage.xaml");
        var sortItems = Assert.Single(page.Descendants(presentation + "ComboBox"))
            .Descendants(presentation + "ComboBoxItem")
            .Select(element => (string?)element.Attribute(xaml + "Uid"))
            .ToArray();
        Assert.Equal("VolumesSortSizeLargest", sortItems[^2]);
        Assert.Equal("VolumesSortSizeSmallest", sortItems[^1]);
        var caption = Assert.Single(page.Descendants(), element =>
            (string?)element.Attribute(xaml + "Name") == "VolumesInventoryCaption");
        Assert.Null(caption.Attribute("ColumnSpacing"));
        var count = Assert.Single(caption.Descendants(), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "VolumesInventoryCount");
        Assert.Equal("{x:Bind ViewModel.InventoryCaption, Mode=OneWay}",
            (string?)count.Attribute("Text"));
        Assert.Null(count.Attribute("AutomationProperties.LiveSetting"));
        Assert.Equal("1", (string?)count.Attribute("Grid.Column"));
        Assert.DoesNotContain(caption.Descendants(presentation + "Grid"), grid =>
            grid.Attribute("ColumnSpacing") is not null ||
            grid.Descendants(presentation + "ColumnDefinition")
                .Any(column => (string?)column.Attribute("Width") == "Auto"));
        Assert.Equal("Wrap", (string?)count.Attribute("TextWrapping"));
        var inventoryStatus = Assert.Single(page.Descendants(), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "VolumesInventoryStatus");
        Assert.Equal("Polite", LiveRegionSource.Announces(inventoryStatus));
        Assert.Equal("{x:Bind ViewModel.IsInventoryStatusVisible, Mode=OneWay}",
            (string?)inventoryStatus.Attribute("Visibility"));
        Assert.Equal("Wrap", (string?)inventoryStatus.Attribute("TextWrapping"));
        Assert.Same(caption.Parent, inventoryStatus.Parent);
        Assert.Null(inventoryStatus.Ancestors().FirstOrDefault(element =>
            element.Attribute("Grid.Column") is not null)?.Attribute("Grid.Column"));
        Assert.Equal("*", caption.Elements(presentation + "Grid.ColumnDefinitions")
            .Single().Elements().Skip(1).Single().Attribute("Width")?.Value);

        var list = Assert.Single(page.Descendants(presentation + "ListView"));
        Assert.Equal("VolumeList_DoubleTapped", (string?)list.Attribute("DoubleTapped"));
        var details = Assert.Single(page.Descendants(presentation + "Button"), element =>
            (string?)element.Attribute(xaml + "Uid") == "VolumesRowDetails");
        Assert.Equal("{x:Bind DetailsAutomationId}",
            (string?)details.Attribute("AutomationProperties.AutomationId"));
        Assert.Equal("RowDetails_Click", (string?)details.Attribute("Click"));

        var code = SourceTree.Read(@"src\PodWin.App\VolumesPage.xaml.cs")
            .ReplaceLineEndings("\n");
        foreach (var signature in new[]
        {
            "private async void RowDetails_Click(object sender, RoutedEventArgs e)",
            "private async void VolumeList_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)"
        })
            Assert.Contains("await OpenDetailsAsync(row);", MethodBody(code, signature));
        Assert.Contains("private async Task OpenDetailsAsync(VolumeListItem row)", code);
        Assert.Contains("if (!ViewModel.CanUseIdentity(row))", code);
    }

    [Fact]
    public void NativeSmokeWaitsForVolumeDetailsDisposalBeforeRecordingItsCloseToken()
    {
        var presenter = MethodBody(
            SourceTree.Read(@"src\PodWin.App\ContentDialogPresenter.cs"),
            "public static async Task<bool> ShowOwnedAsync<T>(");

        var ownedShow = presenter.IndexOf(
            "var shown = await gate.ShowOwnedAsync(create, async dialog =>", StringComparison.Ordinal);
        Assert.True(ownedShow >= 0, "the presenter must await the owned dialog lifetime");
        var ownedComplete = presenter.IndexOf(
            "}, cancellationToken);", ownedShow, StringComparison.Ordinal);
        Assert.True(ownedComplete > ownedShow, "the owned dialog lifetime must complete before recording");
        var volumeType = presenter.IndexOf(
            "typeof(T) == typeof(VolumeDetailsDialog)", ownedComplete, StringComparison.Ordinal);
        Assert.True(volumeType > ownedComplete,
            "the completed owned lifetime must record volume details closes");
        var record = presenter.IndexOf(
            "NativeSmokeRuntime.Instance.RecordVolumeDetailsClosed();", volumeType, StringComparison.Ordinal);

        Assert.True(record > volumeType,
            "volume details close telemetry must run only after the owned dialog lifetime completes");
        Assert.Contains("typeof(T) == typeof(ContainerDetailsDialog)", presenter, StringComparison.Ordinal);
        Assert.Contains("NativeSmokeRuntime.Instance.RecordDetailsClosed();", presenter, StringComparison.Ordinal);
    }

    [Fact]
    public void DeleteVolumeBodyDoesNotRepeatTheTitleInAnyLocale()
    {
        foreach (var locale in new[] { "en-US", "de-DE", "es-ES", "fr-FR", "ja-JP" })
        {
            var resw = XDocument.Parse(SourceTree.Read($@"src\PodWin.App\Strings\{locale}\Resources.resw"));
            var title = (string?)resw.Descendants().Single(d => (string?)d.Attribute("name") == "VolumesDeleteTitle").Element("value")?.Value;
            var explanation = (string?)resw.Descendants().Single(d => (string?)d.Attribute("name") == "VolumesDeleteExplanation").Element("value")?.Value;
            Assert.NotNull(title);
            Assert.NotNull(explanation);
            var formattedTitle = string.Format(CultureInfo.InvariantCulture, title, "smoke-volume");
            Assert.DoesNotContain(formattedTitle, explanation);
            Assert.DoesNotContain("{0}", explanation);
        }

        var session = new RuntimeSession(70, "alpha-7");
        var summary = new VolumeSummary
        {
            Availability = "available", Driver = "local", Group = "local", Labels = "",
            Links = "", Mountpoint = "/var/lib/podwin/volumes/data", Name = "data",
            Scope = "local", Size = "1 MB", Status = ""
        };
        var plan = VolumeMutationPlanner.CreateRemovePlan(
            new VolumeInventory(
                session,
                [new VolumeInventoryItem(summary, 0)],
                DateTimeOffset.UtcNow,
                null),
            ["data"],
            new RuntimeCapabilityContext(
                "3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300,
                RuntimeArchitecture.X64, RuntimeChannel.Direct));
        var consent = VolumeConsentText.Remove(LocalizationTests.English, summary, plan);
        Assert.DoesNotContain(consent.Title, consent.Explanation);
        var body = string.Join(Environment.NewLine,
            consent.Fields.Select(field => $"{field.Label}: {field.Value}").Append(consent.Explanation));
        Assert.DoesNotContain(consent.Title, body);
    }

    private static List<string> VolumePageErrors(XDocument page)
    {
        var errors = new List<string>();
        var refresh = page.Descendants(presentation + "Button").SingleOrDefault(element =>
            (string?)element.Attribute(xaml + "Name") == "RefreshButton");
        if ((string?)refresh?.Attribute("AutomationProperties.AutomationId") != "VolumesRefreshButton")
            errors.Add("VolumesRefreshButton");
        var pageReady = page.Root!.DescendantsAndSelf().SingleOrDefault(element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "VolumesPageReady");
        if (pageReady?.Parent != page.Root ||
            (string?)pageReady.Attribute(xaml + "Name") != "VolumesLayout")
            errors.Add("VolumesPageReady");
        if (!page.Descendants().Any(element =>
                (string?)element.Attribute("AutomationProperties.AutomationId") == "VolumeInventory"))
            errors.Add("VolumeInventory");
        if (!page.Descendants().Any(element =>
                (string?)element.Attribute(xaml + "Name") == "VolumesControlsViewport"))
            errors.Add("VolumesControlsViewport");
        return errors;
    }

    private static XDocument Load(string file) =>
        XDocument.Load(Path.Combine(SourceTree.Root(), "src", "PodWin.App", file));

    private static CriticalButton[] DiscoverCriticalButtons()
    {
        var appRoot = Path.Combine(SourceTree.Root(), "src", "PodWin.App");
        var discovered = new List<CriticalButton>();
        foreach (var file in SourceFiles(appRoot, "*.xaml"))
        {
            var document = XDocument.Load(file);
            discovered.AddRange(document.Descendants(presentation + "Button")
                .Where(button => MergesCriticalButtonResourcesInXaml(button) ||
                    (string?)button.Attribute("Style") == "{StaticResource PodWinCriticalButtonStyle}")
                .Select(element => CreateCriticalButton(file, element)));
        }

        foreach (var codeFile in SourceFiles(appRoot, "*.xaml.cs"))
        {
            var xamlFile = codeFile[..^3];
            if (!File.Exists(xamlFile))
                continue;

            var source = File.ReadAllText(codeFile);
            var methods = CSharpMethods(source);
            var criticalResourceNames = CriticalResourceNames(source);
            var criticalMethods = new HashSet<string>(StringComparer.Ordinal);
            var changed = true;
            while (changed)
            {
                changed = false;
                foreach (var method in methods)
                {
                    var directlyMerges = method.Value.Contains("MergedDictionaries", StringComparison.Ordinal) &&
                        (method.Value.Contains("CriticalButtonResources.xaml", StringComparison.Ordinal) ||
                         criticalResourceNames.Any(name =>
                             method.Value.Contains(name, StringComparison.Ordinal)));
                    if (!criticalMethods.Contains(method.Key) &&
                        (directlyMerges || CallsAnyMethod(method.Value, criticalMethods, methods.Keys)))
                    {
                        criticalMethods.Add(method.Key);
                        changed = true;
                    }
                }
            }

            var document = XDocument.Load(xamlFile);
            discovered.AddRange(document.Descendants(presentation + "Button").Where(button =>
            {
                var handlers = new[]
                {
                    (string?)button.Attribute("Loading"),
                    (string?)button.Attribute("Loaded")
                };
                return handlers.Any(handler => handler is not null && criticalMethods.Contains(handler));
            }).Select(element => CreateCriticalButton(xamlFile, element)));
        }

        return discovered.ToArray();
    }

    private static bool MergesCriticalButtonResourcesInXaml(XElement button) =>
        button.Descendants().Any(element =>
            element.Name.LocalName == "ResourceDictionary" &&
            ((string?)element.Attribute("Source"))?
                .Replace('/', '\\')
                .EndsWith(@"\CriticalButtonResources.xaml", StringComparison.OrdinalIgnoreCase) == true);

    private static CriticalButton CreateCriticalButton(string file, XElement button)
    {
        var identity = (string?)button.Attribute("AutomationProperties.AutomationId");
        if (identity is null || identity.StartsWith('{'))
            identity = (string?)button.Attribute(xaml + "Name");
        if (identity is null)
            identity = (string?)button.Attribute(xaml + "Uid");
        return new(
            Path.GetRelativePath(SourceTree.Root(), file),
            Assert.IsType<string>(identity),
            button);
    }

    private static IEnumerable<string> SourceFiles(string root, string pattern) =>
        Directory.EnumerateFiles(root, pattern, SearchOption.AllDirectories)
            .Where(path => !path.Split(Path.DirectorySeparatorChar).Any(segment =>
                segment.Equals("bin", StringComparison.OrdinalIgnoreCase) ||
                segment.Equals("obj", StringComparison.OrdinalIgnoreCase)));

    private static Dictionary<string, string?> CriticalButtonStyles()
    {
        var appRoot = Path.Combine(SourceTree.Root(), "src", "PodWin.App");
        var files = SourceFiles(Path.Combine(appRoot, "Styles"), "*.xaml")
            .Append(Path.Combine(appRoot, "App.xaml"));
        var styles = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var file in files)
        {
            foreach (var style in XDocument.Load(file).Descendants(presentation + "Style"))
            {
                var key = (string?)style.Attribute(xaml + "Key");
                if (key is null)
                    continue;
                var basedOn = (string?)style.Attribute("BasedOn");
                var resource = basedOn is not null && TryResourceKey(basedOn, out var baseKey)
                    ? baseKey
                    : null;
                styles[key] = resource;
            }
        }

        return styles;
    }

    private static bool StyleReachesDefaultButton(
        string key,
        IReadOnlyDictionary<string, string?> styles,
        HashSet<string> visited)
    {
        if (key == "DefaultButtonStyle")
            return true;
        if (!visited.Add(key) || !styles.TryGetValue(key, out var basedOn) || basedOn is null)
            return false;
        return StyleReachesDefaultButton(basedOn, styles, visited);
    }

    private static bool TryResourceKey(string expression, out string key)
    {
        var match = Regex.Match(expression,
            @"^\{(?:StaticResource|ThemeResource)\s+(?<key>[A-Za-z_][A-Za-z0-9_]*)\}$");
        key = match.Groups["key"].Value;
        return match.Success;
    }

    private static Dictionary<string, string> CSharpMethods(string source)
    {
        var matches = Regex.Matches(source,
            @"(?m)^[ \t]*(?:private|protected|public|internal)[ \t]+(?:(?:static|async|override|virtual|partial|new|sealed|unsafe)[ \t]+)*(?:[A-Za-z_][\w<>,?.\[\]]*[ \t]+)+(?<name>[A-Za-z_]\w*)[ \t]*\([^;\r\n)]*\)\s*(?<bodyStart>=>|\{)");
        var methods = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match match in matches)
        {
            var start = match.Groups["bodyStart"].Index;
            if (match.Groups["bodyStart"].Value == "=>")
            {
                var end = source.IndexOf(';', start);
                methods[match.Groups["name"].Value] = source[start..(end >= 0 ? end + 1 : source.Length)];
                continue;
            }

            var depth = 0;
            var endIndex = start;
            for (; endIndex < source.Length; endIndex++)
            {
                if (source[endIndex] == '{')
                    depth++;
                else if (source[endIndex] == '}' && --depth == 0)
                    break;
            }
            methods[match.Groups["name"].Value] = source[start..Math.Min(endIndex + 1, source.Length)];
        }
        return methods;
    }

    private static string[] CriticalResourceNames(string source) =>
        Regex.Matches(source,
                @"\b(?<name>[A-Za-z_]\w*)\s*=\s*new\s*\(\s*""[^""]*CriticalButtonResources\.xaml""")
            .Select(match => match.Groups["name"].Value)
            .Concat(Regex.Matches(source,
                @"\bUri\s+(?<name>[A-Za-z_]\w*)\s*=\s*new\s*\(\s*""[^""]*CriticalButtonResources\.xaml""")
                .Select(match => match.Groups["name"].Value))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

    private static bool CallsAnyMethod(
        string body,
        HashSet<string> callees,
        IEnumerable<string> allMethods) =>
        allMethods.Any(method => callees.Contains(method) &&
            Regex.IsMatch(body, $@"\b{Regex.Escape(method)}\s*\("));

    private static string MethodBody(string source, string signatureStart)
    {
        var start = source.IndexOf(signatureStart, StringComparison.Ordinal);
        Assert.True(start >= 0, signatureStart);
        var brace = source.IndexOf('{', start);
        Assert.True(brace > start, signatureStart);
        var depth = 0;
        for (var index = brace; index < source.Length; index++)
        {
            if (source[index] == '{')
                depth++;
            else if (source[index] == '}' && --depth == 0)
                return source[(brace + 1)..index];
        }
        throw new InvalidOperationException($"Unterminated method: {signatureStart}");
    }

    private sealed record CriticalButton(string File, string Identity, XElement Button);
}

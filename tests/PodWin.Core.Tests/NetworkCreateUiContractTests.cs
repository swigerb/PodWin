using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PodWin.Core.Tests;

// Structural pins for the Create network dialog, its button and the way the page and the window reach the command.
// What the form decides is tested in NetworkCreateViewModelTests; this only proves that the XAML is wired to it.
public sealed class NetworkCreateUiContractTests
{
    private static readonly XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
    private const string automationId = "AutomationProperties.AutomationId";
    private static readonly string[] locales = ["en-US", "de-DE", "es-ES", "fr-FR", "ja-JP"];

    private static XDocument Dialog() => XDocument.Parse(SourceTree.Read(@"src\PodWin.App\NetworkCreateDialog.xaml"));

    private static string DialogCode() => SourceTree.Read(@"src\PodWin.App\NetworkCreateDialog.xaml.cs");

    private static XDocument Page() => XDocument.Parse(SourceTree.Read(@"src\PodWin.App\NetworksPage.xaml"));

    private static string PageCode() => SourceTree.Read(@"src\PodWin.App\NetworksPage.xaml.cs");

    private static XElement ById(XDocument doc, string id) =>
        doc.Descendants().Single(e => (string?)e.Attribute(automationId) == id);

    private static Dictionary<string, string> Resources(string locale) =>
        XDocument.Load(Path.Combine(SourceTree.Root(), "src", "PodWin.App", "Strings", locale, "Resources.resw"))
            .Root!.Elements("data")
            .ToDictionary(e => (string)e.Attribute("name")!, e => (string)e.Element("value")!);

    private static XElement[] Inputs(XDocument doc) =>
        [.. doc.Descendants().Where(e => e.Name.LocalName is "TextBox" or "CheckBox")];

    private static string Method(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, signature);
        var end = Regex.Match(source[start..], @"\r?\n    \}\r?\n");
        Assert.True(end.Success, signature);
        return source[start..(start + end.Index)];
    }

    [Fact]
    public void TheDialogDefaultsToCancelAndBindsReviewToTheForm()
    {
        var root = Dialog().Root!;

        Assert.Equal("Close", (string?)root.Attribute("DefaultButton"));
        Assert.Equal("{x:Bind ViewModel.IsReviewEnabled, Mode=OneWay}", (string?)root.Attribute("IsPrimaryButtonEnabled"));
        Assert.Equal("NetworkCreateDialog", (string?)root.Attribute(xaml + "Uid"));
        Assert.Equal("NetworkCreateDialog", (string?)root.Attribute(automationId));
        Assert.Equal("PodWin.App.NetworkCreateDialog", (string?)root.Attribute(xaml + "Class"));
        Assert.Equal("Review", Resources("en-US")["NetworkCreateDialog.PrimaryButtonText"]);
        Assert.Equal("Cancel", Resources("en-US")["NetworkCreateDialog.CloseButtonText"]);
    }

    [Fact]
    public void TheDialogFocusesTheNameFirstAndNamesTheReviewButtonWhenOpened()
    {
        var code = DialogCode();

        Assert.Contains("GetTemplateChild(\"PrimaryButton\")", code, StringComparison.Ordinal);
        Assert.Contains("\"NetworkCreateReview\"", code, StringComparison.Ordinal);
        Assert.Contains("NameBox.Focus(FocusState.Programmatic)", code, StringComparison.Ordinal);
        Assert.Equal("NameBox", (string?)ById(Dialog(), "NetworkCreateName").Attribute(xaml + "Name"));
    }

    [Fact]
    public void EveryInputBindsTwoWayToTheViewModelAndTheDriverIsOnlyText()
    {
        var doc = Dialog();
        const string typing = "Mode=TwoWay, UpdateSourceTrigger=PropertyChanged";

        Assert.Equal($"{{x:Bind ViewModel.Name, {typing}}}", (string?)ById(doc, "NetworkCreateName").Attribute("Text"));
        Assert.Equal($"{{x:Bind ViewModel.Subnet, {typing}}}", (string?)ById(doc, "NetworkCreateSubnet").Attribute("Text"));
        Assert.Equal($"{{x:Bind ViewModel.Gateway, {typing}}}", (string?)ById(doc, "NetworkCreateGateway").Attribute("Text"));
        var options = ById(doc, "NetworkCreateOptions");
        Assert.Equal($"{{x:Bind ViewModel.OptionsText, {typing}}}", (string?)options.Attribute("Text"));
        Assert.Equal("True", (string?)options.Attribute("AcceptsReturn"));
        Assert.Equal("{x:Bind ViewModel.IsInternal, Mode=TwoWay}", (string?)ById(doc, "NetworkCreateInternal").Attribute("IsChecked"));
        Assert.Equal("{x:Bind ViewModel.IPv6, Mode=TwoWay}", (string?)ById(doc, "NetworkCreateIpv6").Attribute("IsChecked"));

        // The driver is shown, and not chosen: WSLc accepts bridge only.
        var driver = ById(doc, "NetworkCreateDriver");
        Assert.Equal("TextBlock", driver.Name.LocalName);
        Assert.DoesNotContain(doc.Descendants(), e => e.Name.LocalName is "ComboBox" or "RadioButtons");
        Assert.Equal("Driver: bridge", Resources("en-US")["NetworkCreateDriver.Text"]);
    }

    [Fact]
    public void OnlyTheNameIsOutsideTheAdvancedGroupAndTheGroupStartsClosedAndOpensForAMessage()
    {
        var doc = Dialog();
        var group = ById(doc, "NetworkCreateAdvanced");

        Assert.Equal("Expander", group.Name.LocalName);
        Assert.Equal("False", (string?)group.Attribute("IsExpanded"));
        Assert.Equal("AdvancedExpander", (string?)group.Attribute(xaml + "Name"));
        string[] advanced =
            ["NetworkCreateInternal", "NetworkCreateSubnet", "NetworkCreateGateway", "NetworkCreateIpv6", "NetworkCreateOptions"];
        Assert.All(advanced, id => Assert.Contains(ById(doc, id).Ancestors(), a => a == group));
        Assert.DoesNotContain(ById(doc, "NetworkCreateName").Ancestors(), a => a == group);

        var changed = Method(DialogCode(), "private void ViewModel_PropertyChanged(");
        var open = changed.IndexOf("if (ViewModel.Messages.HasAdvanced)", StringComparison.Ordinal);
        Assert.True(open > 0 && changed.IndexOf("AdvancedExpander.IsExpanded = true;", open, StringComparison.Ordinal) > open);
    }

    [Theory]
    [InlineData("NetworkCreateName", "NameBox", "NetworkCreateNameError", "Name")]
    [InlineData("NetworkCreateSubnet", "SubnetBox", "NetworkCreateSubnetError", "Subnet")]
    [InlineData("NetworkCreateGateway", "GatewayBox", "NetworkCreateGatewayError", "Gateway")]
    [InlineData("NetworkCreateOptions", "OptionsBox", "NetworkCreateOptionsError", "Options")]
    public void AFieldMessageFollowsItsFieldAndDescribesIt(string field, string name, string message, string property)
    {
        var control = ById(Dialog(), field);
        var text = control.ElementsAfterSelf().First();

        Assert.Equal(message, (string?)text.Attribute(automationId));
        Assert.Equal($"{{x:Bind ViewModel.Messages.{property}, Mode=OneWay}}", (string?)text.Attribute("Text"));
        Assert.Equal(name, (string?)control.Attribute(xaml + "Name"));
        Assert.Contains($"({name}, {property}Error)", DialogCode(), StringComparison.Ordinal);
        Assert.Contains("AutomationProperties.GetDescribedBy(field).Add(message);", DialogCode(), StringComparison.Ordinal);
    }

    [Fact]
    public void TheToggleHintsDescribeTheirToggles()
    {
        Assert.Contains("AutomationProperties.GetDescribedBy(InternalBox).Add(InternalHelp);", DialogCode(),
            StringComparison.Ordinal);
        Assert.Contains("AutomationProperties.GetDescribedBy(Ipv6Box).Add(Ipv6Help);", DialogCode(),
            StringComparison.Ordinal);
    }

    [Fact]
    public void TheReviewHintIsOutsideTheScrollAreaAndIsTheOnlyLiveRegion()
    {
        var doc = Dialog();
        var hint = ById(doc, "NetworkCreateReviewHint");

        Assert.DoesNotContain(hint.Ancestors(), e => e.Name.LocalName == "ScrollViewer");
        Assert.Equal("{x:Bind ViewModel.ReviewHint, Mode=OneWay}", (string?)hint.Attribute("Text"));
        // The helper makes the hint speak, and nothing else in the dialog does: a second voice would read each message twice.
        Assert.Equal("Polite", LiveRegionSource.Announces(hint));
        Assert.Null(hint.Attribute("AutomationProperties.LiveSetting"));
        Assert.Same(hint, Assert.Single(doc.Descendants(), e => LiveRegionSource.Announces(e) is not null));
    }

    [Theory]
    [InlineData("Name")]
    [InlineData("Subnet")]
    [InlineData("Gateway")]
    [InlineData("Options")]
    public void TheHelpOfAFieldGivesWayToItsMessage(string property)
    {
        var help = ById(Dialog(), $"NetworkCreate{property}Help");

        Assert.Equal($"NetworkCreate{property}Error", (string?)help.ElementsBeforeSelf().Last().Attribute(automationId));
        Assert.Equal($"{{x:Bind local:NetworkCreateDialog.VisibleWithoutText(ViewModel.Messages.{property}), Mode=OneWay}}",
            (string?)help.Attribute("Visibility"));
    }

    [Fact]
    public void TheLinkBesideReviewStaysInViewAndIsTheOnlyThingThatMovesTheFocusAfterTheFormOpened()
    {
        var dialog = Dialog();
        var link = ById(dialog, "NetworkCreateReviewLink");

        Assert.Equal("HyperlinkButton", link.Name.LocalName);
        Assert.DoesNotContain(link.Ancestors(), e => e.Name.LocalName == "ScrollViewer");
        Assert.Same(ById(dialog, "NetworkCreateReviewHint").Parent, link.Parent);
        Assert.Equal("ReviewLink_Click", (string?)link.Attribute("Click"));
        Assert.Equal("{x:Bind ViewModel.Review.LinkName, Mode=OneWay}", (string?)link.Attribute("AutomationProperties.Name"));
        Assert.Equal("{x:Bind ViewModel.Review.HasLink, Mode=OneWay}", (string?)link.Attribute("Visibility"));
        Assert.Contains("FormFieldFocus.ScrollAtOnce(fieldMessages);", DialogCode(), StringComparison.Ordinal);
        Assert.Contains("FormFieldFocus.GoTo(this, ReviewLink, ", Method(DialogCode(), "private void ReviewLink_Click("),
            StringComparison.Ordinal);
        Assert.DoesNotContain("Focus", Method(DialogCode(), "private void ViewModel_PropertyChanged(")
            .Replace("FocusedFieldMessage", "", StringComparison.Ordinal), StringComparison.Ordinal);
        foreach (var locale in locales)
        {
            var resources = Resources(locale);
            Assert.Contains(resources["FormReviewLink.Content"], resources["FormReviewLinkName"], StringComparison.Ordinal);
        }
    }

    [Fact]
    public void MessagesAreReadOutOnceAfterTypingPausesAndTheAnnouncerIsReleased()
    {
        var code = DialogCode();
        var changed = Method(code, "private void ViewModel_PropertyChanged(");

        Assert.Contains("nameof(NetworkCreateViewModel.Plan)", changed, StringComparison.Ordinal);
        Assert.Contains("announcer.Edited();", changed, StringComparison.Ordinal);
        Assert.Contains("\"NetworkCreateFieldMessage\"", code, StringComparison.Ordinal);
        Assert.Contains("ViewModel.CurrentMessages", code, StringComparison.Ordinal);
        Assert.Contains("ViewModel.IsInReviewHint", code, StringComparison.Ordinal);
        Assert.Contains("ViewModel.PropertyChanged -= ViewModel_PropertyChanged;", code, StringComparison.Ordinal);
        Assert.Contains("announcer.Dispose();", code, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryControlIsInsideOneBoundedScrollAreaAndTheBodyStaysInsideTheWindow()
    {
        var doc = Dialog();
        var scroll = Assert.Single(doc.Descendants(), e => e.Name.LocalName == "ScrollViewer" &&
            (string?)e.Attribute(automationId) == "NetworkCreateScroll");

        Assert.Equal("Auto", (string?)scroll.Attribute("VerticalScrollBarVisibility"));
        Assert.Equal("560", (string?)scroll.Parent!.Attribute("MaxHeight"));
        Assert.Equal(["*", "Auto"], scroll.Parent!.Elements().First().Elements().Select(row => (string?)row.Attribute("Height")));
        Assert.All(Inputs(doc), control => Assert.Contains(control.Ancestors(), a => a == scroll));
        Assert.Equal("DialogBody", (string?)scroll.Parent.Attribute(xaml + "Name"));
        Assert.Contains("viewport = new(this, DialogBody);", DialogCode(), StringComparison.Ordinal);
        Assert.Contains("viewport.Dispose();", DialogCode(), StringComparison.Ordinal);
    }

    [Fact]
    public void EveryInputHasAnIdAnAccessibleNameInEveryLocaleAndTheNaturalTabOrder()
    {
        var doc = Dialog();
        var controls = Inputs(doc);

        Assert.Equal(
            ["NetworkCreateName", "NetworkCreateInternal", "NetworkCreateSubnet", "NetworkCreateGateway",
                "NetworkCreateIpv6", "NetworkCreateOptions"],
            controls.Select(c => (string?)c.Attribute(automationId)));
        foreach (var locale in locales)
        {
            var resources = Resources(locale);
            foreach (var control in controls)
            {
                var uid = (string)control.Attribute(xaml + "Uid")!;
                Assert.False(string.IsNullOrWhiteSpace(resources.GetValueOrDefault(uid + ".AutomationProperties.Name")),
                    $"{locale} {uid}");
                var label = control.Name.LocalName == "TextBox" ? ".Header" : ".Content";
                Assert.False(string.IsNullOrWhiteSpace(resources.GetValueOrDefault(uid + label)), $"{locale} {uid}");
                // The name contains the label that is on screen, so a voice command that says it finds the control.
                Assert.Contains(resources[uid + label], resources[uid + ".AutomationProperties.Name"],
                    StringComparison.Ordinal);
            }
        }

        foreach (var control in controls)
        {
            Assert.Null(control.Attribute("TabIndex"));
            Assert.NotEqual("False", (string?)control.Attribute("IsTabStop"));
        }
    }

    [Fact]
    public void TheDialogOnlyClosesWithAResultAndNeverRunsAnything()
    {
        var code = DialogCode();
        var markup = SourceTree.Read(@"src\PodWin.App\NetworkCreateDialog.xaml");

        Assert.Contains("public bool Accepted", code, StringComparison.Ordinal);
        foreach (var forbidden in new[] { "CreateAsync", "CreateNetworkAsync", "ConfirmAsync", "RunOperationAsync" })
        {
            Assert.DoesNotContain(forbidden, code, StringComparison.Ordinal);
            Assert.DoesNotContain(forbidden, markup, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void EveryUidResourceExistsWithTextInEveryLocale()
    {
        var uids = Dialog().Descendants().Select(e => (string?)e.Attribute(xaml + "Uid"))
            .Concat([(string?)Dialog().Root!.Attribute(xaml + "Uid")])
            .Concat(Page().Descendants().Select(e => (string?)e.Attribute(xaml + "Uid"))
                .Where(uid => uid is "NetworksCreate"))
            .Where(uid => uid is not null).Select(uid => uid!).Distinct().ToArray();

        Assert.Contains("NetworksCreate", uids);
        Assert.Contains("NetworkCreateAdvanced", uids);
        foreach (var locale in locales)
        {
            var resources = Resources(locale);
            foreach (var uid in uids)
            {
                var keys = resources.Keys.Where(key => key.StartsWith(uid + ".", StringComparison.Ordinal)).ToArray();
                Assert.NotEmpty(keys);
                Assert.All(keys, key => Assert.False(string.IsNullOrWhiteSpace(resources[key]), $"{locale} {key}"));
            }
        }
    }

    [Fact]
    public void TheToolbarHoldsTheCreateButtonInItsOwnColumnAndExplainsWhenItIsOff()
    {
        var button = ById(Page(), "NetworksCreateButton");
        var toolbar = button.Parent!;

        Assert.Equal("NetworksToolbar", (string?)toolbar.Attribute(xaml + "Name"));
        Assert.Equal(4, toolbar.Element(XName.Get("Grid.ColumnDefinitions", toolbar.Name.NamespaceName))!.Elements().Count());
        Assert.Equal("3", (string?)button.Attribute("Grid.Column"));
        Assert.Equal("NetworksCreate", (string?)button.Attribute(xaml + "Uid"));
        Assert.Equal("CreateNetwork_Click", (string?)button.Attribute("Click"));
        Assert.Equal("{x:Bind ViewModel.CanCreate, Mode=OneWay}", (string?)button.Attribute("IsEnabled"));
        Assert.Equal("{x:Bind ViewModel.CreateUnavailableReason, Mode=OneWay}",
            (string?)button.Attribute("ToolTipService.ToolTip"));
        Assert.Equal("{x:Bind ViewModel.CreateUnavailableReason, Mode=OneWay}",
            (string?)button.Attribute("AutomationProperties.HelpText"));
        Assert.Equal("K", Resources("en-US")["NetworksCreate.AccessKey"]);
        Assert.Equal("Create network…", Resources("en-US")["NetworksCreate.Content"]);
        Assert.StartsWith("Create network", Resources("en-US")["NetworksCreate.AutomationProperties.Name"],
            StringComparison.Ordinal);

        // A tooltip is out of reach of the keyboard, so the reason is also text on the page, and not a live region.
        var notice = ById(Page(), "NetworksCreateNotice");
        Assert.Equal("TextBlock", notice.Name.LocalName);
        Assert.Equal("{x:Bind ViewModel.CreateNotice, Mode=OneWay}", (string?)notice.Attribute("Text"));
        Assert.Equal("{x:Bind ViewModel.IsCreateNoticeVisible, Mode=OneWay}", (string?)notice.Attribute("Visibility"));
        Assert.Null(notice.Attribute("AutomationProperties.LiveSetting"));
    }

    [Fact]
    public void TheNarrowLayoutKeepsTheCreateButtonBesideTheSearchBoxWithTheRowsThatItHad()
    {
        var narrow = Page().Descendants().Single(e => (string?)e.Attribute(xaml + "Name") == "NarrowNetworks");
        var setters = narrow.Descendants().Where(e => e.Name.LocalName == "Setter")
            .ToDictionary(e => (string)e.Attribute("Target")!, e => (string)e.Attribute("Value")!);

        // Search spans the columns before the button, so the button stays on the first row.
        Assert.Equal("3", setters["NetworksSearch.(Grid.ColumnSpan)"]);
        Assert.DoesNotContain(setters.Keys, key => key.StartsWith("NetworksCreate", StringComparison.Ordinal));
    }

    [Fact]
    public void TheClickOpensTheFormOnlyFromACurrentListAndRunsTheCommandOnlyAfterAnAcceptedForm()
    {
        var click = Method(PageCode(), "private async void CreateNetwork_Click(");

        Assert.Contains("Interlocked.CompareExchange(ref createInFlight, 1, 0)", click, StringComparison.Ordinal);
        Assert.Contains("!ViewModel.CanCreate || ViewModel.CreateForm() is not { } form", click, StringComparison.Ordinal);
        var accepted = click.IndexOf("dialog?.Accepted != true", StringComparison.Ordinal);
        var create = click.IndexOf("pages.CreateNetworkAsync(form.Request, xamlRoot)", StringComparison.Ordinal);
        Assert.True(accepted > 0 && create > accepted);
        Assert.Contains("ContentDialogPresenter.ShowOwnedAsync(", click, StringComparison.Ordinal);
        Assert.Contains("new NetworkCreateDialog(form)", click, StringComparison.Ordinal);
        Assert.Contains("catch (OperationCanceledException) when (pages.AppLifetimeToken.IsCancellationRequested)", click,
            StringComparison.Ordinal);
        Assert.Contains("Volatile.Write(ref createInFlight, 0);", click, StringComparison.Ordinal);
    }

    [Fact]
    public void TheRowActionsAndTheDeleteClickWaitForTheOperationOfTheWindowToo()
    {
        var code = PageCode();

        var opening = Method(code, "private void RowActions_Opening(");
        Assert.Contains("id == row.ConnectAutomationId ? ViewModel.CanStartConnect(row)", opening, StringComparison.Ordinal);
        Assert.Contains(": id == row.DisconnectAutomationId ? ViewModel.CanStartDisconnect(row)", opening, StringComparison.Ordinal);
        Assert.Contains(": ViewModel.CanStartDelete(row);", opening, StringComparison.Ordinal);
        Assert.Contains("!ViewModel.CanStartDelete(row)", Method(code, "private async void Delete_Click("),
            StringComparison.Ordinal);
        Assert.Contains("Networks_CreatedRowShown", code, StringComparison.Ordinal);
        Assert.Contains("ViewModel.CreatedRowShown -= Networks_CreatedRowShown;", code, StringComparison.Ordinal);
        Assert.Contains("NetworksList.ScrollIntoView(row)", code, StringComparison.Ordinal);
    }

    [Fact]
    public void OnlyTheNetworksPageShowsTheDialogAndItUsesTheOwnedDialogLifetime()
    {
        var app = Path.Combine(SourceTree.Root(), "src", "PodWin.App");
        var hosts = Directory.EnumerateFiles(app, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Split(Path.DirectorySeparatorChar).Any(s => s is "obj" or "bin"))
            .Where(path => !Path.GetFileName(path).StartsWith("NetworkCreateDialog.", StringComparison.Ordinal))
            .Where(path => File.ReadAllText(path).Contains("NetworkCreateDialog(", StringComparison.Ordinal))
            .Select(path => Path.GetFileName(path))
            .ToArray();

        Assert.Equal(["NetworksPage.xaml.cs"], hosts);
        Assert.Contains("ContentDialog, IAsyncDisposable", DialogCode(), StringComparison.Ordinal);
    }

    [Fact]
    public void TheWindowRunsOneCreateThroughTheOperationGateAndTellsThePageWhileAnythingRuns()
    {
        var main = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs");
        var body = Method(main, "private Task CreateNetworkAsync(");
        var controls = Method(main, "private void UpdateControls()");

        Assert.Contains("RunOperationAsync(", body, StringComparison.Ordinal);
        Assert.Contains("var context = NetworkCapabilityContext();", body, StringComparison.Ordinal);
        Assert.Equal(1, Regex.Count(body, @"viewModel\.Networks\.CreateAsync\("));
        Assert.Equal(1, Regex.Count(body, @"connection\.CreateNetworkAsync\("));
        Assert.Contains("ContentDialogPresenter.ConfirmAsync(xamlRoot, content, cancellation)", body, StringComparison.Ordinal);
        Assert.Contains("connection.ReadNetworkInventoryAsync(session, context, readToken)", body, StringComparison.Ordinal);
        Assert.Contains("CreateNetworkAsync = CreateNetworkAsync,", main, StringComparison.Ordinal);
        Assert.Contains("viewModel.Networks.IsOperationRunning = !canUseRuntime;", controls, StringComparison.Ordinal);
        Assert.Contains("CreateNetworkAsync", SourceTree.Read(@"src\PodWin.App\ShellPages.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void NothingInTheCreateCodeCanPruneForceOrRemoveSeveralTargets()
    {
        var builder = SourceTree.Read(@"src\PodWin.Core\NetworkMutationCommandBuilder.cs");
        var service = SourceTree.Read(@"src\PodWin.Core\NetworkMutationService.cs");
        var port = SourceTree.Read(@"src\PodWin.Core\ResourceCreationPort.cs");
        string[] methods =
        [
            Method(builder, "public static IReadOnlyList<string> BuildCreate("),
            Method(service, "public async Task<ResourceCreateExecutionResult> CreateAsync("),
            Method(port, "public async Task<ResourceCreatePortStatus> CreateNetworkAsync(")
        ];
        string[] files =
        [
            SourceTree.Read(@"src\PodWin.Core\NetworkCreate.cs"),
            SourceTree.Read(@"src\PodWin.Presentation\NetworkCreateViewModel.cs"),
            SourceTree.Read(@"src\PodWin.Presentation\NetworksViewModel.Create.cs"),
            SourceTree.Read(@"src\PodWin.App\NetworkCreateDialog.xaml.cs"),
            SourceTree.Read(@"src\PodWin.App\NetworkCreateDialog.xaml")
        ];

        // The explanations in the comments name what PodWin doesn't send, so the options are checked in the code of
        // the methods and in the tests of the argument list.
        Assert.All([.. methods, .. files], source => Assert.False(
            Regex.IsMatch(source, @"prune|--force|""-f""|""rm""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
            source[..Math.Min(80, source.Length)]));
        Assert.All(methods, source => Assert.False(
            Regex.IsMatch(source, @"--driver|--label|--ip-range", RegexOptions.CultureInvariant),
            source[..Math.Min(80, source.Length)]));
    }
}

using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PodWin.Core.Tests;

// Structural pins for the Connect and Disconnect dialog, the three controls that start it, and the way the page and the
// window reach the commands. What the dialog decides is tested in NetworkAttachmentViewModelTests; this only proves that
// the XAML and the code behind are wired to it.
public sealed class NetworkAttachUiContractTests
{
    private static readonly XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
    private const string automationId = "AutomationProperties.AutomationId";
    private static readonly string[] locales = ["en-US", "de-DE", "es-ES", "fr-FR", "ja-JP"];

    private static XDocument Dialog() => XDocument.Parse(SourceTree.Read(@"src\PodWin.App\NetworkAttachDialog.xaml"));

    private static string DialogCode() => SourceTree.Read(@"src\PodWin.App\NetworkAttachDialog.xaml.cs");

    private static XDocument Page() => XDocument.Parse(SourceTree.Read(@"src\PodWin.App\NetworksPage.xaml"));

    private static string PageCode() => SourceTree.Read(@"src\PodWin.App\NetworksPage.xaml.cs");

    private static XElement ById(XDocument doc, string id) =>
        doc.Descendants().Single(e => (string?)e.Attribute(automationId) == id);

    private static XElement ByUid(XDocument doc, string uid) =>
        doc.Descendants().Single(e => (string?)e.Attribute(xaml + "Uid") == uid);

    private static Dictionary<string, string> Resources(string locale) =>
        XDocument.Load(Path.Combine(SourceTree.Root(), "src", "PodWin.App", "Strings", locale, "Resources.resw"))
            .Root!.Elements("data")
            .ToDictionary(e => (string)e.Attribute("name")!, e => (string)e.Element("value")!);

    private static string Method(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, signature);
        var end = Regex.Match(source[start..], @"\r?\n    \}\r?\n");
        Assert.True(end.Success, signature);
        return source[start..(start + end.Index)];
    }

    // A method whose body is one expression that ends with the lambda of the window's operation gate.
    private static string Lambda(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, signature);
        var end = Regex.Match(source[start..], @"\r?\n        \}\);");
        Assert.True(end.Success, signature);
        return source[start..(start + end.Index + end.Length)];
    }

    // ---- the dialog ----

    [Fact]
    public void TheDialogDefaultsToCancelAndBindsReviewToThePicker()
    {
        var root = Dialog().Root!;

        Assert.Equal("Close", (string?)root.Attribute("DefaultButton"));
        Assert.Equal("{x:Bind ViewModel.IsReviewEnabled, Mode=OneWay}", (string?)root.Attribute("IsPrimaryButtonEnabled"));
        Assert.Equal("NetworkAttachDialog", (string?)root.Attribute(xaml + "Uid"));
        Assert.Equal("NetworkAttachDialog", (string?)root.Attribute(automationId));
        Assert.Equal("PodWin.App.NetworkAttachDialog", (string?)root.Attribute(xaml + "Class"));
        Assert.Equal("{x:Bind ViewModel.Title}", (string?)root.Attribute("Title"));
        Assert.Equal("{x:Bind ViewModel.AccessibleName}", (string?)root.Attribute("AutomationProperties.Name"));
        foreach (var locale in locales)
        {
            Assert.False(string.IsNullOrWhiteSpace(Resources(locale)["NetworkAttachDialog.PrimaryButtonText"]), locale);
            Assert.False(string.IsNullOrWhiteSpace(Resources(locale)["NetworkAttachDialog.CloseButtonText"]), locale);
        }

        Assert.Equal("Review", Resources("en-US")["NetworkAttachDialog.PrimaryButtonText"]);
        Assert.Equal("Cancel", Resources("en-US")["NetworkAttachDialog.CloseButtonText"]);
    }

    // The title is the one that every network shares. The network has its own first line in the scrolling body: a name of 255
    // characters wraps and scrolls there, and never takes room from the buttons or the reason that Review is off.
    [Fact]
    public void TheNetworkIsNamedInTheFirstLineOfTheScrollingBody()
    {
        var doc = Dialog();
        var line = ById(doc, "NetworkAttachNetwork");

        Assert.Equal("{x:Bind ViewModel.NetworkLine}", (string?)line.Attribute("Text"));
        Assert.Equal("Wrap", (string?)line.Attribute("TextWrapping"));
        Assert.Contains(line.Ancestors(), element => element.Name.LocalName == "ScrollViewer");
        Assert.Same(line, line.Parent!.Elements().First());
        Assert.Same(ById(doc, "NetworkAttachInstruction"), line.ElementsAfterSelf().First());
    }

    [Fact]
    public void TheDialogFocusesTheListFirstAndNamesTheReviewButtonWhenOpened()
    {
        var code = DialogCode();

        Assert.Contains("GetTemplateChild(\"PrimaryButton\")", code, StringComparison.Ordinal);
        Assert.Contains("\"NetworkAttachReview\"", code, StringComparison.Ordinal);
        Assert.Contains("ContainerList.Focus(FocusState.Programmatic)", code, StringComparison.Ordinal);
        Assert.Equal("ContainerList", (string?)ById(Dialog(), "NetworkAttachList").Attribute(xaml + "Name"));
    }

    [Fact]
    public void TheListChoosesOneContainerAndTheAliasBindsTwoWayAndShowsOnlyWhereItCanBeSent()
    {
        var doc = Dialog();
        var list = ById(doc, "NetworkAttachList");

        Assert.Equal("ListView", list.Name.LocalName);
        Assert.Equal("Single", (string?)list.Attribute("SelectionMode"));
        Assert.Equal("{x:Bind ViewModel.Candidates}", (string?)list.Attribute("ItemsSource"));
        Assert.Equal("{x:Bind ViewModel.SelectedCandidate, Mode=TwoWay}", (string?)list.Attribute("SelectedItem"));
        Assert.Equal("False", (string?)list.Attribute("IsItemClickEnabled"));

        var alias = ById(doc, "NetworkAttachAlias");
        Assert.Equal("{x:Bind ViewModel.Alias, Mode=TwoWay, UpdateSourceTrigger=PropertyChanged}", (string?)alias.Attribute("Text"));
        Assert.Equal("AliasBox", (string?)alias.Attribute(xaml + "Name"));
        Assert.Equal("{x:Bind ViewModel.IsAliasVisible}", (string?)alias.Parent!.Attribute("Visibility"));
        var bridge = ById(doc, "NetworkAttachAliasBridge");
        Assert.Equal("{x:Bind ViewModel.IsAliasNoteVisible}", (string?)bridge.Attribute("Visibility"));
        Assert.Equal("NetworkAttachAliasBridge", (string?)bridge.Attribute(xaml + "Uid"));
    }

    [Fact]
    public void TheAliasMessageFollowsItsFieldAndDescribesIt()
    {
        var alias = ById(Dialog(), "NetworkAttachAlias");
        var message = alias.ElementsAfterSelf().First();

        Assert.Equal("NetworkAttachAliasError", (string?)message.Attribute(automationId));
        Assert.Equal("{x:Bind ViewModel.Messages.Alias, Mode=OneWay}", (string?)message.Attribute("Text"));
        Assert.Contains("(AliasBox, AliasError)", DialogCode(), StringComparison.Ordinal);
        Assert.Contains("AutomationProperties.GetDescribedBy(AliasBox).Add(AliasError);", DialogCode(), StringComparison.Ordinal);
    }

    [Fact]
    public void TheReviewHintIsOutsideTheScrollAreaAndIsTheOnlyLiveRegion()
    {
        var doc = Dialog();
        var hint = ById(doc, "NetworkAttachReviewHint");

        Assert.DoesNotContain(hint.Ancestors(), e => e.Name.LocalName == "ScrollViewer");
        Assert.Equal("{x:Bind ViewModel.ReviewHint, Mode=OneWay}", (string?)hint.Attribute("Text"));
        // The helper makes the hint speak, and nothing else in the dialog does: a second voice would read each message twice.
        Assert.Equal("Polite", LiveRegionSource.Announces(hint));
        Assert.Null(hint.Attribute("AutomationProperties.LiveSetting"));
        Assert.Same(hint, Assert.Single(doc.Descendants(), e => LiveRegionSource.Announces(e) is not null));
    }

    [Theory]
    [InlineData("Alias")]
    public void TheHelpOfAFieldGivesWayToItsMessage(string property)
    {
        var help = ById(Dialog(), $"NetworkAttach{property}Help");

        Assert.Equal($"NetworkAttach{property}Error", (string?)help.ElementsBeforeSelf().Last().Attribute(automationId));
        Assert.Equal($"{{x:Bind local:NetworkAttachDialog.VisibleWithoutText(ViewModel.Messages.{property}), Mode=OneWay}}",
            (string?)help.Attribute("Visibility"));
    }

    [Fact]
    public void TheLinkBesideReviewStaysInViewAndIsTheOnlyThingThatMovesTheFocusAfterTheFormOpened()
    {
        var dialog = Dialog();
        var link = ById(dialog, "NetworkAttachReviewLink");

        Assert.Equal("HyperlinkButton", link.Name.LocalName);
        Assert.DoesNotContain(link.Ancestors(), e => e.Name.LocalName == "ScrollViewer");
        Assert.Same(ById(dialog, "NetworkAttachReviewHint").Parent, link.Parent);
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

        Assert.Contains("nameof(NetworkAttachmentPickerViewModel.Plan)", changed, StringComparison.Ordinal);
        Assert.Contains("announcer.Edited();", changed, StringComparison.Ordinal);
        Assert.Contains("\"NetworkAttachFieldMessage\"", code, StringComparison.Ordinal);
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
            (string?)e.Attribute(automationId) == "NetworkAttachScroll");

        Assert.Equal("Auto", (string?)scroll.Attribute("VerticalScrollBarVisibility"));
        Assert.Equal("560", (string?)scroll.Parent!.Attribute("MaxHeight"));
        Assert.Equal(["*", "Auto"], scroll.Parent!.Elements().First().Elements().Select(row => (string?)row.Attribute("Height")));
        Assert.All(doc.Descendants().Where(e => e.Name.LocalName is "ListView" or "TextBox"),
            control => Assert.Contains(control.Ancestors(), a => a == scroll));
        Assert.Equal("DialogBody", (string?)scroll.Parent.Attribute(xaml + "Name"));
        Assert.Contains("viewport = new(this, DialogBody);", DialogCode(), StringComparison.Ordinal);
        Assert.Contains("viewport.Dispose();", DialogCode(), StringComparison.Ordinal);
    }

    [Fact]
    public void EveryControlHasAnIdAndAnAccessibleNameInEveryLocaleThatContainsItsVisibleLabel()
    {
        var doc = Dialog();
        var alias = ById(doc, "NetworkAttachAlias");
        var list = ById(doc, "NetworkAttachList");

        Assert.Equal(["NetworkAttachList", "NetworkAttachAlias"],
            doc.Descendants().Where(e => e.Name.LocalName is "ListView" or "TextBox").Select(e => (string?)e.Attribute(automationId)));
        foreach (var locale in locales)
        {
            var resources = Resources(locale);
            Assert.False(string.IsNullOrWhiteSpace(resources.GetValueOrDefault("NetworkAttachList.AutomationProperties.Name")), locale);
            Assert.False(string.IsNullOrWhiteSpace(resources.GetValueOrDefault("NetworkAttachAlias.Header")), locale);
            Assert.Contains(resources["NetworkAttachAlias.Header"], resources["NetworkAttachAlias.AutomationProperties.Name"],
                StringComparison.Ordinal);
        }

        Assert.Null(alias.Attribute("TabIndex"));
        Assert.Null(list.Attribute("TabIndex"));
    }

    [Fact]
    public void EachContainerRowIsNamedAndGivenAnIdFromItsCandidateWhenItIsRealizedAndClearedWhenItIsRecycled()
    {
        var code = DialogCode();
        var handler = Method(code, "private static void List_ContainerContentChanging(");

        Assert.Contains("ContainerList.ContainerContentChanging += List_ContainerContentChanging;", code, StringComparison.Ordinal);
        Assert.Contains("!args.InRecycleQueue && args.Item is NetworkAttachCandidate candidate ? candidate : null", handler,
            StringComparison.Ordinal);
        Assert.Contains("AutomationProperties.SetName(args.ItemContainer, item?.AccessibleName ?? \"\");", handler,
            StringComparison.Ordinal);
        Assert.Contains("AutomationProperties.SetAutomationId(args.ItemContainer, item?.AutomationId ?? \"\");", handler,
            StringComparison.Ordinal);
        Assert.DoesNotContain("ContainerContentChanging=", SourceTree.Read(@"src\PodWin.App\NetworkAttachDialog.xaml"),
            StringComparison.Ordinal);
    }

    [Fact]
    public void TheDialogOnlyClosesWithAResultAndNeverRunsAnything()
    {
        var code = DialogCode();
        var markup = SourceTree.Read(@"src\PodWin.App\NetworkAttachDialog.xaml");

        Assert.Contains("public bool Accepted", code, StringComparison.Ordinal);
        Assert.Contains("Accepted = ViewModel.IsReviewEnabled;", code, StringComparison.Ordinal);
        Assert.Contains("args.Cancel = !Accepted;", code, StringComparison.Ordinal);
        foreach (var forbidden in new[]
                 { "ConnectAsync", "DisconnectAsync", "ConnectNetworkAsync", "DisconnectNetworkAsync", "ConfirmAsync", "RunOperationAsync" })
        {
            Assert.DoesNotContain(forbidden, code, StringComparison.Ordinal);
            Assert.DoesNotContain(forbidden, markup, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void EveryUidResourceOfTheDialogAndTheThreeControlsExistsWithTextInEveryLocale()
    {
        var uids = Dialog().Descendants().Select(e => (string?)e.Attribute(xaml + "Uid"))
            .Concat([(string?)Dialog().Root!.Attribute(xaml + "Uid")])
            .Concat(Page().Descendants().Select(e => (string?)e.Attribute(xaml + "Uid"))
                .Where(uid => uid is "NetworksRowConnect" or "NetworksRowDisconnect" or "NetworksEndpointDisconnect"))
            .Where(uid => uid is not null).Select(uid => uid!).Distinct().ToArray();

        Assert.Equal(9, uids.Length);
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

    // ---- the three controls that start a change ----

    [Fact]
    public void TheRowMenuHoldsConnectAndDisconnectEachBeforeItsReasonAndDeleteLast()
    {
        var menu = Assert.Single(Page().Descendants(), e => e.Name.LocalName == "MenuFlyout");
        var items = menu.Elements().ToArray();

        Assert.Equal(
            ["MenuFlyoutItem", "MenuFlyoutItem", "MenuFlyoutItem", "MenuFlyoutItem", "MenuFlyoutSeparator", "MenuFlyoutItem", "MenuFlyoutItem"],
            items.Select(item => item.Name.LocalName));
        Assert.Equal("RowActions_Opening", (string?)menu.Attribute("Opening"));
        string[] uids = ["NetworksRowConnect", "NetworksRowDisconnect", "NetworksRowDelete"];
        Assert.Equal(uids, new[] { items[0], items[2], items[5] }.Select(item => (string?)item.Attribute(xaml + "Uid")));
        Assert.Equal(["Connect_Click", "Disconnect_Click", "Delete_Click"],
            new[] { items[0], items[2], items[5] }.Select(item => (string?)item.Attribute("Click")));
        string[] ids = ["ConnectAutomationId", "DisconnectAutomationId", "DeleteAutomationId"];
        string[] reasons = ["ConnectUnavailableReason", "DisconnectUnavailableReason", "DeleteUnavailableReason"];
        string[] gates = ["CanConnect", "CanDisconnect", "CanDelete"];
        for (var index = 0; index < 3; index++)
        {
            var action = items[new[] { 0, 2, 5 }[index]];
            var reason = items[new[] { 1, 3, 6 }[index]];
            Assert.Equal($"{{x:Bind {ids[index]}}}", (string?)action.Attribute(automationId));
            Assert.Equal($"{{x:Bind {reasons[index]}}}", (string?)action.Attribute("AutomationProperties.HelpText"));
            Assert.Equal($"{{x:Bind {reasons[index]}}}", (string?)reason.Attribute("Text"));
            Assert.Equal("False", (string?)reason.Attribute("IsEnabled"));
            Assert.Equal($"{{x:Bind local:NetworksPage.ReasonVisibility({gates[index]})}}", (string?)reason.Attribute("Visibility"));
            Assert.Equal($"{{x:Bind {ids[index].Replace("AutomationId", "ReasonAutomationId", StringComparison.Ordinal)}}}",
                (string?)reason.Attribute(automationId));
        }
    }

    [Fact]
    public void TheLabelsOfTheThreeControlsAreInTheirNamesAndTheMenuAccessKeysDoNotClash()
    {
        foreach (var locale in locales)
        {
            var resources = Resources(locale);
            foreach (var uid in new[] { "NetworksRowConnect", "NetworksRowDisconnect" })
            {
                var label = resources[uid + ".Text"].TrimEnd('…', '.', ' ');
                Assert.Contains(label, resources[uid + ".AutomationProperties.Name"], StringComparison.Ordinal);
                Assert.Equal(1, resources[uid + ".AccessKey"].Length);
            }

            // The endpoint button names its container and network, and its visible word is the start of that name.
            var endpointLabel = resources["NetworksEndpointDisconnect.Content"].TrimEnd('…', '.', ' ');
            Assert.Contains(endpointLabel, resources["NetworksEndpointDisconnectName"], StringComparison.Ordinal);
            Assert.Contains("{0}", resources["NetworksEndpointDisconnectName"], StringComparison.Ordinal);
            Assert.Contains("{1}", resources["NetworksEndpointDisconnectName"], StringComparison.Ordinal);
            Assert.Contains("{2}", resources["NetworksEndpointDisconnectName"], StringComparison.Ordinal);
            Assert.NotEqual(resources["NetworksRowConnect.AccessKey"], resources["NetworksRowDisconnect.AccessKey"]);
            Assert.NotEqual(resources["NetworksRowDelete.AccessKey"], resources["NetworksRowConnect.AccessKey"]);
            Assert.NotEqual(resources["NetworksRowDelete.AccessKey"], resources["NetworksRowDisconnect.AccessKey"]);
        }
    }

    [Fact]
    public void TheEndpointListHasOneDisconnectButtonPerContainerWithItsReasonBesideIt()
    {
        var page = Page();
        var button = ByUid(page, "NetworksEndpointDisconnect");
        var reason = button.ElementsAfterSelf().Single();

        Assert.Equal("Button", button.Name.LocalName);
        Assert.Equal("DisconnectEndpoint_Click", (string?)button.Attribute("Click"));
        Assert.Equal("{x:Bind local:NetworksPage.BothOn(CanDisconnect, Gate.IsClear), Mode=OneWay}", (string?)button.Attribute("IsEnabled"));
        Assert.Equal("{x:Bind DisconnectAccessibleName}", (string?)button.Attribute("AutomationProperties.Name"));
        Assert.Equal("{x:Bind DisconnectAutomationId}", (string?)button.Attribute(automationId));
        Assert.Equal("{x:Bind DisconnectUnavailableReason}", (string?)button.Attribute("AutomationProperties.HelpText"));
        Assert.Equal("{x:Bind DisconnectUnavailableReason}", (string?)reason.Attribute("Text"));
        Assert.Equal("{x:Bind local:NetworksPage.ReasonVisibility(CanDisconnect)}", (string?)reason.Attribute("Visibility"));
        Assert.Equal("{x:Bind DisconnectReasonAutomationId}", (string?)reason.Attribute(automationId));
        Assert.Equal(button.Parent, reason.Parent);
        var flyout = Assert.Single(page.Descendants(), e => e.Name.LocalName == "Flyout");
        Assert.Equal("EndpointsFlyout_Opened", (string?)flyout.Attribute("Opened"));
        Assert.Equal("EndpointsFlyout_Closed", (string?)flyout.Attribute("Closed"));
        Assert.Contains(button.Ancestors(), a => a == flyout);
    }

    [Fact]
    public void ExactlyThreeControlsStartAConnectOrADisconnectAndNothingElseOpensTheDialog()
    {
        var clicks = Page().Descendants().Select(e => (string?)e.Attribute("Click"))
            .Where(click => click is "Connect_Click" or "Disconnect_Click" or "DisconnectEndpoint_Click").ToArray();
        var app = Path.Combine(SourceTree.Root(), "src", "PodWin.App");
        var hosts = Directory.EnumerateFiles(app, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Split(Path.DirectorySeparatorChar).Any(s => s is "obj" or "bin"))
            .Where(path => !Path.GetFileName(path).StartsWith("NetworkAttachDialog.", StringComparison.Ordinal))
            .Where(path => File.ReadAllText(path).Contains("NetworkAttachDialog(", StringComparison.Ordinal))
            .Select(path => Path.GetFileName(path))
            .ToArray();
        var callers = Directory.EnumerateFiles(app, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Split(Path.DirectorySeparatorChar).Any(s => s is "obj" or "bin"))
            .Where(path => Regex.IsMatch(File.ReadAllText(path), @"\.(Connect|Disconnect)NetworkAsync\("))
            .Select(path => Path.GetFileName(path))
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(["Connect_Click", "DisconnectEndpoint_Click", "Disconnect_Click"], clicks.Order(StringComparer.Ordinal));
        Assert.Equal(["NetworksPage.xaml.cs"], hosts);
        // The page asks the window, the window asks the connection, and nothing else reaches the commands.
        Assert.Equal(["MainWindow.xaml.cs", "NetworksPage.xaml.cs"], callers);
        Assert.Contains("ContentDialog, IAsyncDisposable", DialogCode(), StringComparison.Ordinal);
    }

    [Fact]
    public void TheMenuOpensTheDialogOnlyFromACurrentListAndRunsTheChangeOnlyAfterAnAcceptedReview()
    {
        var click = Method(PageCode(), "private async Task ChooseAndChangeAsync(");

        Assert.Contains("Interlocked.CompareExchange(ref attachInFlight, 1, 0)", click, StringComparison.Ordinal);
        Assert.Contains("ViewModel.AttachmentPicker(row, action) is not { } picker", click, StringComparison.Ordinal);
        var accepted = click.IndexOf("dialog?.Accepted != true", StringComparison.Ordinal);
        var change = click.IndexOf("await ChangeAsync(picker.Request, xamlRoot);", StringComparison.Ordinal);
        Assert.True(accepted > 0 && change > accepted);
        Assert.Contains("ContentDialogPresenter.ShowOwnedAsync(", click, StringComparison.Ordinal);
        Assert.Contains("new NetworkAttachDialog(picker)", click, StringComparison.Ordinal);
        Assert.Contains("catch (OperationCanceledException) when (pages.AppLifetimeToken.IsCancellationRequested)", click,
            StringComparison.Ordinal);
        Assert.Contains("Volatile.Write(ref attachInFlight, 0);", click, StringComparison.Ordinal);
        Assert.Matches(
            @"private async void Connect_Click\(object sender, RoutedEventArgs e\) =>\s+await ChooseAndChangeAsync\(sender, NetworkAttachmentAction\.Connect\);",
            PageCode());
        Assert.Matches(
            @"private async void Disconnect_Click\(object sender, RoutedEventArgs e\) =>\s+await ChooseAndChangeAsync\(sender, NetworkAttachmentAction\.Disconnect\);",
            PageCode());
    }

    [Fact]
    public void AnEndpointDisconnectNeedsTheButtonToBeOnClosesTheListFirstAndGoesThroughTheSameReview()
    {
        var click = Method(PageCode(), "private async void DisconnectEndpoint_Click(");

        Assert.Contains("!ViewModel.CanStartDisconnect(endpoint)", click, StringComparison.Ordinal);
        Assert.Contains("ViewModel.NetworkOf(endpoint) is not { } row", click, StringComparison.Ordinal);
        Assert.Contains("Interlocked.CompareExchange(ref attachInFlight, 1, 0)", click, StringComparison.Ordinal);
        var hide = click.IndexOf("openEndpointsFlyout?.Hide();", StringComparison.Ordinal);
        var change = click.IndexOf("await ChangeAsync(new(NetworkAttachmentAction.Disconnect, row.Id, endpoint.Id), XamlRoot);",
            StringComparison.Ordinal);
        Assert.True(hide > 0 && change > hide);
        Assert.Contains("Volatile.Write(ref attachInFlight, 0);", click, StringComparison.Ordinal);

        var change2 = Method(PageCode(), "private async Task ChangeAsync(");
        Assert.Contains("pages.ConnectNetworkAsync(request, xamlRoot)", change2, StringComparison.Ordinal);
        Assert.Contains("pages.DisconnectNetworkAsync(request, xamlRoot)", change2, StringComparison.Ordinal);
    }

    [Fact]
    public void ADialogThatAMenuOpenedGivesTheFocusBackToTheButtonOfTheSameRow()
    {
        var code = PageCode();
        Assert.Contains("rowActionsOpener = menu.Target as Control;", Method(code, "private void RowActions_Opening("),
            StringComparison.Ordinal);
        foreach (var (method, opener) in new[]
                 {
                     ("private async void Delete_Click(", "var opener = rowActionsOpener;"),
                     ("private async Task ChooseAndChangeAsync(", "var opener = rowActionsOpener;"),
                     ("private async void DisconnectEndpoint_Click(", "var opener = openEndpointsFlyout?.Target as Control;")
                 })
        {
            var click = Method(code, method);
            var taken = click.IndexOf(opener, StringComparison.Ordinal);
            var wait = click.IndexOf("await ", StringComparison.Ordinal);
            // The menu can close and another can open while the dialog is up, so its button is taken first.
            Assert.True(taken > 0 && wait > taken, method);
            Assert.True(click.IndexOf("ReturnFocusToOpener(opener, row", StringComparison.Ordinal) > wait, method);
        }

        // WinUI can leave the focus on a control after the page, such as the log button of the window. Only a dialog that has
        // just closed says so: after a change ran, the same place can be the choice of a person.
        Assert.Contains("leftByWinUI = FocusManager.GetFocusedElement(xamlRoot);",
            Method(code, "private async Task ChooseAndChangeAsync("), StringComparison.Ordinal);
        Assert.Single(Regex.Matches(code, @"leftByWinUI = FocusManager"));
        Assert.Contains("IsParkedByWinUI(focused) || ReferenceEquals(focused, leftByWinUI)",
            SourceTree.Read(@"src\PodWin.App\FocusRestorer.cs"), StringComparison.Ordinal);
        // A list that changed or scrolled can show another network at the same button.
        Assert.Contains("!VisualTree.IsWithin(opener, container)", code, StringComparison.Ordinal);
        Assert.Contains("!ViewModel.Items.Contains(row, ReferenceEqualityComparer.Instance)", code, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryStarterWaitsForTheOperationOfTheWindowAndTheFlowsRunInsideItWithoutAskingAgain()
    {
        var attach = SourceTree.Read(@"src\PodWin.Presentation\NetworksViewModel.Attach.cs");
        var flow = Method(attach, "private async Task<bool> ChangeAttachmentAsync(");

        Assert.DoesNotContain("IsOperationRunning", flow, StringComparison.Ordinal);
        Assert.Equal(3, Regex.Count(attach, @"!IsOperationRunning &&"));
        Assert.Contains("!IsOperationRunning && Items.Contains(row, ReferenceEqualityComparer.Instance) && row.CanConnect;", attach,
            StringComparison.Ordinal);
        Assert.Contains("!IsOperationRunning && Items.Contains(row, ReferenceEqualityComparer.Instance) && row.CanDisconnect;", attach,
            StringComparison.Ordinal);
        Assert.Contains("!IsOperationRunning && endpoint.CanDisconnect &&", attach, StringComparison.Ordinal);
        Assert.Contains("var allowed = action == NetworkAttachmentAction.Connect ? CanStartConnect(row) : CanStartDisconnect(row);", attach,
            StringComparison.Ordinal);
    }

    // ---- the window and the connection ----

    [Fact]
    public void TheWindowRunsOneConnectAndOneDisconnectEachThroughTheOperationGate()
    {
        var main = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs");
        foreach (var (name, flow, command) in new[]
                 { ("Connect", "ConnectAsync", "ConnectNetworkAsync"), ("Disconnect", "DisconnectAsync", "DisconnectNetworkAsync") })
        {
            var body = Lambda(main, $"private Task {name}NetworkAsync(");

            Assert.Contains("RunOperationAsync(", body, StringComparison.Ordinal);
            Assert.Contains("var context = NetworkCapabilityContext();", body, StringComparison.Ordinal);
            Assert.Equal(1, Regex.Count(body, $@"viewModel\.Networks\.{flow}\("));
            Assert.Equal(1, Regex.Count(body, $@"connection\.{command}\("));
            Assert.Contains("ContentDialogPresenter.ConfirmAsync(xamlRoot, content, cancellation)", body, StringComparison.Ordinal);
            Assert.Contains("connection.ReadNetworkInventoryAsync(session, context, readToken)", body, StringComparison.Ordinal);
            Assert.Contains($"{name}NetworkAsync = {name}NetworkAsync,", main, StringComparison.Ordinal);
        }

        var shell = SourceTree.Read(@"src\PodWin.App\ShellPages.cs");
        Assert.Contains("Func<NetworkAttachmentRequest, XamlRoot?, Task> ConnectNetworkAsync", shell, StringComparison.Ordinal);
        Assert.Contains("Func<NetworkAttachmentRequest, XamlRoot?, Task> DisconnectNetworkAsync", shell, StringComparison.Ordinal);
    }

    [Fact]
    public void TheConnectionConfirmsTheExactSessionWithTheGateOfDeleteBeforeEachCommand()
    {
        var connection = SourceTree.Read(@"src\PodWin.Presentation\ConnectionService.cs");
        foreach (var (method, command) in new[]
                 { ("ConnectNetworkAsync", "ConnectAsync"), ("DisconnectNetworkAsync", "DisconnectAsync") })
        {
            var body = Method(connection, $"public async Task<NetworkMutationExecutionResult> {method}(");

            Assert.Contains("ConfirmBeforeChangeAsync(plan.Session, RuntimeOperation.NetworkRemove, cancellationToken)", body,
                StringComparison.Ordinal);
            var confirm = body.IndexOf("ConfirmBeforeChangeAsync(", StringComparison.Ordinal);
            var run = body.IndexOf($"new NetworkMutationService(client).{command}(", StringComparison.Ordinal);
            Assert.True(confirm > 0 && run > confirm);
        }

        // The one step that every change runs first: the connection, then the gate and the identity of the session, then
        // the connection again. ConnectionServiceTests runs it on the real service.
        var step = Method(connection, "private async Task ConfirmBeforeChangeAsync(");
        var first = step.IndexOf("RequireConnection(session)", StringComparison.Ordinal);
        var identity = step.IndexOf("ConfirmSessionAsync(session, operation, cancellationToken, currentGeneration)",
            StringComparison.Ordinal);
        var again = step.IndexOf("RequireConnection(session, currentGeneration)", StringComparison.Ordinal);
        Assert.True(first > 0 && identity > first && again > identity);
    }

    [Fact]
    public void NothingInTheAttachCodeCanPruneForceOrChangeMoreThanOneContainerAtATime()
    {
        var builder = SourceTree.Read(@"src\PodWin.Core\NetworkMutationCommandBuilder.cs");
        var service = SourceTree.Read(@"src\PodWin.Core\NetworkAttachment.cs");
        var port = SourceTree.Read(@"src\PodWin.Core\ResourceCreationPort.cs");
        string[] methods =
        [
            Method(builder, "public static IReadOnlyList<string> BuildConnect("),
            Method(builder, "public static IReadOnlyList<string> BuildDisconnect("),
            Method(port, "public async Task<NetworkMutationPortStatus> ConnectNetworkAsync("),
            Method(port, "public async Task<NetworkMutationPortStatus> DisconnectNetworkAsync(")
        ];
        string[] files =
        [
            service,
            SourceTree.Read(@"src\PodWin.Presentation\NetworkAttachmentPickerViewModel.cs"),
            SourceTree.Read(@"src\PodWin.Presentation\NetworksViewModel.Attach.cs"),
            SourceTree.Read(@"src\PodWin.App\NetworkAttachDialog.xaml.cs"),
            SourceTree.Read(@"src\PodWin.App\NetworkAttachDialog.xaml")
        ];

        // The comments name what PodWin doesn't send, so the options are checked in the code of the methods; the
        // tests of the argument lists compare them exactly.
        Assert.All(methods, source => Assert.False(
            Regex.IsMatch(source, @"prune|--force|""-f""|""rm""|--ip|--link|--driver|--label|--opt", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
            source[..Math.Min(80, source.Length)]));
        Assert.All(files, source => Assert.False(
            Regex.IsMatch(source, @"prune|--force|""-f""|""rm""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
            source[..Math.Min(80, source.Length)]));
    }
}

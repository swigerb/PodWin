using System.Text.RegularExpressions;
using System.Xml.Linq;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// Structural pins for the Run form dialog and its production host wiring.
public sealed class ContainerRunUiContractTests
{
    private static readonly XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
    private const string automationId = "AutomationProperties.AutomationId";
    private static readonly string[] locales = ["en-US", "de-DE", "es-ES", "fr-FR", "ja-JP"];

    private static XDocument Dialog() =>
        XDocument.Parse(SourceTree.Read(@"src\PodWin.App\ContainerRunDialog.xaml"));

    private static string DialogCode() =>
        SourceTree.Read(@"src\PodWin.App\ContainerRunDialog.xaml.cs");

    private static XElement ById(XDocument doc, string id) =>
        doc.Descendants().Single(e => (string?)e.Attribute(automationId) == id);

    private static Dictionary<string, string> Resources(string locale) =>
        XDocument.Load(Path.Combine(
                SourceTree.Root(), "src", "PodWin.App", "Strings", locale, "Resources.resw"))
            .Root!.Elements("data")
            .ToDictionary(e => (string)e.Attribute("name")!, e => (string)e.Element("value")!);

    private static readonly HashSet<string> interactiveNames = new(StringComparer.Ordinal)
    {
        "TextBox", "NumberBox", "ToggleSwitch", "PasswordBox", "ComboBox", "CheckBox", "Button", "ToggleButton",
        "HyperlinkButton", "Expander"
    };

    private static bool InTemplate(XElement element) => element.Ancestors().Any(a => a.Name.LocalName == "DataTemplate");

    // The controls of the form itself. The controls of a row live in a data template and are checked on their own.
    private static XElement[] Interactive(XDocument doc) =>
        [.. doc.Descendants().Where(e => interactiveNames.Contains(e.Name.LocalName) && !InTemplate(e))];

    private static XElement[] TemplateControls(XDocument doc) =>
        [.. doc.Descendants().Where(e => interactiveNames.Contains(e.Name.LocalName) && InTemplate(e))];

    [Fact]
    public void FormDialogDefaultsToCloseAndBindsReview()
    {
        var root = Dialog().Root!;

        Assert.Equal("Close", (string?)root.Attribute("DefaultButton"));
        Assert.Equal("{x:Bind ViewModel.IsRunEnabled, Mode=OneWay}",
            (string?)root.Attribute("IsPrimaryButtonEnabled"));
        Assert.Equal("ContainerRunDialog", (string?)root.Attribute(xaml + "Uid"));
        Assert.Equal("ContainerRunDialog", (string?)root.Attribute(automationId));
        Assert.Equal("PodWin.App.ContainerRunDialog", (string?)root.Attribute(xaml + "Class"));
        Assert.Equal("Review", Resources("en-US")["ContainerRunDialog.PrimaryButtonText"]);
    }

    [Fact]
    public void DialogFocusesNameFirstAndNamesTheReviewButtonWhenOpened()
    {
        var code = DialogCode();

        Assert.Contains("GetTemplateChild(\"PrimaryButton\")", code, StringComparison.Ordinal);
        Assert.Contains("\"ContainerRunReview\"", code, StringComparison.Ordinal);
        Assert.Contains("NameBox.Focus(FocusState.Programmatic)", code, StringComparison.Ordinal);
        Assert.Equal("NameBox", (string?)ById(Dialog(), "ContainerRunName").Attribute(xaml + "Name"));
    }

    [Fact]
    public void ArmUnavailableExplanationIsVisible()
    {
        var bar = ById(Dialog(), "ContainerRunUnavailable");

        Assert.Equal("InfoBar", bar.Name.LocalName);
        Assert.Equal("ContainerRunUnavailable", (string?)bar.Attribute(xaml + "Uid"));
        Assert.Equal("Warning", (string?)bar.Attribute("Severity"));
        Assert.Equal("False", (string?)bar.Attribute("IsClosable"));
        Assert.Equal("{x:Bind ViewModel.UnavailableReason, Mode=OneWay}", (string?)bar.Attribute("Message"));
        Assert.Equal("{x:Bind local:ContainerRunDialog.Not(ViewModel.IsAvailable), Mode=OneWay}",
            (string?)bar.Attribute("IsOpen"));
        Assert.Contains("public static bool Not(bool value) => !value;", DialogCode(), StringComparison.Ordinal);
    }

    [Fact]
    public void InputsBindTwoWayToTheViewModel()
    {
        var doc = Dialog();

        Assert.Equal("{x:Bind ViewModel.Name, Mode=TwoWay, UpdateSourceTrigger=PropertyChanged}",
            (string?)ById(doc, "ContainerRunName").Attribute("Text"));
        Assert.Equal("{x:Bind ViewModel.ArgumentsText, Mode=TwoWay, UpdateSourceTrigger=PropertyChanged}",
            (string?)ById(doc, "ContainerRunArguments").Attribute("Text"));
        Assert.Equal("{x:Bind ViewModel.PublishPort, Mode=TwoWay}",
            (string?)ById(doc, "ContainerRunPublish").Attribute("IsOn"));
    }

    [Theory]
    [InlineData("ContainerRunHostPort", "ViewModel.HostPortValue")]
    [InlineData("ContainerRunContainerPort", "ViewModel.ContainerPortValue")]
    public void PortBoxesAreGatedByThePublishToggleAndBindTwoWayToTheirOwnValue(string id, string path)
    {
        var box = ById(Dialog(), id);

        Assert.Equal("{x:Bind ViewModel.PublishPort, Mode=OneWay}", (string?)box.Attribute("IsEnabled"));
        Assert.Equal($"{{x:Bind {path}, Mode=TwoWay}}", (string?)box.Attribute("Value"));
        Assert.Null(box.Attribute("ValueChanged"));
        Assert.Equal("1", (string?)box.Attribute("Minimum"));
        Assert.Equal("65535", (string?)box.Attribute("Maximum"));
        Assert.DoesNotContain("(int)", DialogCode(), StringComparison.Ordinal);
    }

    [Fact]
    public void EveryPortBoxTurnsItsNumberIntoAPortOnlyThroughTheOnePortRule()
    {
        var model = SourceTree.Read(@"src\PodWin.Presentation\ContainerRunViewModel.cs");
        var row = SourceTree.Read(@"src\PodWin.Presentation\RunFormRows.cs");

        Assert.Contains("set => HostPort = RunPortInput.FromNumberBox(value);", model, StringComparison.Ordinal);
        Assert.Contains("set => ContainerPort = RunPortInput.FromNumberBox(value);", model, StringComparison.Ordinal);
        Assert.Contains("set => HostPort = RunPortInput.FromNumberBox(value);", row, StringComparison.Ordinal);
        Assert.Contains("set => ContainerPort = RunPortInput.FromNumberBox(value);", row, StringComparison.Ordinal);
        Assert.DoesNotContain("(int)", row, StringComparison.Ordinal);
    }

    [Fact]
    public void ArgumentsHelperTextUsesTheNoShellString()
    {
        var helper = Dialog().Descendants().Single(e => (string?)e.Attribute(xaml + "Uid") == "ContainerRunArgumentsHelp");

        Assert.Equal("TextBlock", helper.Name.LocalName);
        Assert.Equal("One argument per line. No shell.", Resources("en-US")["ContainerRunArgumentsHelp.Text"]);
    }

    [Fact]
    public void ReviewClickAcceptsOnlyWhenTheFormIsValid()
    {
        var code = DialogCode();
        var start = code.IndexOf("Dialog_PrimaryButtonClick(", StringComparison.Ordinal);
        var body = code[start..code.IndexOf('}', start)].ReplaceLineEndings(" ");

        Assert.Contains("Accepted = ViewModel.IsRunEnabled;", body, StringComparison.Ordinal);
        Assert.Contains("args.Cancel = !Accepted;", body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(8080.0, 8080)]
    [InlineData(1.0, 1)]
    [InlineData(65535.0, 65535)]
    [InlineData(8080.9, null)]
    [InlineData(0.0, null)]
    [InlineData(65536.0, null)]
    [InlineData(double.NaN, null)]
    [InlineData(double.PositiveInfinity, null)]
    public void PortInputRefusesAnythingThatIsNotAWholePortNumber(double value, int? expected) =>
        Assert.Equal(expected, RunPortInput.FromNumberBox(value));

    [Theory]
    [InlineData("ContainerRunName", "NameBox", "ContainerRunNameError", "Name")]
    [InlineData("ContainerRunArguments", "ArgumentsBox", "ContainerRunArgumentsError", "Arguments")]
    public void AFieldMessageFollowsItsFieldAndDescribesIt(string field, string name, string message, string property)
    {
        var doc = Dialog();
        var control = ById(doc, field);
        var text = control.ElementsAfterSelf().First();

        Assert.Equal(message, (string?)text.Attribute(automationId));
        Assert.Equal($"{{x:Bind ViewModel.Messages.{property}, Mode=OneWay}}", (string?)text.Attribute("Text"));
        Assert.Equal(name, (string?)control.Attribute(xaml + "Name"));
        Assert.Contains($"({name}, {property}Error)", DialogCode(), StringComparison.Ordinal);
    }

    [Fact]
    public void PortMessagesFollowThePortFieldsAndEveryFieldIsDescribedByItsMessage()
    {
        var doc = Dialog();
        var ports = ById(doc, "ContainerRunHostPort").Parent!;

        Assert.Equal(["ContainerRunHostPortError", "ContainerRunContainerPortError", "ContainerRunHostPortNote", "ContainerRunPortsNote"],
            ports.ElementsAfterSelf().Select(e => (string?)e.Attribute(automationId)));
        Assert.Contains("(HostPortBox, HostPortError), (ContainerPortBox, ContainerPortError)", DialogCode(),
            StringComparison.Ordinal);
        Assert.Contains("AutomationProperties.GetDescribedBy(field).Add(message);", DialogCode(), StringComparison.Ordinal);
    }

    [Fact]
    public void TheReviewHintIsOutsideTheScrollAreaAndIsTheOnlyLiveRegion()
    {
        var doc = Dialog();
        var hint = ById(doc, "ContainerRunReviewHint");

        Assert.DoesNotContain(hint.Ancestors(), e => e.Name.LocalName == "ScrollViewer");
        Assert.Equal("{x:Bind ViewModel.ReviewHint, Mode=OneWay}", (string?)hint.Attribute("Text"));
        Assert.Equal("Polite", (string?)hint.Attribute("AutomationProperties.LiveSetting"));
        Assert.Same(hint, Assert.Single(doc.Descendants(), e => e.Attribute("AutomationProperties.LiveSetting") is not null));
    }

    [Fact]
    public void TheHintIsAnnouncedAfterTypingPauses()
    {
        var code = DialogCode();
        var changed = Method(code, "private void ViewModel_PropertyChanged(").ReplaceLineEndings("\n");
        var tick = Method(code, "private void AnnounceTimer_Tick(");

        Assert.Contains("nameof(ContainerRunViewModel.Validation)", changed, StringComparison.Ordinal);
        Assert.Contains("announceTimer.Stop();\n            announceTimer.Start();", changed, StringComparison.Ordinal);
        Assert.DoesNotContain("LiveRegionChanged", changed, StringComparison.Ordinal);
        Assert.Contains("announcement.NewAmong(ViewModel.CurrentMessages)", tick, StringComparison.Ordinal);
        Assert.Contains("RaiseAutomationEvent(AutomationEvents.LiveRegionChanged)", tick, StringComparison.Ordinal);
        Assert.Contains("announceTimer.IsRepeating = false;", code, StringComparison.Ordinal);
        Assert.Contains("announceTimer.Tick -= AnnounceTimer_Tick;", code, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryNewMessageIsAnnouncedOnceNotOnlyTheFirstOne()
    {
        var code = DialogCode();
        var tick = Regex.Replace(Method(code, "private void AnnounceTimer_Tick("), @"\s+", " ");

        // What the form says when it opens is already known, so only a later message is new.
        Assert.Contains("announcement = new(ViewModel.CurrentMessages);", code, StringComparison.Ordinal);
        Assert.Contains("var fresh = announcement.NewAmong(ViewModel.CurrentMessages);", tick, StringComparison.Ordinal);
        // The Review hint reads out its own messages. Every other new message sits beside its field and is sent politely.
        Assert.Contains("var beside = fresh.Where(message => !ViewModel.IsInReviewHint(message)).ToArray();", tick,
            StringComparison.Ordinal);
        Assert.Contains("if (beside.Length < fresh.Count) peer?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);",
            tick, StringComparison.Ordinal);
        Assert.Contains("AutomationNotificationKind.Other, AutomationNotificationProcessing.MostRecent,", tick,
            StringComparison.Ordinal);
        Assert.DoesNotContain("Important", tick, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryControlIsInsideOneBoundedScrollArea()
    {
        var doc = Dialog();
        var scroll = Assert.Single(doc.Descendants(), e => e.Name.LocalName == "ScrollViewer");

        Assert.Equal("Auto", (string?)scroll.Attribute("VerticalScrollBarVisibility"));
        Assert.Null(scroll.Attribute("MaxHeight"));
        Assert.True(double.Parse((string)scroll.Parent!.Attribute("MaxHeight")!,
            System.Globalization.CultureInfo.InvariantCulture) <= 600);
        Assert.Equal(["*", "Auto"], scroll.Parent!.Elements().First().Elements().Select(row => (string?)row.Attribute("Height")));
        Assert.All(Interactive(doc), control => Assert.Contains(control.Ancestors(), a => a == scroll));
    }

    // At the smallest window and 200% text a body of 560 DIP is taller than the window leaves room for, and the reason that
    // Review is off and the buttons would be pushed out of the window. The body follows the window, as in the other form dialogs.
    [Fact]
    public void TheBodyIsKeptInsideTheWindowSoTheReasonAndTheButtonsStayInView()
    {
        var doc = Dialog();
        var body = Assert.Single(doc.Descendants(), e => (string?)e.Attribute(xaml + "Name") == "DialogBody");
        var code = DialogCode();

        Assert.Equal("560", (string?)body.Attribute("MaxHeight"));
        Assert.Same(body, Assert.Single(doc.Descendants(), e => e.Name.LocalName == "ScrollViewer").Parent);
        Assert.Same(body, ById(doc, "ContainerRunReviewHint").Parent);
        Assert.Contains("viewport = new(this, DialogBody);", code, StringComparison.Ordinal);
        Assert.Contains("viewport.Dispose();", Method(code, "public ValueTask DisposeAsync()"), StringComparison.Ordinal);
    }

    [Fact]
    public void EveryInteractiveControlHasAnIdAnAccessibleNameAndTabOrder()
    {
        var doc = Dialog();
        var en = Resources("en-US");
        var controls = Interactive(doc);

        Assert.Equal(
            ["ContainerRunGroupCommand", "ContainerRunCommandBox", "ContainerRunCommandFill",
                "ContainerRunName", "ContainerRunArguments", "ContainerRunPublish",
                "ContainerRunHostPort", "ContainerRunContainerPort",
                "ContainerRunGroupMorePorts", "ContainerRunAddPort",
                "ContainerRunGroupEnvironment", "ContainerRunAddEnvironment",
                "ContainerRunGroupMounts", "ContainerRunAddFolder", "ContainerRunAddVolume",
                "ContainerRunGroupAdvanced", "ContainerRunWorkingDirectory", "ContainerRunRestart",
                "ContainerRunGroupPresets", "ContainerRunPresetStartNew", "ContainerRunPresetPick", "ContainerRunPresetName",
                "ContainerRunPresetIncludeHidden", "ContainerRunPresetApply", "ContainerRunPresetSave",
                "ContainerRunPresetRename", "ContainerRunPresetDelete", "ContainerRunPresetPromptCancel",
                "ContainerRunPresetPromptConfirm"],
            controls.Select(c => (string?)c.Attribute(automationId)));
        foreach (var control in controls)
        {
            Assert.Null(control.Attribute("TabIndex"));
            Assert.NotEqual("False", (string?)control.Attribute("IsTabStop"));
            var uid = (string?)control.Attribute(xaml + "Uid");
            // A control is named by its own resource, by the text of its header or content, or by the text that it holds.
            var named = (uid is not null && (en.ContainsKey(uid + ".AutomationProperties.Name") || en.ContainsKey(uid + ".Header") ||
                    en.ContainsKey(uid + ".Content"))) ||
                control.Attribute("Header") is not null || control.Attribute("Content") is not null ||
                control.Descendants().Any(d => (string?)d.Attribute(xaml + "Uid") is { } textUid && en.ContainsKey(textUid + ".Text"));
            Assert.True(named, (string?)control.Attribute(automationId));
        }

        foreach (var id in new[] { "ContainerRunName", "ContainerRunArguments", "ContainerRunPublish",
                     "ContainerRunHostPort", "ContainerRunContainerPort" })
        {
            var uid = (string)ById(doc, id).Attribute(xaml + "Uid")!;
            Assert.True(en.ContainsKey(uid + ".AutomationProperties.Name"), uid);
        }
    }

    // A box that takes several lines grows with its text unless it is bounded. Enter near the top of a box that is taller than the
    // view then moves everything below it, which the reveal counts as a change of the page, and its next look pulls the view
    // from the caret back to the message. A bounded box scrolls its text inside itself, so the caret stays where it is.
    [Fact]
    public void EveryBoxOfTheFormThatTakesSeveralLinesIsBoundedSoThatTheCaretScrollsInsideItAndNotTheForm()
    {
        var doc = Dialog();
        var boxes = doc.Descendants()
            .Where(e => e.Name.LocalName == "TextBox" &&
                ((string?)e.Attribute("AcceptsReturn") == "True" || (string?)e.Attribute("TextWrapping") == "Wrap"))
            .ToArray();

        Assert.Equal(["ContainerRunCommandBox", "ContainerRunArguments"], boxes.Select(box => (string?)box.Attribute(automationId)));
        Assert.All(boxes, box =>
        {
            // A box without a height is not bounded either: a missing value is NaN, and NaN is not at most 144.
            var max = Height(box, "MaxHeight");
            Assert.True(max <= 144, $"MaxHeight of {(string?)box.Attribute(automationId)} is {max}.");
            Assert.True(max >= Height(box, "MinHeight"), "MaxHeight is below MinHeight, or MinHeight is not set.");
            Assert.Equal("Auto", (string?)box.Attribute("ScrollViewer.VerticalScrollBarVisibility"));
        });
    }

    private static double Height(XElement box, string name) =>
        double.TryParse((string?)box.Attribute(name), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var value)
            ? value
            : double.NaN;

    [Fact]
    public void ArgumentsAreMultilineMonospaceAndThePortUsesNoAddressField()
    {
        var doc = Dialog();
        var arguments = ById(doc, "ContainerRunArguments");

        Assert.Equal("True", (string?)arguments.Attribute("AcceptsReturn"));
        Assert.Contains("PodWinMonospaceFont", (string?)arguments.Attribute("FontFamily"), StringComparison.Ordinal);
        Assert.Equal("One argument per line. No shell.", Resources("en-US")["ContainerRunArgumentsHelp.Text"]);
        Assert.Equal(2, doc.Descendants().Count(e => e.Name.LocalName == "NumberBox" && !InTemplate(e)));
        Assert.Equal(
            ["ContainerRunCommandBox", "ContainerRunName", "ContainerRunArguments", "ContainerRunWorkingDirectory", "ContainerRunPresetName"],
            doc.Descendants().Where(e => e.Name.LocalName == "TextBox" && !InTemplate(e))
                .Select(e => (string?)e.Attribute(automationId)));
        var host = ById(doc, "ContainerRunHostAddress");
        Assert.Equal("TextBlock", host.Name.LocalName);
        Assert.Equal("127.0.0.1", Resources("en-US")["ContainerRunHostAddress.Text"]);
    }

    [Fact]
    public void DialogOnlyClosesWithAResultAndNeverRunsAnything()
    {
        var code = DialogCode();
        var markup = SourceTree.Read(@"src\PodWin.App\ContainerRunDialog.xaml");

        Assert.Contains("public bool Accepted", code, StringComparison.Ordinal);
        foreach (var forbidden in new[] { "ConfirmReview", "ExecuteConfirmedAsync", "RunContainerAsync", "ConfirmedPlan" })
        {
            Assert.DoesNotContain(forbidden, code, StringComparison.Ordinal);
            Assert.DoesNotContain(forbidden, markup, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void EveryUidResourceExistsWithTextInEveryLocale()
    {
        var uids = Dialog().Descendants().Select(e => (string?)e.Attribute(xaml + "Uid"))
            .Concat(Dialog().Root!.Attribute(xaml + "Uid") is { } root ? [root.Value] : [])
            .Where(uid => uid is not null).Select(uid => uid!).Distinct().ToArray();
        string[] extra =
        [
            "ImageRunAction.Text", "ImageRunAction.AutomationProperties.Name",
            "ContainerDetailsCopyContainerId", "PublishedPortOpenLabel.Text", "ContainerDetailsDialog.CloseButtonText"
        ];

        Assert.NotEmpty(uids);
        foreach (var locale in locales)
        {
            var resources = Resources(locale);
            foreach (var uid in uids)
                Assert.Contains(resources.Keys, key => key.StartsWith(uid + ".", StringComparison.Ordinal));
            foreach (var key in extra)
                Assert.False(string.IsNullOrWhiteSpace(resources.GetValueOrDefault(key)), $"{locale} {key}");
            foreach (var key in resources.Keys.Where(k => uids.Any(u => k.StartsWith(u + ".", StringComparison.Ordinal))))
                Assert.False(string.IsNullOrWhiteSpace(resources[key]), $"{locale} {key}");
        }

        var english = Resources("en-US");
        foreach (var locale in locales.Skip(1))
        {
            var other = Resources(locale);
            foreach (var key in english.Keys.Where(k => k.StartsWith("ContainerRunDialog.", StringComparison.Ordinal)
                         || k.StartsWith("ContainerRunName.", StringComparison.Ordinal)
                         || k.StartsWith("ContainerRunArguments", StringComparison.Ordinal)
                         || k.StartsWith("ContainerRunPublish.", StringComparison.Ordinal)
                         || k.StartsWith("ContainerRunHost", StringComparison.Ordinal)
                         || k.StartsWith("ContainerRunContainerPort.", StringComparison.Ordinal)
                         || k.StartsWith("ContainerRunUnavailable.", StringComparison.Ordinal)
                         || k.StartsWith("ContainerRunImageLabel.", StringComparison.Ordinal)))
                Assert.True(other.ContainsKey(key), $"{locale} {key}");
        }
    }

    private static string Page() => SourceTree.Read(@"src\PodWin.App\ImagesPage.xaml.cs");

    private static string MainSource() => SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs");

    private static string Method(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, signature);
        var end = Regex.Match(source[start..], @"\r?\n    \}\r?\n");
        Assert.True(end.Success, signature);
        return source[start..(start + end.Index)];
    }

    private static IEnumerable<string> AppSources() =>
        Directory.EnumerateFiles(Path.Combine(SourceTree.Root(), "src", "PodWin.App"), "*.*", SearchOption.AllDirectories)
            .Where(path => path.EndsWith(".cs", StringComparison.Ordinal) || path.EndsWith(".xaml", StringComparison.Ordinal))
            .Where(path => !path.Split(Path.DirectorySeparatorChar).Any(s => s is "obj" or "bin"));

    [Fact]
    public void DialogIsConstructedAndShownOnlyByTheImagesPage()
    {
        // Inverts the former negative pin: this slice is where the form dialog gains its single host.
        var hosts = AppSources()
            .Where(path => !Path.GetFileName(path).StartsWith("ContainerRunDialog.", StringComparison.Ordinal))
            .Where(path => File.ReadAllText(path).Contains("ContainerRunDialog(", StringComparison.Ordinal))
            .Select(path => Path.GetFileName(path)!)
            .ToArray();

        Assert.Equal(["ImagesPage.xaml.cs"], hosts);
        Assert.Contains("ContentDialogPresenter.ShowOwnedAsync(XamlRoot, () => dialog = new ContainerRunDialog(",
            Page(), StringComparison.Ordinal);
    }

    [Fact]
    public void FlyoutItemIsGatedByShowsContainerRun()
    {
        var item = XDocument.Parse(SourceTree.Read(@"src\PodWin.App\ImagesPage.xaml")).Descendants()
            .Single(e => (string?)e.Attribute(xaml + "Uid") == "ImageRunAction");

        Assert.Equal("{x:Bind RunAutomationId}", (string?)item.Attribute(automationId));
        Assert.Equal("Collapsed", (string?)item.Attribute("Visibility"));
        Assert.Equal("Run_Click", (string?)item.Attribute("Click"));
        var icon = item.Descendants().Single(e => e.Name.LocalName == "FontIcon");
        Assert.Equal("\uE768", (string?)icon.Attribute("Glyph"));
        Assert.Equal("Segoe Fluent Icons", (string?)icon.Attribute("FontFamily"));
        var page = Page();
        var gate = Method(page, "private bool ShowsContainerRun(");
        Assert.Contains("pages.ChannelCapabilities.ShowsContainerRun", gate, StringComparison.Ordinal);
        Assert.Contains("ViewModel.CanUseIdentity(row)", gate, StringComparison.Ordinal);
        Assert.Contains("!IsDangling(row)", gate, StringComparison.Ordinal);
        var opening = Method(page, "private void RowActions_Opening(");
        Assert.Contains("row.RunAutomationId", opening, StringComparison.Ordinal);
        Assert.Contains("ShowsContainerRun(row)", opening, StringComparison.Ordinal);
        Assert.Contains("Visibility.Visible", opening, StringComparison.Ordinal);
    }

    [Fact]
    public void RunClickReachesTheFlowOnlyAfterAnAcceptedFormAndGuardsReentry()
    {
        var click = Method(Page(), "private async void Run_Click(");

        Assert.Contains("Interlocked.CompareExchange(ref runInFlight", click, StringComparison.Ordinal);
        var accepted = click.IndexOf("dialog?.Accepted", StringComparison.Ordinal);
        var run = click.IndexOf("pages.RunContainerAsync(", StringComparison.Ordinal);
        Assert.True(accepted > 0 && run > accepted);
        Assert.Contains("ShowsContainerRun(row)", click, StringComparison.Ordinal);
        Assert.Contains("pages.AppLifetimeToken", click, StringComparison.Ordinal);
        Assert.Contains("catch (OperationCanceledException) when (pages.AppLifetimeToken.IsCancellationRequested)",
            click, StringComparison.Ordinal);
        var lifetime = click.IndexOf("!pages.AppLifetimeToken.IsCancellationRequested", StringComparison.Ordinal);
        var result = click.IndexOf("ContainerRunResultDialog.PresentAsync(", StringComparison.Ordinal);
        Assert.True(lifetime > run && result > lifetime);
        Assert.Contains("ContainerRunFlowStatus.Completed", click, StringComparison.Ordinal);
    }

    [Fact]
    public void ReviewUsesTheConsentPresenterWithPlanContent()
    {
        var body = Method(MainSource(), "private async Task<ContainerRunFlowResult> RunContainerAsync(");

        Assert.Contains("ContainerRunComposition.RunAsync(", body, StringComparison.Ordinal);
        Assert.Contains("containerRunFlow", body, StringComparison.Ordinal);
        Assert.Contains("ContentDialogPresenter.ConfirmAsync(", body, StringComparison.Ordinal);
        Assert.Contains("\"ContainerRunReviewDialog\"", body, StringComparison.Ordinal);
        foreach (var forbidden in new[]
                 {
                     "new ContentDialog", "BuildPreview", "ContainerRunCommandBuilder", "CliArguments",
                     "ContainerRunConfiguration", "ArgumentsText"
                 })
            Assert.DoesNotContain(forbidden, body, StringComparison.Ordinal);
    }

    [Fact]
    public void ReviewDialogResultIsForwardedAsConsentWithoutWrapping()
    {
        var body = Method(MainSource(), "private async Task<ContainerRunFlowResult> RunContainerAsync(");
        var start = body.IndexOf("Confirm:", StringComparison.Ordinal);
        var end = body.IndexOf("ReadInventory:", StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start);
        var confirm = body[start..end];

        // Esc, Close and a missing XamlRoot make ConfirmAsync return false; any wrapper could turn that into consent.
        // The whole statement is pinned, so ContinueWith(...), conditionals and other variants cannot slip past.
        Assert.Equal(
            "Confirm: (content, t) => ContentDialogPresenter.ConfirmAsync(xamlRoot, content, t, dialog => AutomationProperties.SetAutomationId(dialog, \"ContainerRunReviewDialog\")),",
            System.Text.RegularExpressions.Regex.Replace(confirm, @"\s+", " ").Trim());
        foreach (var wrapper in new[] { "async", "await", "return", "true", "false", "??", "||", "&&", "!", "ContinueWith" })
            Assert.DoesNotContain(wrapper, confirm, StringComparison.Ordinal);
    }

    [Fact]
    public void RunReadinessComparesOwnerModelAndConnectedTargets()
    {
        var body = Method(MainSource(), "private async Task<ContainerRunFlowResult> RunContainerAsync(");
        var ready = body[body.IndexOf("IsOwnerReady:", StringComparison.Ordinal)..body.IndexOf("Confirm:", StringComparison.Ordinal)];

        Assert.Contains("channelCapabilities.SupportsContainerRun", ready, StringComparison.Ordinal);
        Assert.Contains("SessionState.Running", ready, StringComparison.Ordinal);
        Assert.Contains("owner.Target == model.Target", ready, StringComparison.Ordinal);
        Assert.Contains("model.Target == connectedSession", ready, StringComparison.Ordinal);
        Assert.DoesNotContain("#if PODWIN_UI_SMOKE", ready, StringComparison.Ordinal);
    }

    [Fact]
    public void RunUsesOneFlowAndPassesTheOwnerRunPortUnwrapped()
    {
        var main = MainSource();
        var body = Method(main, "private async Task<ContainerRunFlowResult> RunContainerAsync(");

        Assert.DoesNotContain("new ContainerRunFlow(", main, StringComparison.Ordinal);
        Assert.Contains("private readonly ContainerRunFlow containerRunFlow = new();", main, StringComparison.Ordinal);
        Assert.Contains("Run: ownedSession.RunContainerAsync,", body, StringComparison.Ordinal);
        Assert.Single(Regex.Matches(body, @"ownedSession\.RunContainerAsync"));
        Assert.Contains("isAvailable", Method(main, "private ContainerRunViewModel CreateContainerRunViewModel("),
            StringComparison.Ordinal);
        Assert.Contains("channelCapabilities.SupportsContainerRun",
            Method(main, "private ContainerRunViewModel CreateContainerRunViewModel("), StringComparison.Ordinal);
        Assert.True(PodWinChannelCapabilities.Direct.SupportsContainerRun);
        Assert.True(PodWinChannelCapabilities.Store.SupportsContainerRun);
    }

    [Fact]
    public void OnlyTheRunClickHandlerCanReachTheOwnerRun()
    {
        var withOwnerRun = AppSources()
            .Where(path => Regex.IsMatch(File.ReadAllText(path), @"ownedSession\.RunContainerAsync|\.RunContainerAsync\("))
            .Select(path => Path.GetFileName(path)!)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(["ImagesPage.xaml.cs", "MainWindow.xaml.cs"], withOwnerRun);
        Assert.Single(Regex.Matches(Page(), @"pages\.RunContainerAsync\("));
        var mcpRunCalls = Directory.EnumerateFiles(Path.Combine(SourceTree.Root(), "src", "PodWin.McpServer"), "*.cs",
                SearchOption.AllDirectories)
            .Count(path => File.ReadAllText(path).Contains("RunContainerAsync", StringComparison.Ordinal));
        Assert.Equal(0, mcpRunCalls);
    }

    [Fact]
    public void ResultIsMarshaledToTheUiThreadBeforeBinding()
    {
        var composition = SourceTree.Read(@"src\PodWin.Presentation\ContainerRunComposition.cs");
        var body = Method(MainSource(), "private async Task<ContainerRunFlowResult> RunContainerAsync(");

        Assert.Contains("ui.InvokeAsync(() => host.Confirm(", composition, StringComparison.Ordinal);
        Assert.Contains("ui.InvokeAsync(() => host.RefreshContainers(", composition, StringComparison.Ordinal);
        Assert.Contains("ui.InvokeAsync(() => host.InspectContainer(", composition, StringComparison.Ordinal);
        Assert.Contains("ui.InvokeAsync(() => Task.FromResult(outcome))", composition, StringComparison.Ordinal);
        Assert.Contains("runUi", body, StringComparison.Ordinal);
        Assert.Contains("new DispatcherRunUiThread(DispatcherQueue)", MainSource(), StringComparison.Ordinal);
        var dispatcher = SourceTree.Read(@"src\PodWin.App\DispatcherRunUiThread.cs");
        Assert.Contains("HasThreadAccess", dispatcher, StringComparison.Ordinal);
        Assert.Contains("TryEnqueue(", dispatcher, StringComparison.Ordinal);
        Assert.DoesNotContain(".Result", dispatcher, StringComparison.Ordinal);
        Assert.DoesNotContain(".Wait(", dispatcher, StringComparison.Ordinal);
    }

    [Fact]
    public void ResultDialogOffersNoDeleteOrRetry()
    {
        var code = SourceTree.Read(@"src\PodWin.App\ContainerRunResultDialog.cs");

        foreach (var required in new[]
                 {
                     "RequestedTheme = DialogTheme.Of(", "DefaultButton = ContentDialogButton.Close",
                     "\"ContainerRunResultDialog\"", "ContainerRunOutcomePresenter.Report(",
                     "ContainerRunOutcomePresenter.Refresh(flow.PostRun)", "new OutcomeBar",
                     "ClipboardWriteOptions.Private", "args.Cancel = true", "Link?.Url", "LaunchPortLinkAsync(",
                     "ContentDialogPresenter.ShowAsync("
                 })
            Assert.Contains(required, code, StringComparison.Ordinal);
        foreach (var forbidden in new[] { "Delete", "Retry", "Again", "Remove", "ContainerMutation" })
            Assert.DoesNotContain(forbidden, code, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(4, Regex.Count(code, @"ButtonText = "));
        // The way to a container is a look at it, for a Run that isn't running, and only while its session is connected.
        Assert.Contains("if (result.Outcome != OrdinaryContainerRunOutcome.Running)", code, StringComparison.Ordinal);
        Assert.Contains("flow.Trace.Container is null", code, StringComparison.Ordinal);
        // A read that the person asks for here is compared with the list from before the Run too.
        Assert.Contains("flow = flow.WithLaterRead(pages.Main.Containers.InventoryItems);", code, StringComparison.Ordinal);
        Assert.Contains("pages.IsConnectedTo(target))", code, StringComparison.Ordinal);
    }

    [Fact]
    public void ResultDialogOpensTheLogAfterItClosedAndNeverAtTheEntryOfAnOlderRun()
    {
        var code = SourceTree.Read(@"src\PodWin.App\ContainerRunResultDialog.cs");

        Assert.Contains("logEntry = flow.Dispatched ? pages.LastRunFailure() : null;", code, StringComparison.Ordinal);
        Assert.Contains("\"ContainerRunResultViewLogs\"", code, StringComparison.Ordinal);
        Assert.True(code.IndexOf("await pages.ShowLogsAsync(logEntry);", StringComparison.Ordinal) >
            code.IndexOf("await ContentDialogPresenter.ShowAsync(", StringComparison.Ordinal));
    }

    [Fact]
    public void RunUiThreadRunsInlineOnlyWhenAlreadyOnTheDispatcherThread()
    {
        var dispatcher = SourceTree.Read(@"src\PodWin.App\DispatcherRunUiThread.cs").ReplaceLineEndings("\n");

        Assert.Contains("if (queue.HasThreadAccess)\n            return work();\n", dispatcher, StringComparison.Ordinal);
    }

    [Fact]
    public void FinalResultMarshalCommentDoesNotClaimThreadAffinity()
    {
        var composition = SourceTree.Read(@"src\PodWin.Presentation\ContainerRunComposition.cs");

        Assert.DoesNotContain("the final result is marshaled last", composition, StringComparison.Ordinal);
        Assert.Contains("gives no thread affinity", composition, StringComparison.Ordinal);
        Assert.Contains("await chain", composition, StringComparison.Ordinal);
    }

    [Fact]
    public void RunClickReleasesTheReentryGuardInFinally()
    {
        var click = Method(Page(), "private async void Run_Click(").ReplaceLineEndings("\n");

        Assert.Contains("finally\n        {\n            Volatile.Write(ref runInFlight, 0);\n        }", click,
            StringComparison.Ordinal);
    }

    [Fact]
    public void ResultDialogRefreshReadsTheRunsOwnSessionAndUpdatesTheSameResult()
    {
        var code = System.Text.RegularExpressions.Regex.Replace(
            SourceTree.Read(@"src\PodWin.App\ContainerRunResultDialog.cs"), @"\s+", " ");

        Assert.Contains("var refresh = await pages.RefreshResultAsync(target);", code, StringComparison.Ordinal);
        Assert.Contains("outcome.SetConnectedSession(pages.IsConnectedTo(target) ? target : null);", code, StringComparison.Ordinal);
        Assert.Contains("outcome.NoteRefreshFailed(target);", code, StringComparison.Ordinal);
        Assert.DoesNotContain("RunContainerAsync", code, StringComparison.Ordinal);
    }

    [Fact]
    public void ResultDialogLaunchFailureRaisesTheLiveRegionEvent()
    {
        var code = System.Text.RegularExpressions.Regex.Replace(
            SourceTree.Read(@"src\PodWin.App\ContainerRunResultDialog.cs"), @"\s+", " ");

        // A polite LiveSetting alone does not announce a Text change on this control; the repository raises the event.
        Assert.Contains(
            "if (await pages.LaunchPortLinkAsync(url, cancellationToken) != PortLinkLaunchResult.Opened) { status.Text = strings.GetString(\"PublishedPortLaunchFailed\"); (FrameworkElementAutomationPeer.FromElement(status) ?? FrameworkElementAutomationPeer.CreatePeerForElement(status)) ?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged); }",
            code, StringComparison.Ordinal);
    }

    [Fact]
    public void ResultDialogBrowserLaunchHandlesCancellationAndAnnouncesFailure()
    {
        var code = SourceTree.Read(@"src\PodWin.App\ContainerRunResultDialog.cs");
        var handler = code[code.IndexOf("SecondaryButtonClick +=", StringComparison.Ordinal)..];

        Assert.Contains("catch (OperationCanceledException)", handler, StringComparison.Ordinal);
        Assert.Contains("AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite)", code,
            StringComparison.Ordinal);
    }

    // ---- the groups and rows of Run 2.0 ------------------------------------------------------------------------------------

    private static string Attribute(XElement element, XName name) => (string?)element.Attribute(name) ?? "";

    [Fact]
    public void TheGroupsAreExpandersThatStartClosedAndFollowTheViewModel()
    {
        var doc = Dialog();
        var scroll = Assert.Single(doc.Descendants(), e => e.Name.LocalName == "ScrollViewer");
        var groups = doc.Descendants().Where(e => e.Name.LocalName == "Expander").ToArray();

        Assert.Equal(
            ["ContainerRunGroupCommand", "ContainerRunGroupMorePorts", "ContainerRunGroupEnvironment", "ContainerRunGroupMounts",
                "ContainerRunGroupAdvanced", "ContainerRunGroupPresets"],
            groups.Select(group => Attribute(group, automationId)));
        Assert.Equal(
            ["Command", "MorePorts", "Environment", "Mounts", "Advanced", "Presets"],
            groups.Select(group => Attribute(group, "Header").Split("ViewModel.")[1].Split(',')[0].Replace("Header", "", StringComparison.Ordinal)));
        foreach (var group in groups)
        {
            var flag = Attribute(group, "IsExpanded");
            Assert.Matches(@"^\{x:Bind ViewModel\.Is\w+Expanded, Mode=TwoWay\}$", flag);
            Assert.Contains(group.Ancestors(), ancestor => ancestor == scroll);
        }

        // They come after the first port, and the form's own fields stay above them. Only the command comes first, because it
        // fills in everything below it.
        var order = doc.Descendants().ToList();
        Assert.True(order.IndexOf(groups[0]) < order.IndexOf(ById(doc, "ContainerRunName")));
        Assert.Equal("{x:Bind local:ContainerRunDialog.VisibleWhen(ViewModel.CanUseCommand)}", Attribute(groups[0], "Visibility"));
        var firstGroup = order.IndexOf(groups[1]);
        Assert.True(order.IndexOf(ById(doc, "ContainerRunContainerPortError")) < firstGroup);
        Assert.True(order.IndexOf(ById(doc, "ContainerRunPortsNote")) < firstGroup);
        Assert.Equal("{x:Bind local:ContainerRunDialog.VisibleWhen(ViewModel.ArePresetsAvailable)}",
            Attribute(groups[5], "Visibility"));
    }

    [Fact]
    public void EveryRowTemplateNamesItsRowTypeAndGivesItsControlsIdsFromTheRowNumber()
    {
        var doc = Dialog();
        var templates = doc.Descendants().Where(e => e.Name.LocalName == "DataTemplate").ToArray();

        Assert.Equal(
            [("MorePortRowTemplate", "presentation:RunPortRow"), ("EnvironmentRowTemplate", "presentation:RunEnvironmentRow"),
                ("MountRowTemplate", "presentation:RunMountRow")],
            templates.Select(template => (Attribute(template, xaml + "Key"), Attribute(template, xaml + "DataType"))));
        Assert.All(templates, template => Assert.Contains(template.Ancestors(), a => a.Name.LocalName == "ContentDialog.Resources"));
        var lists = doc.Descendants().Where(e => e.Name.LocalName == "ItemsControl").ToArray();
        Assert.Equal(["MorePortRows", "EnvironmentRows", "MountRows"], lists.Select(list => Attribute(list, xaml + "Name")));
        Assert.All(lists, list => Assert.Equal("False", Attribute(list, "IsTabStop")));
        Assert.Equal(
            ["{StaticResource MorePortRowTemplate}", "{StaticResource EnvironmentRowTemplate}", "{StaticResource MountRowTemplate}"],
            lists.Select(list => Attribute(list, "ItemTemplate")));

        foreach (var control in TemplateControls(doc))
        {
            Assert.Matches(@"^\{x:Bind local:ContainerRunDialog\.RowId\('[A-Za-z]+', Number\), Mode=OneWay\}$",
                Attribute(control, automationId));
            Assert.NotEqual("", Attribute(control, "AutomationProperties.Name"));
            Assert.Null(control.Attribute(xaml + "Uid"));
        }

        // Each row is named as a group, so a screen reader says which row a field belongs to.
        Assert.All(templates, template => Assert.Matches(@"^\{x:Bind Title, Mode=OneWay\}$",
            Attribute(template.Elements().First(), "AutomationProperties.Name")));
    }

    [Fact]
    public void AHiddenValueIsTypedInAPasswordBoxAndNoTextBoxExistsForItWhileItIsHidden()
    {
        var doc = Dialog();
        var template = doc.Descendants().Single(e => Attribute(e, xaml + "Key") == "EnvironmentRowTemplate");
        var password = Assert.Single(template.Descendants(), e => e.Name.LocalName == "PasswordBox");
        var text = Assert.Single(template.Descendants(), e =>
            e.Name.LocalName == "TextBox" && Attribute(e, "Text").StartsWith("{x:Bind Value,", StringComparison.Ordinal));

        Assert.Equal("{x:Bind ShowsPasswordBox, Mode=OneWay}", Attribute(password, xaml + "Load"));
        Assert.Equal("Hidden", Attribute(password, "PasswordRevealMode"));
        Assert.Equal("{x:Bind Value, Mode=OneWay}", Attribute(password, "Password"));
        Assert.Equal("{x:Bind ShowsText, Mode=OneWay}", Attribute(text, xaml + "Load"));
        Assert.Equal(Attribute(password, automationId), Attribute(text, automationId));

        // The value is bound to these two controls and to nothing else, so no other control can hold or show it.
        var bound = doc.Descendants().Attributes()
            .Where(attribute => Regex.IsMatch(attribute.Value, @"\{x:Bind Value[,}]"))
            .Select(attribute => attribute.Parent!.Name.LocalName + "." + attribute.Name.LocalName)
            .Order(StringComparer.Ordinal);
        Assert.Equal(["PasswordBox.Password", "TextBox.Text"], bound);
        var code = DialogCode();
        // The typed text reaches the row from the password box in this one handler, and nowhere else in the dialog's code.
        var handler = Method(code, "private void ValuePassword_Changed(");
        Assert.Equal(Regex.Count(code, @"\.Value\b"), Regex.Count(handler, @"\.Value\b"));
        Assert.Contains("row.Value = box.Password;", handler, StringComparison.Ordinal);
    }

    [Fact]
    public void ARowMessageSitsBesideItsFieldAndTheFieldIsDescribedByItWhenTheRowLoads()
    {
        var doc = Dialog();
        var code = DialogCode();

        foreach (var template in doc.Descendants().Where(e => e.Name.LocalName == "DataTemplate"))
        {
            Assert.Equal("Row_Unloaded", Attribute(template.Elements().First(), "Unloaded"));
            foreach (var message in template.Descendants().Where(e => Attribute(e, automationId).Contains("Error", StringComparison.Ordinal)))
            {
                Assert.Equal("{StaticResource PodWinFieldErrorStyle}", Attribute(message, "Style"));
                Assert.Matches(@"^\{x:Bind \w+Message, Mode=OneWay\}$", Attribute(message, "Text"));
                Assert.Contains("VisibleWithText(", Attribute(message, "Visibility"), StringComparison.Ordinal);
            }
        }

        foreach (var pair in new[]
                 {
                     "\"RowHostPortBox\", \"RowHostPortError\", \"RowContainerPortBox\", \"RowContainerPortError\"",
                     "\"VariableNameBox\", \"VariableNameError\", \"VariableLicenseBox\", \"VariableLicenseError\"",
                     "\"MountTargetBox\", \"MountTargetError\"", "\"VariableValueError\"", "\"MountSourceError\""
                 })
            Assert.Contains(pair, code, StringComparison.Ordinal);
        Assert.Contains("AutomationProperties.GetDescribedBy(field)", code, StringComparison.Ordinal);
        Assert.Contains("rowMessages.RemoveAll(", code, StringComparison.Ordinal);
        Assert.Contains("fieldMessages.Concat(rowMessages)", code, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAddedRowTakesTheFocusAndARemovedRowPassesItOnWithoutLosingTheKeyboard()
    {
        var code = DialogCode();

        foreach (var add in new[] { "AddPort", "AddEnvironment", "AddFolder", "AddVolume" })
            Assert.Contains($"private void {add}_Click(object sender, RoutedEventArgs e) => FocusNewRow(", code, StringComparison.Ordinal);
        foreach (var remove in new[] { "RemovePort", "RemoveEnvironment", "RemoveMount" })
            Assert.Contains($"FocusAfterRemoval(", Method(code, $"private void {remove}_Click("), StringComparison.Ordinal);
        var after = Method(code, "private static void FocusAfterRemoval<T>(");
        Assert.Contains("addButton.Focus(FocusState.Programmatic);", after, StringComparison.Ordinal);
        Assert.Contains("RunRowFocus.RowAfterRemoval(", after, StringComparison.Ordinal);
        Assert.Contains("FocusFirstInput(rows, items[index])", after, StringComparison.Ordinal);
    }

    // The keyboard goes to a row's first input, found by its name, and never to a Remove button. Which input and which row are
    // decided in RunRowFocus and tested there. This pins what only the dialog can do: look the control up by that name.
    [Fact]
    public void TheFocusLooksTheFirstInputUpByItsNameAndNeverFallsBackToTheFirstControlThatTakesTheFocus()
    {
        var code = DialogCode();
        var first = Method(code, "private static bool FocusFirstInput(");

        Assert.Contains("RunRowFocus.FirstInput(row)", first, StringComparison.Ordinal);
        Assert.Contains("ContainerFromItem(row)", first, StringComparison.Ordinal);
        Assert.Contains(".FindName(name)", first, StringComparison.Ordinal);
        Assert.DoesNotContain("FindFirstFocusableElement(container)", code, StringComparison.Ordinal);
        Assert.DoesNotContain("FindFirstFocusableElement(rows", code, StringComparison.Ordinal);
    }

    [Fact]
    public void ARowsRemoveButtonIsTheLastControlOfItsRowInTheTabOrderAndTheFirstInputsHaveTheNamesThatTheFocusUses()
    {
        var doc = Dialog();
        var rows = new (string Template, string Input, string Remove, string? Skip)[]
        {
            ("MorePortRowTemplate", RunRowFocus.PortInput, "PortRemove", null),
            ("EnvironmentRowTemplate", RunRowFocus.EnvironmentInput, "EnvRemove", null),
            ("MountRowTemplate", RunRowFocus.FolderInput, "MountRemove", "MountVolumeBox"),
            ("MountRowTemplate", RunRowFocus.VolumeInput, "MountRemove", "MountFolderPanel")
        };

        foreach (var (key, input, remove, skip) in rows)
        {
            var template = doc.Descendants().Single(e => Attribute(e, xaml + "Key") == key);
            // The controls that this kind of row loads: a folder row has no volume list, and a volume row has no folder panel.
            var controls = template.Descendants()
                .Where(e => interactiveNames.Contains(e.Name.LocalName) &&
                    Attribute(e, xaml + "Name") != skip && !e.Ancestors().Any(a => Attribute(a, xaml + "Name") == skip))
                .ToList();

            Assert.Contains(template.Descendants(), e => Attribute(e, xaml + "Name") == input);
            Assert.Equal(input, Attribute(controls.First(), xaml + "Name"));
            Assert.Contains($"'{remove}'", Attribute(controls.Last(), automationId), StringComparison.Ordinal);
            Assert.Equal(1, controls.Count(control => Attribute(control, automationId).Contains($"'{remove}'", StringComparison.Ordinal)));
            Assert.All(controls, control => Assert.Null(control.Attribute("TabIndex")));
        }
    }

    [Fact]
    public void ReviewIsCheckedAgainstTheCurrentPortsAndFoldersBeforeTheFormIsAccepted()
    {
        var click = DialogCode().ReplaceLineEndings("\n");
        var body = click[click.IndexOf("private void Dialog_PrimaryButtonClick(", StringComparison.Ordinal)..];

        var refresh = body.IndexOf("ViewModel.RefreshHostFacts();", StringComparison.Ordinal);
        var accepted = body.IndexOf("Accepted = ViewModel.IsRunEnabled;", StringComparison.Ordinal);
        Assert.True(refresh > 0 && accepted > refresh);
        Assert.Contains("RevealFirstMessage", body[accepted..body.IndexOf("\n    }\n", accepted, StringComparison.Ordinal)], StringComparison.Ordinal);
    }

    [Fact]
    public void TheRestartPolicyHasFourChoicesAndOnlyNoRestartIsOnWhenTheCommandLineRouteIsUnavailable()
    {
        var doc = Dialog();
        var box = ById(doc, "ContainerRunRestart");
        var items = box.Elements().Where(e => e.Name.LocalName == "ComboBoxItem").ToArray();

        Assert.Equal("{x:Bind ViewModel.RestartIndex, Mode=TwoWay}", Attribute(box, "SelectedIndex"));
        Assert.Equal(
            ["{x:Bind ViewModel.RestartNoLabel}", "{x:Bind ViewModel.RestartOnFailureLabel}", "{x:Bind ViewModel.RestartAlwaysLabel}",
                "{x:Bind ViewModel.RestartUnlessStoppedLabel}"],
            items.Select(item => Attribute(item, "Content")));
        Assert.Equal("", Attribute(items[0], "IsEnabled"));
        Assert.All(items.Skip(1), item => Assert.Equal("{x:Bind ViewModel.IsRestartAvailable}", Attribute(item, "IsEnabled")));
        // The form says why the choices are off, and that a policy can't be changed later.
        Assert.Contains(doc.Descendants(), e => Attribute(e, "Text") == "{x:Bind ViewModel.RestartUnavailableReason}");
        Assert.Contains(doc.Descendants(), e => Attribute(e, "Text") == "{x:Bind ViewModel.RestartConsequence, Mode=OneWay}");
        Assert.Equal("{x:Bind ViewModel.Messages.Restart, Mode=OneWay}",
            Attribute(ById(doc, "ContainerRunRestartError"), "Text"));
    }

    [Fact]
    public void TheBrowseButtonExistsOnlyForAFolderAndTheVolumeListOnlyForAVolume()
    {
        var doc = Dialog();
        var template = doc.Descendants().Single(e => Attribute(e, xaml + "Key") == "MountRowTemplate");
        var panel = template.Descendants().Single(e => Attribute(e, xaml + "Name") == "MountFolderPanel");
        var volume = template.Descendants().Single(e => Attribute(e, xaml + "Name") == "MountVolumeBox");

        Assert.Equal("{x:Bind IsFolder}", Attribute(panel, xaml + "Load"));
        Assert.Equal("{x:Bind IsVolume}", Attribute(volume, xaml + "Load"));
        var browse = Assert.Single(template.Descendants(), e => Attribute(e, automationId).Contains("MountBrowse'", StringComparison.Ordinal));
        Assert.Contains(browse.Ancestors(), ancestor => ancestor == panel);
        Assert.Equal("BrowseFolder_Click", Attribute(browse, "Click"));
        Assert.Equal("{x:Bind ReadOnly, Mode=TwoWay}", Attribute(
            Assert.Single(template.Descendants(), e => e.Name.LocalName == "CheckBox"), "IsChecked"));
    }

    [Fact]
    public void ThePresetQuestionStartsOnCancelAndAPresetResultIsAnnouncedWithoutAnotherLiveRegion()
    {
        var doc = Dialog();
        var prompt = ById(doc, "ContainerRunPresetPrompt");
        var buttons = prompt.Elements().Where(e => e.Name.LocalName == "Button").ToArray();
        var code = DialogCode();

        Assert.Equal(["ContainerRunPresetPromptCancel", "ContainerRunPresetPromptConfirm"],
            buttons.Select(button => Attribute(button, automationId)));
        Assert.Contains("PresetPromptCancelButton.Focus(FocusState.Programmatic)", code, StringComparison.Ordinal);
        Assert.Contains("nameof(ContainerRunViewModel.HasPresetPrompt)", code, StringComparison.Ordinal);
        Assert.Contains("Announce(ViewModel.PresetMessage, \"ContainerRunPresetMessage\");", code, StringComparison.Ordinal);
        Assert.Contains("RaiseNotificationEvent(", Method(code, "private void Announce("), StringComparison.Ordinal);
        Assert.Single(doc.Descendants(), e => e.Attribute("AutomationProperties.LiveSetting") is not null);
        // The save, rename and delete buttons never act without the person choosing; Delete only asks.
        Assert.Contains("ViewModel.AskToDeletePreset();", code, StringComparison.Ordinal);
    }
}

using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PodWin.Core.Tests;

// Structural pins for the Create volume dialog, its button and the way the page and the window reach the command.
public sealed class VolumeCreateUiContractTests
{
    private static readonly XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
    private const string automationId = "AutomationProperties.AutomationId";
    private static readonly string[] locales = ["en-US", "de-DE", "es-ES", "fr-FR", "ja-JP"];

    private static XDocument Dialog() => XDocument.Parse(SourceTree.Read(@"src\PodWin.App\VolumeCreateDialog.xaml"));

    private static string DialogCode() => SourceTree.Read(@"src\PodWin.App\VolumeCreateDialog.xaml.cs");

    private static XDocument Page() => XDocument.Parse(SourceTree.Read(@"src\PodWin.App\VolumesPage.xaml"));

    private static string PageCode() => SourceTree.Read(@"src\PodWin.App\VolumesPage.xaml.cs");

    private static XElement ById(XDocument doc, string id) =>
        doc.Descendants().Single(e => (string?)e.Attribute(automationId) == id);

    private static Dictionary<string, string> Resources(string locale) =>
        XDocument.Load(Path.Combine(SourceTree.Root(), "src", "PodWin.App", "Strings", locale, "Resources.resw"))
            .Root!.Elements("data")
            .ToDictionary(e => (string)e.Attribute("name")!, e => (string)e.Element("value")!);

    private static XElement[] Interactive(XDocument doc) =>
        [.. doc.Descendants().Where(e => e.Name.LocalName is "TextBox" or "NumberBox" or "RadioButtons")];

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
        Assert.Equal("VolumeCreateDialog", (string?)root.Attribute(xaml + "Uid"));
        Assert.Equal("VolumeCreateDialog", (string?)root.Attribute(automationId));
        Assert.Equal("PodWin.App.VolumeCreateDialog", (string?)root.Attribute(xaml + "Class"));
        Assert.Equal("Review", Resources("en-US")["VolumeCreateDialog.PrimaryButtonText"]);
        Assert.Equal("Cancel", Resources("en-US")["VolumeCreateDialog.CloseButtonText"]);
    }

    [Fact]
    public void TheDialogFocusesTheNameFirstAndNamesTheReviewButtonWhenOpened()
    {
        var code = DialogCode();

        Assert.Contains("GetTemplateChild(\"PrimaryButton\")", code, StringComparison.Ordinal);
        Assert.Contains("\"VolumeCreateReview\"", code, StringComparison.Ordinal);
        Assert.Contains("NameBox.Focus(FocusState.Programmatic)", code, StringComparison.Ordinal);
        Assert.Equal("NameBox", (string?)ById(Dialog(), "VolumeCreateName").Attribute(xaml + "Name"));
    }

    [Fact]
    public void TheInputsBindToTheViewModelAndTheSizeIsAskedOnlyForAVhdVolume()
    {
        var doc = Dialog();
        var code = DialogCode();

        Assert.Equal("{x:Bind ViewModel.Name, Mode=TwoWay, UpdateSourceTrigger=PropertyChanged}",
            (string?)ById(doc, "VolumeCreateName").Attribute("Text"));
        Assert.Equal("{x:Bind ViewModel.TypeIndex, Mode=TwoWay}",
            (string?)ById(doc, "VolumeCreateType").Attribute("SelectedIndex"));
        Assert.Equal(["VolumeCreateTypeGuest", "VolumeCreateTypeVhd"],
            ById(doc, "VolumeCreateType").Elements().Select(e => (string?)e.Attribute(automationId)));
        var size = ById(doc, "VolumeCreateSize");
        Assert.Equal("1", (string?)size.Attribute("Minimum"));
        Assert.Equal("1024", (string?)size.Attribute("Maximum"));
        Assert.Equal("Size_ValueChanged", (string?)size.Attribute("ValueChanged"));
        Assert.Equal("{x:Bind local:VolumeCreateDialog.Visible(ViewModel.IsVhd), Mode=OneWay}",
            (string?)size.Parent!.Attribute("Visibility"));
        var handlerStart = code.IndexOf("private void Size_ValueChanged(", StringComparison.Ordinal);
        Assert.True(handlerStart >= 0);
        var handler = code[handlerStart..(code.IndexOf(';', handlerStart) + 1)];
        Assert.Contains("ViewModel.SizeGigabytes = VolumeSizeInput.FromNumberBox(args.NewValue)", handler,
            StringComparison.Ordinal);
        Assert.DoesNotContain("(int)", code, StringComparison.Ordinal);
    }

    [Fact]
    public void ReviewAcceptsTheFormOnlyWhenItIsValid()
    {
        var code = DialogCode();
        var start = code.IndexOf("Dialog_PrimaryButtonClick(", StringComparison.Ordinal);
        var body = code[start..code.IndexOf('}', start)].ReplaceLineEndings(" ");

        Assert.Contains("Accepted = ViewModel.IsReviewEnabled;", body, StringComparison.Ordinal);
        Assert.Contains("args.Cancel = !Accepted;", body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("VolumeCreateName", "NameBox", "VolumeCreateNameError", "Name")]
    [InlineData("VolumeCreateSize", "SizeBox", "VolumeCreateSizeError", "Size")]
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
    public void TheTypeIsDescribedByItsExplanation()
    {
        var doc = Dialog();
        var explanation = ById(doc, "VolumeCreateTypeExplanation");

        Assert.Equal("{x:Bind ViewModel.TypeExplanation, Mode=OneWay}", (string?)explanation.Attribute("Text"));
        Assert.Contains("AutomationProperties.GetDescribedBy(TypePicker).Add(TypeExplanation);", DialogCode(),
            StringComparison.Ordinal);
    }

    [Fact]
    public void TheReviewHintIsOutsideTheScrollAreaAndIsTheOnlyLiveRegion()
    {
        var doc = Dialog();
        var hint = ById(doc, "VolumeCreateReviewHint");

        Assert.DoesNotContain(hint.Ancestors(), e => e.Name.LocalName == "ScrollViewer");
        Assert.Equal("{x:Bind ViewModel.ReviewHint, Mode=OneWay}", (string?)hint.Attribute("Text"));
        // The helper makes the hint speak, and nothing else in the dialog does: a second voice would read each message twice.
        Assert.Equal("Polite", LiveRegionSource.Announces(hint));
        Assert.Null(hint.Attribute("AutomationProperties.LiveSetting"));
        Assert.Same(hint, Assert.Single(doc.Descendants(), e => LiveRegionSource.Announces(e) is not null));
    }

    [Theory]
    [InlineData("Name")]
    public void TheHelpOfAFieldGivesWayToItsMessage(string property)
    {
        var help = ById(Dialog(), $"VolumeCreate{property}Help");

        Assert.Equal($"VolumeCreate{property}Error", (string?)help.ElementsBeforeSelf().Last().Attribute(automationId));
        Assert.Equal($"{{x:Bind local:VolumeCreateDialog.VisibleWithoutText(ViewModel.Messages.{property}), Mode=OneWay}}",
            (string?)help.Attribute("Visibility"));
    }

    [Fact]
    public void TheLinkBesideReviewStaysInViewAndIsTheOnlyThingThatMovesTheFocusAfterTheFormOpened()
    {
        var dialog = Dialog();
        var link = ById(dialog, "VolumeCreateReviewLink");

        Assert.Equal("HyperlinkButton", link.Name.LocalName);
        Assert.DoesNotContain(link.Ancestors(), e => e.Name.LocalName == "ScrollViewer");
        Assert.Same(ById(dialog, "VolumeCreateReviewHint").Parent, link.Parent);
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
        var announcer = SourceTree.Read(@"src\PodWin.App\FormMessageAnnouncer.cs");
        var changed = Method(code, "private void ViewModel_PropertyChanged(");

        Assert.Contains("nameof(VolumeCreateViewModel.Plan)", changed, StringComparison.Ordinal);
        Assert.Contains("announcer.Edited();", changed, StringComparison.Ordinal);
        Assert.Contains("ViewModel.CurrentMessages", code, StringComparison.Ordinal);
        Assert.Contains("ViewModel.IsInReviewHint", code, StringComparison.Ordinal);
        Assert.Contains("ViewModel.PropertyChanged -= ViewModel_PropertyChanged;", code, StringComparison.Ordinal);
        Assert.Contains("announcer.Dispose();", code, StringComparison.Ordinal);
        Assert.Contains("TimeSpan.FromMilliseconds(700)", announcer, StringComparison.Ordinal);
        Assert.Contains("timer.IsRepeating = false;", announcer, StringComparison.Ordinal);
        Assert.Contains("timer.Tick -= Timer_Tick;", announcer, StringComparison.Ordinal);
        Assert.Contains("announcement.NewAmong(currentMessages())", announcer, StringComparison.Ordinal);
        Assert.Contains(".Where(message => !isInReviewHint(message))", announcer, StringComparison.Ordinal);
        // The hint reads its own message through LiveText. The announcer says only what is beside the fields.
        Assert.DoesNotContain("LiveRegionChanged", announcer, StringComparison.Ordinal);
        Assert.Contains("AutomationNotificationKind.Other, AutomationNotificationProcessing.MostRecent,", announcer,
            StringComparison.Ordinal);
        Assert.DoesNotContain("Important", announcer, StringComparison.Ordinal);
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

    [Fact]
    public void TheBodyIsKeptInsideTheWindowSoTheReasonAndTheButtonsStayInView()
    {
        var body = Dialog().Descendants().Single(e => (string?)e.Attribute(xaml + "Name") == "DialogBody");
        var code = DialogCode();
        var viewport = SourceTree.Read(@"src\PodWin.App\FormDialogViewport.cs");

        Assert.Equal("560", (string?)body.Attribute("MaxHeight"));
        Assert.Contains("viewport = new(this, DialogBody);", code, StringComparison.Ordinal);
        Assert.Contains("viewport.Dispose();", code, StringComparison.Ordinal);
        Assert.Contains("DialogBodyLayout.FormBodyMax(observedRoot.Size.Height, textScaleFactor, cap)", viewport,
            StringComparison.Ordinal);
        Assert.Contains("xamlRoot.Changed += XamlRoot_Changed;", viewport, StringComparison.Ordinal);
        Assert.Contains("uiSettings.TextScaleFactorChanged += TextScaleFactor_Changed;", viewport, StringComparison.Ordinal);
        Assert.Contains("observedRoot.Changed -= XamlRoot_Changed;", viewport, StringComparison.Ordinal);
        Assert.Contains("uiSettings.TextScaleFactorChanged -= TextScaleFactor_Changed;", viewport, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryInteractiveControlHasAnIdAnAccessibleNameAndTabOrder()
    {
        var doc = Dialog();
        var controls = Interactive(doc);

        Assert.Equal(["VolumeCreateName", "VolumeCreateType", "VolumeCreateSize"],
            controls.Select(c => (string?)c.Attribute(automationId)));
        foreach (var locale in locales)
        {
            var resources = Resources(locale);
            foreach (var control in controls)
            {
                var uid = (string)control.Attribute(xaml + "Uid")!;
                Assert.False(string.IsNullOrWhiteSpace(resources.GetValueOrDefault(uid + ".AutomationProperties.Name")),
                    $"{locale} {uid}");
                Assert.False(string.IsNullOrWhiteSpace(resources.GetValueOrDefault(uid + ".Header")), $"{locale} {uid}");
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
        var markup = SourceTree.Read(@"src\PodWin.App\VolumeCreateDialog.xaml");

        Assert.Contains("public bool Accepted", code, StringComparison.Ordinal);
        foreach (var forbidden in new[] { "CreateAsync", "CreateVolumeAsync", "ConfirmAsync", "RunOperationAsync" })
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
                .Where(uid => uid is "VolumesCreate"))
            .Where(uid => uid is not null).Select(uid => uid!).Distinct().ToArray();

        Assert.Contains("VolumesCreate", uids);
        Assert.Contains("VolumeCreateSize", uids);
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
        var toolbar = ById(Page(), "VolumesCreateButton").Parent!;
        var button = ById(Page(), "VolumesCreateButton");

        Assert.Equal("VolumesToolbar", (string?)toolbar.Attribute(xaml + "Name"));
        Assert.Equal(4, toolbar.Element(XName.Get("Grid.ColumnDefinitions", toolbar.Name.NamespaceName))!.Elements().Count());
        Assert.Equal("3", (string?)button.Attribute("Grid.Column"));
        Assert.Equal("VolumesCreate", (string?)button.Attribute(xaml + "Uid"));
        Assert.Equal("CreateVolume_Click", (string?)button.Attribute("Click"));
        Assert.Equal("{x:Bind ViewModel.CanCreate, Mode=OneWay}", (string?)button.Attribute("IsEnabled"));
        Assert.Equal("{x:Bind ViewModel.CreateUnavailableReason, Mode=OneWay}",
            (string?)button.Attribute("ToolTipService.ToolTip"));
        Assert.Equal("{x:Bind ViewModel.CreateUnavailableReason, Mode=OneWay}",
            (string?)button.Attribute("AutomationProperties.HelpText"));
        Assert.Equal("L", Resources("en-US")["VolumesCreate.AccessKey"]);

        // Out of reach of the keyboard, a tooltip is not enough: the reason is also text on the page, and not a live region.
        var notice = ById(Page(), "VolumesCreateNotice");
        Assert.Equal("TextBlock", notice.Name.LocalName);
        Assert.Equal("{x:Bind ViewModel.CreateNotice, Mode=OneWay}", (string?)notice.Attribute("Text"));
        Assert.Equal("{x:Bind ViewModel.IsCreateNoticeVisible, Mode=OneWay}", (string?)notice.Attribute("Visibility"));
        Assert.Null(notice.Attribute("AutomationProperties.LiveSetting"));
    }

    [Fact]
    public void TheClickOpensTheFormOnlyFromACurrentListAndRunsTheCommandOnlyAfterAnAcceptedForm()
    {
        var click = Method(PageCode(), "private async void CreateVolume_Click(");

        Assert.Contains("Interlocked.CompareExchange(ref createInFlight, 1, 0)", click, StringComparison.Ordinal);
        Assert.Contains("!ViewModel.CanCreate || ViewModel.CreateForm() is not { } form", click, StringComparison.Ordinal);
        var accepted = click.IndexOf("dialog?.Accepted != true", StringComparison.Ordinal);
        var create = click.IndexOf("pages.CreateVolumeAsync(form.Request, xamlRoot)", StringComparison.Ordinal);
        Assert.True(accepted > 0 && create > accepted);
        Assert.Contains("ContentDialogPresenter.ShowOwnedAsync(", click, StringComparison.Ordinal);
        Assert.Contains("new VolumeCreateDialog(form)", click, StringComparison.Ordinal);
        Assert.Contains("catch (OperationCanceledException) when (pages.AppLifetimeToken.IsCancellationRequested)", click,
            StringComparison.Ordinal);
        Assert.Contains("finally", click, StringComparison.Ordinal);
        Assert.Contains("Volatile.Write(ref createInFlight, 0);", click, StringComparison.Ordinal);
    }

    [Fact]
    public void OnlyTheVolumesPageShowsTheDialogAndItUsesTheOwnedDialogLifetime()
    {
        var app = Path.Combine(SourceTree.Root(), "src", "PodWin.App");
        var hosts = Directory.EnumerateFiles(app, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Split(Path.DirectorySeparatorChar).Any(s => s is "obj" or "bin"))
            .Where(path => !Path.GetFileName(path).StartsWith("VolumeCreateDialog.", StringComparison.Ordinal))
            .Where(path => File.ReadAllText(path).Contains("VolumeCreateDialog(", StringComparison.Ordinal))
            .Select(path => Path.GetFileName(path))
            .ToArray();

        Assert.Equal(["VolumesPage.xaml.cs"], hosts);
        Assert.Contains("ContentDialog, IAsyncDisposable", DialogCode(), StringComparison.Ordinal);
        Assert.Null(Dialog().Root!.Attribute("Closed"));
    }

    [Fact]
    public void TheWindowRunsOneCreateThroughTheOperationGateWithTheCurrentContext()
    {
        var main = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs");
        var body = Method(main, "private Task CreateVolumeAsync(");
        var shell = SourceTree.Read(@"src\PodWin.App\ShellPages.cs");

        Assert.Contains("RunOperationAsync(", body, StringComparison.Ordinal);
        Assert.Contains("var context = VolumeCapabilityContext();", body, StringComparison.Ordinal);
        Assert.Equal(1, Regex.Count(body, @"viewModel\.Volumes\.CreateAsync\("));
        Assert.Equal(1, Regex.Count(body, @"connection\.CreateVolumeAsync\("));
        Assert.Contains("ContentDialogPresenter.ConfirmAsync(xamlRoot, content, cancellation)", body, StringComparison.Ordinal);
        Assert.Contains("connection.ReadVolumeInventoryAsync(session, context, readToken)", body, StringComparison.Ordinal);
        Assert.Contains("CreateVolumeAsync = CreateVolumeAsync,", main, StringComparison.Ordinal);
        Assert.Contains("viewModel.Volumes.FreeBytes = SessionStorageFreeBytes;", main, StringComparison.Ordinal);
        // PodWin knows the storage folder only of the session that it owns, so no other session gets a number.
        var free = main[main.IndexOf("private long? SessionStorageFreeBytes()", StringComparison.Ordinal)..];
        free = free[..free.IndexOf("#endif", StringComparison.Ordinal)];
        Assert.Contains("sessionFlow.Target == session", free, StringComparison.Ordinal);
        Assert.Contains("StorageFreeSpace.Of(AppServices.ResolveStoragePaths().SessionDirectory)", free, StringComparison.Ordinal);
        Assert.Contains("CreateVolumeAsync", shell, StringComparison.Ordinal);
    }

    [Fact]
    public void TheWindowTellsThePageWhetherTheConnectedSessionIsTheRunningOneThatPodWinCreated()
    {
        var main = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs");
        var body = Method(main, "private void UpdateControls()");
        var assignment = body[body.IndexOf("viewModel.Volumes.IsOwnedSession =", StringComparison.Ordinal)..];
        assignment = assignment[..assignment.IndexOf(';', StringComparison.Ordinal)];

        Assert.Contains("ownedSession.Lifecycle is { State: SessionState.Running }", assignment, StringComparison.Ordinal);
        Assert.Contains(".Target == connectedSession", assignment, StringComparison.Ordinal);
    }

    [Fact]
    public void NothingInTheCreateCodeCanPruneForceOrRemoveSeveralTargets()
    {
        string[] files =
        [
            @"src\PodWin.Core\ResourceCreation.cs", @"src\PodWin.Core\VolumeCreate.cs",
            @"src\PodWin.Core\ResourceCreationPort.cs", @"src\PodWin.Presentation\VolumeCreateViewModel.cs",
            @"src\PodWin.Presentation\VolumesViewModel.Create.cs", @"src\PodWin.App\VolumeCreateDialog.xaml.cs",
            @"src\PodWin.App\VolumeCreateDialog.xaml", @"src\PodWin.App\FormMessageAnnouncer.cs"
        ];

        foreach (var file in files)
        {
            var source = SourceTree.Read(file);
            Assert.False(Regex.IsMatch(source, @"prune|--force|""-f""|""rm""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), file);
        }
    }
}

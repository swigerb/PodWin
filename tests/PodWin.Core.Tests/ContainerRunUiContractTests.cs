using System.Xml.Linq;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// Structural pins for the Run form dialog. The dialog is unreachable in this slice; the host wiring
// (and the inversion of the negative pin below) lands with the next slice.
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

    private static XElement[] Interactive(XDocument doc) =>
        [.. doc.Descendants().Where(e => e.Name.LocalName is "TextBox" or "NumberBox" or "ToggleSwitch")];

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
    [InlineData("ContainerRunHostPort", "HostPort_ValueChanged", "ViewModel.HostPort = ")]
    [InlineData("ContainerRunContainerPort", "ContainerPort_ValueChanged", "ViewModel.ContainerPort = ")]
    public void PortBoxesAreGatedByThePublishToggleAndWriteTheirOwnProperty(string id, string handler, string body)
    {
        var box = ById(Dialog(), id);
        var code = DialogCode();

        Assert.Equal("{x:Bind ViewModel.PublishPort, Mode=OneWay}", (string?)box.Attribute("IsEnabled"));
        Assert.Equal(handler, (string?)box.Attribute("ValueChanged"));
        Assert.Equal("1", (string?)box.Attribute("Minimum"));
        Assert.Equal("65535", (string?)box.Attribute("Maximum"));
        var start = code.IndexOf("private void " + handler + "(", StringComparison.Ordinal);
        Assert.True(start >= 0, handler);
        var end = code.IndexOf(';', start);
        Assert.Contains(body, code[start..(end + 1)], StringComparison.Ordinal);
        Assert.Contains("RunPortInput.FromNumberBox(args.NewValue)", code[start..(end + 1)], StringComparison.Ordinal);
        Assert.DoesNotContain("(int)", code, StringComparison.Ordinal);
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

    [Fact]
    public void ValidationErrorsRegionIsPoliteBoundAndRaisesLiveRegionChanged()
    {
        var region = ById(Dialog(), "ContainerRunErrors");
        var code = DialogCode();

        Assert.Equal("ErrorsList", (string?)region.Attribute(xaml + "Name"));
        var item = region.Descendants().Single(e => e.Name.LocalName == "TextBlock");
        Assert.Equal("{x:Bind Message}", (string?)item.Attribute("AutomationProperties.Name"));
        Assert.Contains("ViewModel.PropertyChanged += ", code, StringComparison.Ordinal);
        Assert.Contains("ViewModel.PropertyChanged -= ", code, StringComparison.Ordinal);
        Assert.Contains("nameof(ContainerRunViewModel.Errors)", code, StringComparison.Ordinal);
        Assert.Contains("FrameworkElementAutomationPeer.FromElement(ErrorsList)", code, StringComparison.Ordinal);
        Assert.Contains("RaiseAutomationEvent(AutomationEvents.LiveRegionChanged)", code, StringComparison.Ordinal);
    }

    [Fact]
    public void ValidationErrorsRegionIsPoliteAndBoundToTheViewModel()
    {
        var region = ById(Dialog(), "ContainerRunErrors");

        Assert.Equal("Polite", (string?)region.Attribute("AutomationProperties.LiveSetting"));
        Assert.Equal("False", (string?)region.Attribute("IsTabStop"));
        Assert.Equal("{x:Bind ViewModel.Errors, Mode=OneWay}", (string?)region.Attribute("ItemsSource"));
        Assert.Equal("ContainerRunErrors", (string?)region.Attribute(xaml + "Uid"));
        // The message text is the signal; it is never conveyed by color alone.
        Assert.Contains(region.Descendants(), e => e.Name.LocalName == "TextBlock"
            && (string?)e.Attribute("Text") == "{x:Bind Message}");
    }

    [Fact]
    public void ContentIsScrollViewerBoundedAndEveryControlIsInsideIt()
    {
        var doc = Dialog();
        var content = doc.Root!.Elements().First(e => !e.Name.LocalName.Contains('.', StringComparison.Ordinal));

        Assert.Equal("ScrollViewer", content.Name.LocalName);
        Assert.Equal("Auto", (string?)content.Attribute("VerticalScrollBarVisibility"));
        Assert.True(double.Parse((string)content.Attribute("MaxHeight")!,
            System.Globalization.CultureInfo.InvariantCulture) <= 600);
        Assert.All(Interactive(doc), control => Assert.Contains(control.Ancestors(), a => a == content));
    }

    [Fact]
    public void EveryInteractiveControlHasAnIdAnAccessibleNameAndTabOrder()
    {
        var doc = Dialog();
        var en = Resources("en-US");
        var controls = Interactive(doc);

        Assert.Equal(
            ["ContainerRunName", "ContainerRunArguments", "ContainerRunPublish",
                "ContainerRunHostPort", "ContainerRunContainerPort"],
            controls.Select(c => (string?)c.Attribute(automationId)));
        foreach (var control in controls)
        {
            var uid = (string)control.Attribute(xaml + "Uid")!;
            Assert.True(en.ContainsKey(uid + ".AutomationProperties.Name"), uid);
            Assert.Null(control.Attribute("TabIndex"));
            Assert.NotEqual("False", (string?)control.Attribute("IsTabStop"));
        }
    }

    [Fact]
    public void ArgumentsAreMultilineMonospaceAndThePortUsesNoAddressField()
    {
        var doc = Dialog();
        var arguments = ById(doc, "ContainerRunArguments");

        Assert.Equal("True", (string?)arguments.Attribute("AcceptsReturn"));
        Assert.Contains("PodWinMonospaceFont", (string?)arguments.Attribute("FontFamily"), StringComparison.Ordinal);
        Assert.Equal("One argument per line. No shell.", Resources("en-US")["ContainerRunArgumentsHelp.Text"]);
        Assert.Equal(2, doc.Descendants().Count(e => e.Name.LocalName == "NumberBox"));
        Assert.Equal(2, doc.Descendants().Count(e => e.Name.LocalName == "TextBox"));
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
                         || k.StartsWith("ContainerRunErrors.", StringComparison.Ordinal)
                         || k.StartsWith("ContainerRunUnavailable.", StringComparison.Ordinal)
                         || k.StartsWith("ContainerRunImageLabel.", StringComparison.Ordinal)))
                Assert.True(other.ContainsKey(key), $"{locale} {key}");
        }
    }

    [Fact]
    public void DialogIsNotReferencedByAnyHostInThisSlice()
    {
        foreach (var path in new[]
        {
            @"src\PodWin.App\MainWindow.xaml", @"src\PodWin.App\MainWindow.xaml.cs",
            @"src\PodWin.App\ImagesPage.xaml", @"src\PodWin.App\ImagesPage.xaml.cs",
            @"src\PodWin.App\ShellPages.cs", @"src\PodWin.App\AppServices.cs",
            @"src\PodWin.App\NativeSmokeRuntime.cs"
        })
            Assert.DoesNotContain("ContainerRunDialog", SourceTree.Read(path), StringComparison.Ordinal);
    }
}

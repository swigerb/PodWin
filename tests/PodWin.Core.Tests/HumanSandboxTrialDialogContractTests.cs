using System.Globalization;
using System.Xml.Linq;
using PodWin.Core.Contracts;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class HumanSandboxTrialDialogContractTests
{
    private static readonly XNamespace xaml =
        "http://schemas.microsoft.com/winfx/2006/xaml";

    private static XDocument Dialog() =>
        XDocument.Load(Path.Combine(AppContext.BaseDirectory, "AppSource",
            "HumanSandboxTrialDialog.xaml"));

    private static string Code() => SourceTree.Read(
        @"src\PodWin.App\HumanSandboxTrialDialog.xaml.cs");

    [Fact]
    public void DialogIsCloseDefaultBoundedAndScrollable()
    {
        var document = Dialog();

        Assert.Equal("Close", (string?)document.Root!.Attribute("DefaultButton"));
        Assert.Equal("HumanSandboxTrialDialog",
            (string?)document.Root.Attribute("AutomationProperties.AutomationId"));
        var body = document.Descendants().Single(element =>
            (string?)element.Attribute(xaml + "Name") == "DialogBody");
        Assert.Equal("560", (string?)body.Attribute("MinWidth"));
        var maxHeight = (string?)body.Attribute("MaxHeight") ??
            throw new Xunit.Sdk.XunitException("DialogBody has no MaxHeight.");
        Assert.True(double.Parse(maxHeight, CultureInfo.InvariantCulture) <= 600);
        Assert.Contains(body.Descendants(), element =>
            element.Name.LocalName == "ScrollViewer" &&
            (string?)element.Attribute("VerticalScrollBarVisibility") == "Auto");
    }

    [Fact]
    public void DialogMapsTheExistingTruthfulViewModelStateWithoutReclassification()
    {
        var document = Dialog();
        var status = ById(document, "HumanSandboxTrialStatus");
        Assert.Equal("{x:Bind ViewModel.Status, Mode=OneWay}", (string?)status.Attribute("Message"));
        Assert.Equal(
            "{x:Bind local:HumanSandboxTrialDialog.StatusSeverity(ViewModel.HasError), Mode=OneWay}",
            (string?)status.Attribute("Severity"));

        var result = new ExecResult(127, "NAME=PodWin", "missing cat", true);
        Assert.Equal("127", HumanSandboxTrialResultSurface.ExitCode(result));
        Assert.Equal(result.StandardOutput, HumanSandboxTrialResultSurface.StandardOutput(result));
        Assert.Equal(result.StandardError, HumanSandboxTrialResultSurface.StandardError(result));
        Assert.True(HumanSandboxTrialResultSurface.IsTruncated(result));
        Assert.Equal("", HumanSandboxTrialResultSurface.ExitCode(null));
        Assert.False(HumanSandboxTrialResultSurface.IsTruncated(null));

        Assert.Equal(
            "{x:Bind presentation:HumanSandboxTrialResultSurface.ExitCode(ViewModel.Result), Mode=OneWay}",
            (string?)ById(document, "HumanSandboxTrialExitCode").Attribute("Text"));
        Assert.Contains("{x:Bind presentation:HumanSandboxTrialResultSurface.StandardOutput",
            (string?)ById(document, "HumanSandboxTrialStandardOutput").Attribute("Text"));
        Assert.Contains("{x:Bind presentation:HumanSandboxTrialResultSurface.StandardError",
            (string?)ById(document, "HumanSandboxTrialStandardError").Attribute("Text"));
        Assert.Equal(
            "{x:Bind presentation:HumanSandboxTrialResultSurface.IsTruncated(ViewModel.Result), Mode=OneWay}",
            (string?)ById(document, "HumanSandboxTrialTruncation").Attribute("IsOpen"));
        var resultSection = ById(document, "HumanSandboxTrialExitCode").Ancestors()
            .First(element =>
                (string?)element.Attribute("Visibility") ==
                "{x:Bind local:HumanSandboxTrialDialog.ResultVisibility(ViewModel.HasResult), Mode=OneWay}");
        Assert.Equal(
            "{x:Bind local:HumanSandboxTrialDialog.ResultVisibility(ViewModel.HasResult), Mode=OneWay}",
            (string?)resultSection.Attribute("Visibility"));
    }

    [Fact]
    public void StopUsesTheViewModelCommandAndCannotCloseTheDialogWhileRunning()
    {
        var stop = ById(Dialog(), "HumanSandboxTrialStop");

        Assert.Equal("{x:Bind ViewModel.StopCommand}", (string?)stop.Attribute("Command"));
        Assert.Equal("{x:Bind ViewModel.CanStop, Mode=OneWay}", (string?)stop.Attribute("IsEnabled"));
        Assert.Null(stop.Attribute("Click"));
        Assert.Null(stop.Attribute("Visibility"));
        Assert.Contains("Dialog_Closing", Code());
        Assert.Contains("ViewModel.IsBusy", Code());
        Assert.Contains("args.Cancel = true", Code());
    }

    [Fact]
    public void DialogUsesThemeResourcesCloseInitialFocusAndUniqueAutomationIds()
    {
        var document = Dialog();

        Assert.DoesNotContain(document.Descendants().Attributes(), attribute =>
            attribute.Name.LocalName is "Foreground" or "Background" or "Fill" or "RequestedTheme");
        Assert.Contains("Dialog_Opened", Code());
        Assert.Contains("GetTemplateChild(\"CloseButton\")", Code());
        Assert.Contains("close.Focus(FocusState.Programmatic)", Code());

        var ids = document.Descendants()
            .Select(element => (string?)element.Attribute("AutomationProperties.AutomationId"))
            .Where(id => id is not null)
            .ToArray();
        Assert.Equal(ids.Length, ids.Distinct(StringComparer.Ordinal).Count());
        Assert.Contains("HumanSandboxTrialStop", ids);
        Assert.Contains("HumanSandboxTrialTruncation", ids);
        Assert.Contains("HumanSandboxTrialStandardOutput", ids);
        Assert.Contains("HumanSandboxTrialStandardError", ids);
    }

    [Fact]
    public void EveryDialogSurfaceHasLocalizedNonblankResourcesInEveryLocale()
    {
        foreach (var locale in new[] { "de-DE", "en-US", "es-ES", "fr-FR", "ja-JP" })
        {
            var resources = XDocument.Load(Path.Combine(
                SourceTree.Root(), "src", "PodWin.App", "Strings", locale,
                "Resources.resw"));
            var values = resources.Root!.Elements("data").ToDictionary(
                element => (string)element.Attribute("name")!,
                element => (string?)element.Element("value"));
            string[] keys =
            [
                "HumanSandboxTrialDialog.Title",
                "HumanSandboxTrialDialog.CloseButtonText",
                "HumanSandboxTrialReferenceLabel.Text",
                "HumanSandboxTrialReference.AutomationProperties.Name",
                "HumanSandboxTrialStatus.Title",
                "HumanSandboxTrialStatus.AutomationProperties.Name",
                "HumanSandboxTrialExitCodeLabel.Text",
                "HumanSandboxTrialExitCode.AutomationProperties.Name",
                "HumanSandboxTrialStandardOutputLabel.Text",
                "HumanSandboxTrialStandardOutput.AutomationProperties.Name",
                "HumanSandboxTrialStandardErrorLabel.Text",
                "HumanSandboxTrialStandardError.AutomationProperties.Name",
                "HumanSandboxTrialTruncation.Title",
                "HumanSandboxTrialTruncation.AutomationProperties.Name",
                "HumanSandboxTrialStop.Content",
                "HumanSandboxTrialStop.AutomationProperties.Name",
                "HumanSandboxTrialStop.AccessKey",
                "HumanSandboxTrialStopProgress.AutomationProperties.Name"
            ];
            Assert.All(keys, key =>
                Assert.True(values.TryGetValue(key, out var value) &&
                    !string.IsNullOrWhiteSpace(value), $"{locale}: {key}"));
        }
    }

    private static XElement ById(XDocument document, string id) =>
        document.Descendants().Single(element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == id);
}

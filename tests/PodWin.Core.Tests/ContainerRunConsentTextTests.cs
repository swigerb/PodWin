using System.Globalization;
using System.Xml.Linq;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ContainerRunConsentTextTests
{
    private static OrdinaryContainerRunPlan Plan => new(
        new RuntimeSession(7, "owned"),
        "synthetic/run:latest",
        "sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
        "demo",
        ["printf", "hello world"],
        new OrdinaryRunPort("127.0.0.1", 8080, 80));

    [Fact]
    public void ReviewUsesOnlyConfirmedPlanValues()
    {
        var content = ContainerRunConsentText.Review(LocalizationTests.English, Plan);
        var all = string.Join(
            Environment.NewLine,
            new[] { content.Title, content.Explanation }
                .Concat(content.Fields.Select(field => field.Value)));

        Assert.Equal("Run demo?", content.Title);
        Assert.Contains("owned", all, StringComparison.Ordinal);
        Assert.Contains("synthetic/run:latest", all, StringComparison.Ordinal);
        Assert.Contains("0123456789ab", all, StringComparison.Ordinal);
        Assert.DoesNotContain(Plan.ImageId, all, StringComparison.Ordinal);
        Assert.Contains("printf" + Environment.NewLine + "hello world", all, StringComparison.Ordinal);
        Assert.Contains("127.0.0.1:8080 → 80/tcp", all, StringComparison.Ordinal);
        Assert.Contains("Bridged", all, StringComparison.Ordinal);
        Assert.Contains("will not download images", all, StringComparison.Ordinal);
        Assert.Contains("will not delete or retry", all, StringComparison.Ordinal);
        Assert.DoesNotContain("CliArguments", all, StringComparison.Ordinal);
        Assert.DoesNotContain("--name demo", all, StringComparison.Ordinal);
        Assert.True(content.Fields.Single(field => field.Label == "Arguments").Monospace);
        Assert.Equal(ConsentTone.Caution, content.Tone);
    }

    [Fact]
    public void ReviewShowsImageDefaultAndNoPublishedPorts()
    {
        var plan = new OrdinaryContainerRunPlan(
            Plan.Target, Plan.ImageReference, Plan.ImageId, Plan.Name, [], null);

        var content = ContainerRunConsentText.Review(LocalizationTests.English, plan);

        Assert.Contains(
            content.Fields,
            field => field.Label == "Arguments" && field.Value == "Image default");
        Assert.Contains(
            content.Fields,
            field => field.Label == "Published port" && field.Value == "No published ports");
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("es-ES")]
    [InlineData("fr-FR")]
    [InlineData("ja-JP")]
    public void ReviewFormatStringsAcceptTheRequiredArgumentsInEverySourceLocale(string locale)
    {
        var root = XDocument.Load(Path.Combine(
            SourceTree.Root(),
            "src",
            "PodWin.App",
            "Strings",
            locale,
            "Resources.resw")).Root!;
        var values = root.Elements("data").ToDictionary(
            element => (string)element.Attribute("name")!,
            element => (string)element.Element("value")!);
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo(locale);
            var title = string.Format(
                CultureInfo.CurrentCulture,
                values["ContainerRunConsentTitle"],
                "demo");
            Assert.Contains("demo", title, StringComparison.Ordinal);
            var port = string.Format(
                CultureInfo.CurrentCulture,
                values["ContainerRunPortExplicit"],
                8080,
                80);
            Assert.Contains("8080", port, StringComparison.Ordinal);
            Assert.Contains("80", port, StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void EveryOutcomeHasDistinctText()
    {
        var outcomes = Enum.GetValues<OrdinaryContainerRunOutcome>();
        var presentations = outcomes
            .Select(outcome => ContainerRunOutcomePresenter.Report(
                LocalizationTests.English,
                new(outcome, Failure(outcome), "container-1", 3, -2147467259)))
            .ToArray();

        Assert.Equal(outcomes.Length, presentations.Select(value => value.Title).Distinct().Count());
    }

    [Theory]
    [InlineData(OrdinaryContainerRunOutcome.Running, OutcomeSeverity.Success)]
    [InlineData(OrdinaryContainerRunOutcome.ExitedQuickly, OutcomeSeverity.Warning)]
    [InlineData(OrdinaryContainerRunOutcome.CreateFailed, OutcomeSeverity.Error)]
    [InlineData(OrdinaryContainerRunOutcome.CreatedStartFailed, OutcomeSeverity.Error)]
    [InlineData(OrdinaryContainerRunOutcome.Unknown, OutcomeSeverity.Warning)]
    public void Section35OutcomesHaveTheRequiredSeverity(
        OrdinaryContainerRunOutcome outcome,
        OutcomeSeverity expected)
    {
        var report = ContainerRunOutcomePresenter.Report(
            LocalizationTests.English,
            new(outcome, Failure(outcome), "container-1", 3, null));

        Assert.Equal(expected,
            OutcomeRule.Present(LocalizationTests.English, report, InventoryRefresh.Succeeded).Severity);
    }

    [Theory]
    [InlineData(OrdinaryContainerRunOutcome.Running, "Container is running", "started")]
    [InlineData(OrdinaryContainerRunOutcome.ExitedQuickly, "Container exited quickly", "observation window")]
    [InlineData(OrdinaryContainerRunOutcome.CreateFailed, "Container could not be created", "could not create")]
    [InlineData(OrdinaryContainerRunOutcome.CreatedStartFailed, "Container created but could not start", "left in place")]
    [InlineData(OrdinaryContainerRunOutcome.Unknown, "Container run outcome is unknown", "Check Containers")]
    public void Section35OutcomesHaveTheRequiredUserFacingOutput(
        OrdinaryContainerRunOutcome outcome,
        string expectedTitle,
        string expectedMessageFragment)
    {
        var presentation = ContainerRunOutcomePresenter.Report(
            LocalizationTests.English,
            new(outcome, Failure(outcome), "container-1", 3, null));

        Assert.Equal(expectedTitle, presentation.Title);
        Assert.Contains(expectedMessageFragment, presentation.Detail, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(OrdinaryContainerRunOutcome.CreatedStartFailed)]
    [InlineData(OrdinaryContainerRunOutcome.ExitedQuickly)]
    [InlineData(OrdinaryContainerRunOutcome.Unknown)]
    public void PartialAndUnknownOutcomesNameTheContainer(OrdinaryContainerRunOutcome outcome)
    {
        var presentation = ContainerRunOutcomePresenter.Report(
            LocalizationTests.English,
            new(outcome, Failure(outcome), "container-1", 3, null));

        Assert.Contains("container-1", presentation.Detail, StringComparison.Ordinal);
        Assert.True(presentation.MayHaveChanged);
    }

    [Fact]
    public void AnExitWithoutACodeNamesTheContainerAndNeverInventsACode()
    {
        var presentation = ContainerRunOutcomePresenter.Report(
            LocalizationTests.English,
            new(OrdinaryContainerRunOutcome.ExitedQuickly, OrdinaryContainerRunFailure.None, "container-1", null, null));
        var withCode = ContainerRunOutcomePresenter.Report(
            LocalizationTests.English,
            new(OrdinaryContainerRunOutcome.ExitedQuickly, OrdinaryContainerRunFailure.None, "container-1", 3, null));

        Assert.Equal("Container exited quickly", presentation.Title);
        Assert.Contains("exited during the observation window.", presentation.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("exit code", presentation.Detail, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("container-1", presentation.Detail, StringComparison.Ordinal);
        Assert.Contains("exit code 3", withCode.Detail, StringComparison.Ordinal);
        Assert.True(presentation.MayHaveChanged);
    }

    [Fact]
    public void ConflictFailuresUseSpecificMessages()
    {
        var name = ContainerRunOutcomePresenter.Report(
            LocalizationTests.English,
            new(OrdinaryContainerRunOutcome.CreateFailed,
                OrdinaryContainerRunFailure.NameConflict, null, null, null));
        var port = ContainerRunOutcomePresenter.Report(
            LocalizationTests.English,
            new(OrdinaryContainerRunOutcome.CreateFailed,
                OrdinaryContainerRunFailure.PortConflict, null, null, null));

        Assert.Contains("name is already in use", name.Detail, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("port is already in use", port.Detail, StringComparison.OrdinalIgnoreCase);
        // Nothing was created, so there is nothing new to read.
        Assert.False(name.MayHaveChanged);
        Assert.False(port.MayHaveChanged);
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("es-ES")]
    [InlineData("fr-FR")]
    [InlineData("ja-JP")]
    public void AFailureToMakeThePrivateFileHasItsOwnMessageInEveryLocaleAndSaysNothingWasCreated(string locale)
    {
        var values = XDocument.Load(Path.Combine(
                SourceTree.Root(), "src", "PodWin.App", "Strings", locale, "Resources.resw")).Root!
            .Elements("data").ToDictionary(
                element => (string)element.Attribute("name")!, element => (string)element.Element("value")!);
        var strings = new ResourceStrings(key => values[key]);

        var report = ContainerRunOutcomePresenter.Report(
            strings,
            new(OrdinaryContainerRunOutcome.CreateFailed, OrdinaryContainerRunFailure.PrivateFileUnavailable, null, null, null));

        Assert.Equal(values["ContainerRunOutcomeCreatePrivateFileMessage"], report.Detail);
        Assert.NotEqual(values["ContainerRunOutcomeCreateFailedMessage"], report.Detail);
        Assert.False(report.MayHaveChanged);
        Assert.Equal(OperationResult.Failed, report.Result);
    }

    [Theory]
    [InlineData(OrdinaryContainerRunFailure.OwnerBusy, "Another PodWin operation is running")]
    [InlineData(OrdinaryContainerRunFailure.StalePlan, "changed after you reviewed")]
    [InlineData(OrdinaryContainerRunFailure.SessionUnavailable, "session is not running")]
    [InlineData(OrdinaryContainerRunFailure.CapabilityUnavailable, "not available on this PC")]
    [InlineData(OrdinaryContainerRunFailure.Unclassified, "could not check the image")]
    [InlineData(OrdinaryContainerRunFailure.MountRefused, "shared folder changed after you reviewed")]
    [InlineData(OrdinaryContainerRunFailure.PortRefused, "published port is no longer free")]
    [InlineData(OrdinaryContainerRunFailure.None, "Nothing was changed.")]
    public void RefusedOutcomeNamesItsReason(OrdinaryContainerRunFailure failure, string expected)
    {
        var presentation = ContainerRunOutcomePresenter.Report(
            LocalizationTests.English,
            new(OrdinaryContainerRunOutcome.Refused, failure, null, null, null));

        Assert.Contains(expected, presentation.Detail, StringComparison.Ordinal);
        Assert.Contains("Nothing was changed.", presentation.Detail, StringComparison.Ordinal);
        Assert.Equal(OperationResult.NotStarted, presentation.Result);
    }

    [Fact]
    public void RefusedReasonsAreDistinctAndNeverClaimAnImageChange()
    {
        var messages = new[]
            {
                OrdinaryContainerRunFailure.OwnerBusy,
                OrdinaryContainerRunFailure.StalePlan,
                OrdinaryContainerRunFailure.SessionUnavailable,
                OrdinaryContainerRunFailure.CapabilityUnavailable,
                OrdinaryContainerRunFailure.Unclassified,
                OrdinaryContainerRunFailure.MountRefused,
                OrdinaryContainerRunFailure.PortRefused,
                OrdinaryContainerRunFailure.None
            }
            .Select(failure => ContainerRunOutcomePresenter.Report(
                LocalizationTests.English,
                new(OrdinaryContainerRunOutcome.Refused, failure, null, null, null)).Detail)
            .ToArray();

        Assert.Equal(messages.Length, messages.Distinct().Count());
        Assert.DoesNotContain(messages, message => message.Contains("Image changed", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("es-ES")]
    [InlineData("fr-FR")]
    [InlineData("ja-JP")]
    public void NewRefusalKeysExistWithTextInEveryLocale(string locale)
    {
        var root = XDocument.Load(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "Strings", locale, "Resources.resw")).Root!;
        var values = root.Elements("data").ToDictionary(
            element => (string)element.Attribute("name")!,
            element => (string)element.Element("value")!);
        string[] keys =
        [
            "ContainerRunOutcomeRefusedOwnerBusyMessage",
            "ContainerRunOutcomeRefusedStalePlanMessage",
            "ContainerRunOutcomeRefusedSessionUnavailableMessage",
            "ContainerRunOutcomeRefusedCapabilityUnavailableMessage",
            "ContainerRunOutcomeRefusedUnclassifiedMessage",
            "ContainerRunOutcomeRefusedMountMessage",
            "ContainerRunOutcomeRefusedPortMessage"
        ];

        foreach (var key in keys)
        {
            Assert.True(values.TryGetValue(key, out var value), key);
            Assert.False(string.IsNullOrWhiteSpace(value), key);
        }

        // The generic refusal text is the locale's own "nothing was changed" sentence.
        var generic = values["ContainerRunOutcomeRefusedMessage"];
        foreach (var key in keys)
            Assert.Contains(generic, values[key], StringComparison.Ordinal);
    }

    private static OrdinaryContainerRunFailure Failure(OrdinaryContainerRunOutcome outcome) => outcome switch
    {
        OrdinaryContainerRunOutcome.CreateFailed => OrdinaryContainerRunFailure.Unclassified,
        OrdinaryContainerRunOutcome.Refused => OrdinaryContainerRunFailure.StalePlan,
        OrdinaryContainerRunOutcome.ImageChanged => OrdinaryContainerRunFailure.ImageChanged,
        OrdinaryContainerRunOutcome.Unknown => OrdinaryContainerRunFailure.Unclassified,
        _ => OrdinaryContainerRunFailure.None
    };
}

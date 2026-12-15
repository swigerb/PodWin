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
            .Select(outcome => ContainerRunOutcomePresenter.Present(
                LocalizationTests.English,
                new(outcome, Failure(outcome), "container-1", 3, -2147467259)))
            .ToArray();

        Assert.Equal(outcomes.Length, presentations.Select(value => value.Title).Distinct().Count());
    }

    [Theory]
    [InlineData(OrdinaryContainerRunOutcome.Running, ContainerRunOutcomeSeverity.Success)]
    [InlineData(OrdinaryContainerRunOutcome.ExitedQuickly, ContainerRunOutcomeSeverity.Warning)]
    [InlineData(OrdinaryContainerRunOutcome.CreateFailed, ContainerRunOutcomeSeverity.Error)]
    [InlineData(OrdinaryContainerRunOutcome.CreatedStartFailed, ContainerRunOutcomeSeverity.Error)]
    [InlineData(OrdinaryContainerRunOutcome.Unknown, ContainerRunOutcomeSeverity.Warning)]
    public void Section35OutcomesHaveTheRequiredSeverity(
        OrdinaryContainerRunOutcome outcome,
        ContainerRunOutcomeSeverity expected)
    {
        var presentation = ContainerRunOutcomePresenter.Present(
            LocalizationTests.English,
            new(outcome, Failure(outcome), "container-1", 3, null));

        Assert.Equal(expected, presentation.Severity);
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
        var presentation = ContainerRunOutcomePresenter.Present(
            LocalizationTests.English,
            new(outcome, Failure(outcome), "container-1", 3, null));

        Assert.Equal(expectedTitle, presentation.Title);
        Assert.Contains(expectedMessageFragment, presentation.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(OrdinaryContainerRunOutcome.CreatedStartFailed)]
    [InlineData(OrdinaryContainerRunOutcome.ExitedQuickly)]
    [InlineData(OrdinaryContainerRunOutcome.Unknown)]
    public void PartialAndUnknownOutcomesExposeCopyId(OrdinaryContainerRunOutcome outcome)
    {
        var presentation = ContainerRunOutcomePresenter.Present(
            LocalizationTests.English,
            new(outcome, Failure(outcome), "container-1", 3, null));

        Assert.True(presentation.CanCopyContainerId);
        Assert.Equal("container-1", presentation.ContainerId);
        Assert.Contains("container-1", presentation.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ConflictFailuresUseSpecificMessages()
    {
        var name = ContainerRunOutcomePresenter.Present(
            LocalizationTests.English,
            new(OrdinaryContainerRunOutcome.CreateFailed,
                OrdinaryContainerRunFailure.NameConflict, null, null, null));
        var port = ContainerRunOutcomePresenter.Present(
            LocalizationTests.English,
            new(OrdinaryContainerRunOutcome.CreateFailed,
                OrdinaryContainerRunFailure.PortConflict, null, null, null));

        Assert.Contains("name is already in use", name.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("port is already in use", port.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(OrdinaryContainerRunFailure.OwnerBusy, "Another PodWin operation is running")]
    [InlineData(OrdinaryContainerRunFailure.StalePlan, "changed after you reviewed")]
    [InlineData(OrdinaryContainerRunFailure.SessionUnavailable, "session is not running")]
    [InlineData(OrdinaryContainerRunFailure.CapabilityUnavailable, "not available on this PC")]
    [InlineData(OrdinaryContainerRunFailure.Unclassified, "could not check the image")]
    [InlineData(OrdinaryContainerRunFailure.None, "Nothing was changed.")]
    public void RefusedOutcomeNamesItsReason(OrdinaryContainerRunFailure failure, string expected)
    {
        var presentation = ContainerRunOutcomePresenter.Present(
            LocalizationTests.English,
            new(OrdinaryContainerRunOutcome.Refused, failure, null, null, null));

        Assert.Contains(expected, presentation.Message, StringComparison.Ordinal);
        Assert.Contains("Nothing was changed.", presentation.Message, StringComparison.Ordinal);
        Assert.Equal(ContainerRunOutcomeSeverity.Informational, presentation.Severity);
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
                OrdinaryContainerRunFailure.None
            }
            .Select(failure => ContainerRunOutcomePresenter.Present(
                LocalizationTests.English,
                new(OrdinaryContainerRunOutcome.Refused, failure, null, null, null)).Message)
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
            ContainerRunOutcomePresenter.PostRunRefreshFailedKey
        ];

        foreach (var key in keys)
        {
            Assert.True(values.TryGetValue(key, out var value), key);
            Assert.False(string.IsNullOrWhiteSpace(value), key);
        }

        // The generic refusal text is the locale's own "nothing was changed" sentence.
        var generic = values["ContainerRunOutcomeRefusedMessage"];
        foreach (var key in keys.Take(5))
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

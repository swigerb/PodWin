using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PodWin.Core.Tests;

public sealed class PhysicalReleaseValidationDocsTests
{
    private const string procedurePath = @"docs\distribution\physical-release-validation.rst";

    [Fact]
    public void ProcedureExistsAndIsLinkedFromTheDocsIndex()
    {
        var procedure = SourceTree.Read(procedurePath);
        var index = SourceTree.Read(@"docs\README.rst");

        Assert.Contains("Physical release validation with Microsoft Scout", procedure,
            StringComparison.Ordinal);
        Assert.Contains("physical-release-validation.rst", index, StringComparison.Ordinal);
    }

    [Fact]
    public void ProcedureHasSeparateX64AndArm64TracksAndReportNames()
    {
        var procedure = SourceTree.Read(procedurePath);

        Assert.True(ProcedureHasSeparateTrackSections(procedure),
            "The document must contain RST heading syntax for both architecture tracks.");
        Assert.Contains("scout-x64-<version>-report.md", procedure, StringComparison.Ordinal);
        Assert.Contains("scout-arm64-<version>-report.md", procedure, StringComparison.Ordinal);
    }

    [Fact]
    public void SafetyBlockPinsConsentFixturePrivacyAndNoShutdownRules()
    {
        var procedure = SourceTree.Read(procedurePath);

        Assert.Contains("human is watching", procedure, StringComparison.Ordinal);
        Assert.Contains("approve each consent-bearing step", procedure, StringComparison.Ordinal);
        Assert.Contains(wslShutdownRule(), procedure, StringComparison.Ordinal);
        Assert.Contains("podwin-qual-", procedure, StringComparison.Ordinal);
        Assert.Contains("No secrets", procedure, StringComparison.Ordinal);
        Assert.Contains("environment values", procedure, StringComparison.Ordinal);
        Assert.Contains("container logs", procedure, StringComparison.Ordinal);
        Assert.Contains("inspect payloads", procedure, StringComparison.Ordinal);
        Assert.Contains("Developer Mode is off", procedure, StringComparison.Ordinal);
        Assert.Contains("makeappx.exe is not found", procedure, StringComparison.Ordinal);
        Assert.Contains("Install no software", procedure, StringComparison.Ordinal);
    }

    [Fact]
    public void ProcedurePinsVerdictVocabularyAndTheRealRunJourney()
    {
        var procedure = SourceTree.Read(procedurePath);

        Assert.Contains("Pass", procedure, StringComparison.Ordinal);
        Assert.Contains("Fail", procedure, StringComparison.Ordinal);
        Assert.Contains("Skip", procedure, StringComparison.Ordinal);
        Assert.Contains("Not run", procedure, StringComparison.Ordinal);
        Assert.True(ProcedureHasRealRunJourney(procedure),
            "Both tracks must retain executable Run, container lifecycle, and Logs steps.");
    }

    [Fact]
    public void ProcedurePinsNativeArm64ProcessAndHonestLimits()
    {
        var procedure = SourceTree.Read(procedurePath);

        Assert.Contains("native ARM64", procedure, StringComparison.Ordinal);
        Assert.Contains("Task Manager", procedure, StringComparison.Ordinal);
        Assert.Contains("Architecture", procedure, StringComparison.Ordinal);
        Assert.Contains("is not emulated", procedure, StringComparison.Ordinal);
        Assert.Contains("Narrator", procedure, StringComparison.Ordinal);
        Assert.Contains("mixed-DPI", procedure, StringComparison.Ordinal);
        Assert.Contains("owner-only", procedure, StringComparison.Ordinal);
    }

    [Fact]
    public void ProcedureUsesNoPinnedStoreVersionLiteral()
    {
        var procedure = SourceTree.Read(procedurePath);
        var runbook = SourceTree.Read(@"docs\distribution\store-submission-runbook.rst");
        var pin = Regex.Match(
            runbook,
            @"(?m)^The complete (?<version>[0-9]+\.[0-9]+\.[0-9]+\.[0-9]+) pin set is:",
            RegexOptions.CultureInvariant);

        Assert.True(pin.Success, "The Store runbook pin heading was not found.");
        Assert.DoesNotContain(pin.Groups["version"].Value, procedure, StringComparison.Ordinal);
    }

    [Fact]
    public void NegativeMutationsAreCaughtByEachRelevantGuard()
    {
        var procedure = SourceTree.Read(procedurePath);

        Assert.True(ProcedureHasSeparateTrackSections(procedure));
        Assert.False(ProcedureHasSeparateTrackSections(
            procedure.Replace("Track x64", "Track removed", StringComparison.Ordinal)));
        Assert.False(ProcedureHasSeparateTrackSections(
            procedure.Replace("Track ARM64", "Track removed", StringComparison.Ordinal)));
        Assert.False(ProcedureHasSafetyRule(procedure.Replace(wslShutdownRule(), "", StringComparison.Ordinal)));
        Assert.False(ProcedureHasRealRunJourney(procedure.Replace("Publish one port to this PC only", "", StringComparison.Ordinal)));
        Assert.False(ProcedureHasArm64NativeCheck(procedure.Replace("Task Manager", "", StringComparison.Ordinal)));
        Assert.False(ProcedureHasDocsIndexLink(
            SourceTree.Read(@"docs\README.rst").Replace("physical-release-validation.rst", "", StringComparison.Ordinal)));
        var phaseAStops =
            "If Developer Mode is off, Scout stops and asks the human watcher; Scout never changes it.";
        Assert.False(ProcedureHasPhaseAStops(procedure.Replace(phaseAStops, "", StringComparison.Ordinal)));
        Assert.False(ProcedureHasCreateReconnectStopFlow(
            procedure.Replace("Continue", "", StringComparison.Ordinal)));
        Assert.False(ProcedureHasCreateReconnectStopFlow(
            procedure.Replace("Reconnect & connect", "", StringComparison.Ordinal)));
        var stoppedProcedure = procedure
            .Replace("do not reconnect", "", StringComparison.Ordinal)
            .Replace("Do not reconnect", "", StringComparison.Ordinal);
        Assert.False(ProcedureHasCreateReconnectStopFlow(stoppedProcedure));
        Assert.False(ProcedureHasExecutableRunPortCases(
            procedure.Replace("Publish one port to this PC only", "", StringComparison.Ordinal)));
    }

    [Fact]
    public void MutatedEnglishRunResourceLabelsAreCaughtByExactKeyChecks()
    {
        var procedure = SourceTree.Read(procedurePath);
        var resources = SourceTree.Read(@"src\PodWin.App\Strings\en-US\Resources.resw");

        Assert.True(QuotedRunLabelsAgree(procedure, resources));
        Assert.False(QuotedRunLabelsAgree(procedure,
            MutateResourceValue(resources, "ContainerRunDialog.PrimaryButtonText", "MUTANT_REVIEW")));
        Assert.False(QuotedRunLabelsAgree(procedure,
            MutateResourceValue(resources, "ContainerRunName.Header", "MUTANT_CONTAINER_NAME")));
        Assert.False(QuotedRunLabelsAgree(procedure,
            MutateResourceValue(resources, "ContainerRunArguments.Header", "MUTANT_ARGUMENTS")));
        Assert.False(QuotedRunLabelsAgree(procedure,
            MutateResourceValue(resources, "ContainerRunHostPort.Header", "MUTANT_HOST_PORT")));
        Assert.False(QuotedRunLabelsAgree(procedure,
            MutateResourceValue(resources, "ContainerRunDialog.Title", "MUTANT_RUN_IMAGE")));
    }

    [Fact]
    public void ProcedurePinsCreateReconnectAndStopFlow()
    {
        var procedure = SourceTree.Read(procedurePath);
        var flat = Regex.Replace(procedure, @"\s+", " ");

        Assert.Contains("Set up your PodWin session", procedure, StringComparison.Ordinal);
        Assert.Contains("Continue", procedure, StringComparison.Ordinal);
        Assert.Contains("Create & connect", procedure, StringComparison.Ordinal);
        Assert.Contains("Reconnect", procedure, StringComparison.Ordinal);
        Assert.Contains("Reconnect & connect", procedure, StringComparison.Ordinal);
        Assert.Contains("podwin-qual-<arch>", procedure, StringComparison.Ordinal);
        Assert.Contains("Retained PodWin session data cannot be reused", procedure, StringComparison.Ordinal);
        Assert.Contains("Do not reconnect", flat, StringComparison.Ordinal);
        Assert.Contains("do not terminate", flat, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("The retained session name", procedure, StringComparison.Ordinal);
    }

    [Fact]
    public void ProcedurePinsExecutableRunPortCases()
    {
        var procedure = SourceTree.Read(procedurePath);

        Assert.True(Regex.Count(procedure, "Publish one port to this PC only") >= 2,
            "Both architecture tracks must turn port publishing on before port validation.");
        Assert.Contains("clamps to 1", procedure, StringComparison.Ordinal);
        Assert.Contains("clamps to 65535", procedure, StringComparison.Ordinal);
        Assert.Contains("Review remains disabled", procedure, StringComparison.Ordinal);
        Assert.Contains("host port 0", procedure, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("host port 70000", procedure, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void QuotedRunLabelsAgreeBetweenTheDocumentAndEnglishResources()
    {
        var procedure = SourceTree.Read(procedurePath);
        var resources = SourceTree.Read(@"src\PodWin.App\Strings\en-US\Resources.resw");
        Assert.True(QuotedRunLabelsAgree(procedure, resources),
            "Quoted Run labels must equal their exact English resource values.");
    }

    private static bool QuotedRunLabelsAgree(string procedure, string resources)
    {
        var root = XDocument.Parse(resources).Root
            ?? throw new InvalidOperationException("English Resources.resw has no root.");

        string[] labels =
        [
            "ContainerRunDialog.Title",
            "ContainerRunDialog.PrimaryButtonText",
            "ContainerRunName.Header",
            "ContainerRunArguments.Header",
            "ContainerRunPublish.Header",
            "ContainerRunHostPort.Header",
            "ContainerRunContainerPort.Header",
            "ContainerRunArgumentsHelp.Text",
        ];

        foreach (var key in labels)
        {
            var element = root.Descendants("data")
                .SingleOrDefault(e => (string?)e.Attribute("name") == key);
            if (element is null)
            {
                return false;
            }

            var value = element!.Element("value")?.Value;
            if (string.IsNullOrWhiteSpace(value) ||
                !procedure.Contains(value!, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    [Fact]
    public void RunArgumentsUseThreeLinesAndNoShellQuotedOneLine()
    {
        var procedure = SourceTree.Read(procedurePath);

        var block = @"       sh
       -c
       i=0; while true; do echo tick $i; i=$((i+1)); sleep 2; done";
        Assert.True(Regex.Count(procedure, Regex.Escape(block)) >= 2,
            "Both architecture tracks must show the exact three-line argument block.");
        Assert.DoesNotContain("sh -c \"i=0;", procedure, StringComparison.Ordinal);
    }

    private static bool ProcedureHasSeparateTrackSections(string procedure) =>
        Regex.IsMatch(procedure, @"^Track x64\r?\n-+\r?$", RegexOptions.Multiline | RegexOptions.CultureInvariant) &&
        Regex.IsMatch(procedure, @"^Track ARM64\r?\n-+\r?$", RegexOptions.Multiline | RegexOptions.CultureInvariant);

    private static string MutateResourceValue(string resources, string key, string mutantValue)
    {
        var pattern = @"(?s)(<data name=""" + Regex.Escape(key) +
            @"""[^>]*><value>).*?(</value></data>)";
        var result = Regex.Replace(resources, pattern,
            "$1" + mutantValue + "$2",
            RegexOptions.CultureInvariant);
        Assert.NotEqual(resources, result);
        return result;
    }

    private static bool ProcedureHasSafetyRule(string procedure) =>
        procedure.Contains(wslShutdownRule(), StringComparison.Ordinal);

    private static string wslShutdownRule() =>
        "Never run ``" + new string(['w', 's', 'l', ' ', '-', '-', 's', 'h', 'u', 't', 'd', 'o', 'w', 'n', '`', '`']);

    private static bool ProcedureHasRealRunJourney(string procedure) =>
        procedure.Contains("Publish one port to this PC only", StringComparison.Ordinal) &&
        procedure.Contains("Host port", StringComparison.Ordinal) &&
        procedure.Contains("Review", StringComparison.Ordinal) &&
        procedure.Contains("Container is running", StringComparison.Ordinal) &&
        procedure.Contains("Open Logs", StringComparison.Ordinal);

    private static bool ProcedureHasArm64NativeCheck(string procedure) =>
        procedure.Contains("Task Manager", StringComparison.Ordinal) &&
        procedure.Contains("native ARM64", StringComparison.Ordinal);

    private static bool ProcedureHasDocsIndexLink(string index) =>
        index.Contains("physical-release-validation.rst", StringComparison.Ordinal);

    private static bool ProcedureHasPhaseAStops(string procedure) =>
        procedure.Contains("Developer Mode is off", StringComparison.Ordinal) &&
        procedure.Contains("makeappx.exe is not found", StringComparison.Ordinal);

    private static bool ProcedureHasCreateReconnectStopFlow(string procedure) =>
        procedure.Contains("Set up your PodWin session", StringComparison.Ordinal) &&
        procedure.Contains("Continue", StringComparison.Ordinal) &&
        procedure.Contains("Create & connect", StringComparison.Ordinal) &&
        procedure.Contains("Reconnect & connect", StringComparison.Ordinal) &&
        procedure.Contains("do not reconnect", StringComparison.OrdinalIgnoreCase) &&
        procedure.Contains("do not terminate", StringComparison.OrdinalIgnoreCase);

    private static bool ProcedureHasExecutableRunPortCases(string procedure) =>
        Regex.Count(procedure, "Publish one port to this PC only") >= 2 &&
        procedure.Contains("clamps to 1", StringComparison.Ordinal) &&
        procedure.Contains("clamps to 65535", StringComparison.Ordinal) &&
        procedure.Contains("Review remains disabled", StringComparison.Ordinal);
}

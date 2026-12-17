using System.Text.RegularExpressions;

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

        Assert.Contains("Track x64", procedure, StringComparison.Ordinal);
        Assert.Contains("Track ARM64", procedure, StringComparison.Ordinal);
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
        var flat = Regex.Replace(procedure, @"\s+", " ");

        Assert.Contains("Pass", procedure, StringComparison.Ordinal);
        Assert.Contains("Fail", procedure, StringComparison.Ordinal);
        Assert.Contains("Skip", procedure, StringComparison.Ordinal);
        Assert.Contains("Not run", procedure, StringComparison.Ordinal);
        Assert.Contains("Run wizard", procedure, StringComparison.Ordinal);
        Assert.Contains("pull", flat, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("start a container", flat, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("open its logs", flat, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Stop, restart", procedure, StringComparison.Ordinal);
    }

    [Fact]
    public void ProcedurePinsNativeArm64ProcessAndHonestLimits()
    {
        var procedure = SourceTree.Read(procedurePath);

        Assert.Contains("native ARM64", procedure, StringComparison.Ordinal);
        Assert.Contains("Task Manager", procedure, StringComparison.Ordinal);
        Assert.Contains("Architecture", procedure, StringComparison.Ordinal);
        Assert.Contains("is not emulated", procedure, StringComparison.Ordinal);
        Assert.Contains("native ARM64", procedure, StringComparison.Ordinal);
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

        Assert.False(ProcedureHasTrack(procedure.Replace("Track x64", "", StringComparison.Ordinal)));
        Assert.False(ProcedureHasTrack(procedure.Replace("Track ARM64", "", StringComparison.Ordinal)));
        Assert.False(ProcedureHasSafetyRule(procedure.Replace(wslShutdownRule(), "", StringComparison.Ordinal)));
        Assert.False(ProcedureHasRunJourney(procedure.Replace("Run wizard", "", StringComparison.Ordinal)));
        Assert.False(ProcedureHasArm64NativeCheck(procedure.Replace("Task Manager", "", StringComparison.Ordinal)));
        Assert.False(ProcedureHasDocsIndexLink(
            SourceTree.Read(@"docs\README.rst").Replace("physical-release-validation.rst", "", StringComparison.Ordinal)));
        var phaseAStops =
            "If Developer Mode is off, Scout stops and asks the human watcher; Scout never changes it.";
        Assert.False(ProcedureHasPhaseAStops(procedure.Replace(phaseAStops, "", StringComparison.Ordinal)));
    }

    [Fact]
    public void QuotedRunLabelsAgreeBetweenTheDocumentAndEnglishResources()
    {
        var procedure = SourceTree.Read(procedurePath);
        var resources = SourceTree.Read(@"src\PodWin.App\Strings\en-US\Resources.resw");
        string[] labels =
        [
            "Run" + "\u2026",
            "Run image",
            "Container name",
            "Arguments",
            "Publish one port to this PC only",
            "Host port",
            "Container port",
            "Review",
            "Container is running",
            "One argument per line. No shell.",
        ];

        foreach (var label in labels)
        {
            Assert.Contains(label, procedure, StringComparison.Ordinal);
            Assert.Contains(label, resources, StringComparison.Ordinal);
        }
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

    private static bool ProcedureHasTrack(string procedure) =>
        procedure.Contains("Track x64", StringComparison.Ordinal) &&
        procedure.Contains("Track ARM64", StringComparison.Ordinal);

    private static bool ProcedureHasSafetyRule(string procedure) =>
        procedure.Contains(wslShutdownRule(), StringComparison.Ordinal);

    private static string wslShutdownRule() =>
        "Never run ``" + new string(['w', 's', 'l', ' ', '-', '-', 's', 'h', 'u', 't', 'd', 'o', 'w', 'n', '`', '`']);

    private static bool ProcedureHasRunJourney(string procedure) =>
        procedure.Contains("Run wizard", StringComparison.Ordinal);

    private static bool ProcedureHasArm64NativeCheck(string procedure) =>
        procedure.Contains("Task Manager", StringComparison.Ordinal) &&
        procedure.Contains("native ARM64", StringComparison.Ordinal);

    private static bool ProcedureHasDocsIndexLink(string index) =>
        index.Contains("physical-release-validation.rst", StringComparison.Ordinal);

    private static bool ProcedureHasPhaseAStops(string procedure) =>
        procedure.Contains("Developer Mode is off", StringComparison.Ordinal) &&
        procedure.Contains("makeappx.exe is not found", StringComparison.Ordinal);
}

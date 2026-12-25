using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace PodWin.Core.Tests;

public sealed class WackEvidenceTests
{
    private static readonly string[] architectures = ["x64", "arm64"];

    [Fact]
    public async Task ValidEvidenceProducesReleaseNotes()
    {
        using var fixture = new Fixture();

        PowerShellResult result = await RunAsync(fixture);

        Assert.Equal(0, result.ExitCode);
        string notes = await File.ReadAllTextAsync(fixture.OutputNotesFile);
        Assert.Contains("Base release notes", notes, StringComparison.Ordinal);
        Assert.Contains("## Store package validation", notes, StringComparison.Ordinal);
        Assert.Contains($"PodWin.msixupload SHA-256: `{fixture.UploadHash}`", notes);
        Assert.Contains($"`{fixture.X64Hash}`", notes);
        Assert.Contains($"`{fixture.Arm64Hash}`", notes);
        Assert.Contains("WACK run: https://github.example/actions/runs/1", notes);
        Assert.Contains("does not replace physical x64 or ARM64 validation", notes);
        string expected = string.Join(
            "\n",
            [
                "Base release notes",
                "",
                "## Store package validation",
                "",
                $"PodWin.msixupload SHA-256: `{fixture.UploadHash}`",
                "",
                "| Architecture | WACK result | Package SHA-256 | Checks reported |",
                "| --- | --- | --- | --- |",
                $"| x64 | PASS | `{fixture.X64Hash}` | 2 |",
                $"| arm64 | PASS | `{fixture.Arm64Hash}` | 2 |",
                "",
                "ARM64 WACK execution: WACK arm64 package on x64 host.",
                "WACK run: https://github.example/actions/runs/1",
                "",
                "Passing WACK is not Microsoft Store certification assurance and does not replace physical x64 or ARM64 validation.",
                ""
            ]);
        Assert.Equal(expected, notes.ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task PackageOverallFailureFailsClosedEvenWhenResultPasses()
    {
        using var fixture = new Fixture();
        fixture.WriteSummary(packageOverallResult: "FAIL");

        await AssertFailsAsync(fixture, "overallResult did not pass");
    }

    [Fact]
    public async Task NonEmptyFailedTestNamesFailClosed()
    {
        using var fixture = new Fixture();
        fixture.WriteSummary(failedTestNames: ["Application launch"]);

        await AssertFailsAsync(fixture, "failed test names");
    }

    [Fact]
    public async Task NonEmptyCleanupErrorsFailClosed()
    {
        using var fixture = new Fixture();
        fixture.WriteSummary(cleanupErrors: ["Package cleanup failed"]);

        await AssertFailsAsync(fixture, "cleanup errors");
    }

    [Theory]
    [InlineData("x64")]
    [InlineData("arm64")]
    public async Task MissingReportFailsClosed(string architecture)
    {
        using var fixture = new Fixture();
        File.Delete(fixture.ReportPath(architecture));

        await AssertFailsAsync(fixture, $"{architecture}-wack.xml");
    }

    [Theory]
    [InlineData("x64", "arm64")]
    [InlineData("arm64", "x64")]
    public async Task ReportNameMustMatchPackageArchitecture(
        string architecture,
        string otherArchitecture)
    {
        using var fixture = new Fixture();
        fixture.SetReportName(
            architecture,
            $"{otherArchitecture}-wack.xml");

        await AssertFailsAsync(fixture, $"does not name {architecture}-wack.xml");
    }

    [Fact]
    public async Task TamperedUploadHashFailsClosed()
    {
        using var fixture = new Fixture();
        await File.AppendAllTextAsync(fixture.UploadPath, "tampered");

        await AssertFailsAsync(fixture, "upload SHA-256 does not match");
    }

    [Theory]
    [InlineData("x64")]
    [InlineData("arm64")]
    public async Task TamperedPackageHashFailsClosed(string architecture)
    {
        using var fixture = new Fixture();
        await File.AppendAllTextAsync(fixture.PackagePath(architecture), "tampered");

        await AssertFailsAsync(fixture, $"package: {architecture}");
    }

    [Theory]
    [InlineData("summary")]
    [InlineData("package")]
    public async Task FailedResultFailsClosed(string scope)
    {
        using var fixture = new Fixture();
        fixture.WriteSummary(
            summaryResult: scope == "summary" ? "FAIL" : "PASS",
            packageResult: scope == "package" ? "FAIL" : "PASS");

        await AssertFailsAsync(fixture, "WACK did not pass");
    }

    [Fact]
    public async Task MissingSummaryFailsClosed()
    {
        using var fixture = new Fixture();
        File.Delete(fixture.SummaryPath);

        await AssertFailsAsync(fixture, "Missing WACK summary");
    }

    [Fact]
    public async Task SummaryWithUnexpectedPackageCountFailsClosed()
    {
        using var fixture = new Fixture();
        fixture.WriteSummary(packageCount: 1);

        await AssertFailsAsync(fixture, "both Store package architectures");
    }

    [Theory]
    [InlineData("x64")]
    [InlineData("arm64")]
    public async Task MissingReleasePackageFailsClosed(string architecture)
    {
        using var fixture = new Fixture();
        File.Delete(fixture.PackagePath(architecture));

        await AssertFailsAsync(fixture, "Expected x64 and ARM64 Store packages");
    }

    private static async Task AssertFailsAsync(Fixture fixture, string expected)
    {
        PowerShellResult result = await RunAsync(fixture);
        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains(expected, result.Output, StringComparison.Ordinal);
        Assert.False(File.Exists(fixture.OutputNotesFile));
    }

    private static async Task<PowerShellResult> RunAsync(Fixture fixture)
    {
        string script = Path.Combine(SourceTree.Root(), "tools", "Test-WackEvidence.ps1");
        var start = new ProcessStartInfo("pwsh")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (string argument in new[]
                 {
                     "-NoLogo", "-NoProfile", "-NonInteractive", "-File", script,
                     "-EvidenceDirectory", fixture.EvidenceDirectory,
                     "-UploadPath", fixture.UploadPath,
                     "-StorePackageDirectory", fixture.PackageDirectory,
                     "-RunUrl", "https://github.example/actions/runs/1",
                     "-InputNotesFile", fixture.InputNotesFile,
                     "-OutputNotesFile", fixture.OutputNotesFile
                 })
        {
            start.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(start) ??
            throw new InvalidOperationException("pwsh did not start.");
        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        Task<string> stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return new PowerShellResult(process.ExitCode, (await stdout) + await stderr);
    }

    private sealed class Fixture : IDisposable
    {
        public Fixture()
        {
            Directory = Path.Combine(
                Path.GetTempPath(),
                "podwin-wack-evidence-tests",
                Guid.NewGuid().ToString("N"));
            EvidenceDirectory = Path.Combine(Directory, "evidence");
            PackageDirectory = Path.Combine(Directory, "packages");
            UploadPath = Path.Combine(PackageDirectory, "PodWin.msixupload");
            InputNotesFile = Path.Combine(Directory, "release-notes.md");
            OutputNotesFile = Path.Combine(Directory, "output", "release-notes.md");
            SummaryPath = Path.Combine(EvidenceDirectory, "wack-summary.json");
            System.IO.Directory.CreateDirectory(EvidenceDirectory);
            System.IO.Directory.CreateDirectory(PackageDirectory);
            File.WriteAllText(UploadPath, "upload");
            File.WriteAllText(PackagePath("x64"), "x64 package");
            File.WriteAllText(PackagePath("arm64"), "arm64 package");
            File.WriteAllText(InputNotesFile, "Base release notes\n");
            File.WriteAllText(ReportPath("x64"), "<REPORT />");
            File.WriteAllText(ReportPath("arm64"), "<REPORT />");
            WriteSummary();
        }

        public string Directory { get; }
        public string EvidenceDirectory { get; }
        public string PackageDirectory { get; }
        public string UploadPath { get; }
        public string InputNotesFile { get; }
        public string OutputNotesFile { get; }
        public string SummaryPath { get; }
        public string UploadHash => Hash(UploadPath);
        public string X64Hash => Hash(PackagePath("x64"));
        public string Arm64Hash => Hash(PackagePath("arm64"));

        public string PackagePath(string architecture)
            => Path.Combine(PackageDirectory, $"PodWin_2.0.1_{architecture}.msix");

        public void WriteSummary(
            string summaryResult = "PASS",
            string packageResult = "PASS",
            int packageCount = 2,
            string packageOverallResult = "PASS",
            string[]? failedTestNames = null,
            string[]? cleanupErrors = null)
        {
            var packages = new JsonArray();
            foreach (string architecture in architectures.Take(packageCount))
            {
                packages.Add(new JsonObject
                {
                    ["architecture"] = architecture,
                    ["result"] = packageResult,
                    ["overallResult"] = packageOverallResult,
                    ["failedTestNames"] = JsonArray(failedTestNames ?? []),
                    ["report"] = $@"D:\agent\wack-evidence\{architecture}-wack.xml",
                    ["sha256"] = Hash(PackagePath(architecture)),
                    ["checksRan"] = new JsonArray("one", "two"),
                    ["execution"] = $"WACK {architecture} package on x64 host."
                });
            }

            var summary = new JsonObject
            {
                ["result"] = summaryResult,
                ["upload"] = new JsonObject { ["sha256"] = Hash(UploadPath) },
                ["packages"] = packages,
                ["cleanupErrors"] = JsonArray(cleanupErrors ?? [])
            };
            File.WriteAllText(SummaryPath, summary.ToJsonString());
        }

        public string ReportPath(string architecture)
            => Path.Combine(EvidenceDirectory, $"{architecture}-wack.xml");

        public void SetReportName(string architecture, string reportName)
        {
            JsonObject summary = JsonNode.Parse(File.ReadAllText(SummaryPath))!.AsObject();
            JsonObject package = summary["packages"]!
                .AsArray()
                .OfType<JsonObject>()
                .Single(value =>
                    value["architecture"]!.GetValue<string>() == architecture);
            package["report"] = $@"D:\agent\wack-evidence\{reportName}";
            File.WriteAllText(SummaryPath, summary.ToJsonString());
        }

        private static JsonArray JsonArray(IEnumerable<string> values)
            => new(values.Select(value => JsonValue.Create(value)).ToArray());

        private static string Hash(string path)
            => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));

        public void Dispose()
        {
            if (System.IO.Directory.Exists(Directory))
                System.IO.Directory.Delete(Directory, recursive: true);
        }
    }

    private sealed record PowerShellResult(int ExitCode, string Output);
}

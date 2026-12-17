using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace PodWin.Core.Tests;

public sealed class WackValidationTests
{
    [Fact]
    public async Task ReportParserPassesACleanReport()
    {
        ParseResult result = await ParseAsync(Report(
            new TestResult("17", "Application launch", "PASS", false)));

        Assert.Equal("PASS", result.Verdict);
        Assert.Equal("PASS", result.OverallResult);
        Assert.Empty(result.FailedTestNames);
        Assert.Empty(result.InformationalTestNames);
    }

    [Fact]
    public async Task ReportParserAcceptsAttributeAndChildFieldForms()
    {
        string xml = """
            <REPORT OVERALL_RESULT="PASS">
              <TEST Index="17" Description="Attribute launch" Result="PASS"
                    OPTIONAL="FALSE" EXECUTIONTIME="00:00:01" />
            </REPORT>
            """;

        ParseResult result = await ParseAsync(xml);

        Assert.Equal("PASS", result.Verdict);
        Assert.Equal("PASS", result.OverallResult);
    }

    [Fact]
    public async Task ReportParserFailsARequiredTest()
    {
        ParseResult result = await ParseAsync(Report(
            new TestResult("22", "Supported API check", "FAIL", false)));

        Assert.Equal("FAIL", result.Verdict);
        Assert.Equal(["Supported API check"], result.FailedTestNames);
    }

    [Theory]
    [InlineData("General metadata correctness")]
    [InlineData("Blocked executables")]
    public async Task ReportParserAllowsOnlyTheNamedOptionalInformationalFinding(string name)
    {
        ParseResult result = await ParseAsync(Report(
            new TestResult("38", name, "FAIL", true)));

        Assert.Equal("PASS", result.Verdict);
        Assert.Empty(result.FailedTestNames);
        Assert.Equal([name], result.InformationalTestNames);
    }

    [Fact]
    public async Task ReportParserDoesNotWaiveAnInformationalLookingThirdName()
    {
        ParseResult result = await ParseAsync(Report(
            new TestResult("39", "General metadata correctness preview", "FAIL", true)));

        Assert.Equal("FAIL", result.Verdict);
        Assert.Equal(
            ["General metadata correctness preview"],
            result.FailedTestNames);
        Assert.Empty(result.InformationalTestNames);
    }

    [Fact]
    public async Task ReportParserRejectsMalformedXml()
    {
        PowerShellResult result = await RunParserAsync(
            "<REPORT><TEST><Description>unterminated");

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("WACK report XML is malformed", result.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void ScriptPinsTheMachineSafetyAndCleanupGuards()
    {
        string script = SourceTree.Read(@"tools\Invoke-WackValidation.ps1")
            .ReplaceLineEndings("\n");

        AssertSafetyGuards(script);
    }

    [Fact]
    public void ScriptRequiresAbsoluteWackPathsAndPreservesAppcertOutput()
    {
        string script = SourceTree.Read(@"tools\Invoke-WackValidation.ps1")
            .ReplaceLineEndings("\n");

        Assert.Contains(
            "$PackageDirectory = (Resolve-Path -LiteralPath $PackageDirectory).Path",
            script,
            StringComparison.Ordinal);
        Assert.Contains(
            "$EvidenceDirectory = (Resolve-Path -LiteralPath $EvidenceDirectory).Path",
            script,
            StringComparison.Ordinal);
        Assert.Contains(
            "$appcertLogPath = Join-Path $EvidenceDirectory \"$architecture-appcert.log\"",
            script,
            StringComparison.Ordinal);
        Assert.Contains(
            "Tee-Object -FilePath $appcertLogPath",
            script,
            StringComparison.Ordinal);
        Assert.Contains(
            "Get-Content -LiteralPath $appcertLogPath -Tail 40",
            script,
            StringComparison.Ordinal);
    }

    [Fact]
    public void ScriptRejectsLosingAbsoluteWackPaths()
    {
        string script = SourceTree.Read(@"tools\Invoke-WackValidation.ps1")
            .ReplaceLineEndings("\n");
        string mutated = script.Replace(
            "$EvidenceDirectory = (Resolve-Path -LiteralPath $EvidenceDirectory).Path",
            string.Empty,
            StringComparison.Ordinal);

        Assert.NotEqual(script, mutated);
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(
            () => AssertAbsoluteWackPaths(mutated));
    }

    [Fact]
    public void ScriptRejectsDroppingTheFinallyCleanup()
    {
        string script = SourceTree.Read(@"tools\Invoke-WackValidation.ps1")
            .ReplaceLineEndings("\n");
        string mutated = script.Replace(
            "    finally {\n",
            "    catch {\n",
            StringComparison.Ordinal);

        Assert.NotEqual(script, mutated);
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => AssertSafetyGuards(mutated));
    }

    [Fact]
    public void ScriptRejectsWaivingAThirdFinding()
    {
        string script = SourceTree.Read(@"tools\Invoke-WackValidation.ps1")
            .ReplaceLineEndings("\n");
        string mutated = script.Replace(
            "'General metadata correctness', 'Blocked executables'",
            "'General metadata correctness', 'Blocked executables', 'Other finding'",
            StringComparison.Ordinal);

        Assert.NotEqual(script, mutated);
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => AssertSafetyGuards(mutated));
    }

    private static void AssertSafetyGuards(string script)
    {
        Assert.Contains(
            "$env:GITHUB_ACTIONS -ne 'true' -and -not $AllowOutsideCi",
            script,
            StringComparison.Ordinal);
        Assert.Contains(
            "Get-AppxPackage -AllUsers -Name 'MightyB.PodWin'",
            script,
            StringComparison.Ordinal);
        Assert.Contains(
            "$informationalNames = @('General metadata correctness', 'Blocked executables')",
            script,
            StringComparison.Ordinal);
        Assert.DoesNotContain("'Other finding'", script, StringComparison.Ordinal);
        Assert.Contains("    finally {\n", script, StringComparison.Ordinal);
        Assert.Contains("Remove-AppxPackage", script, StringComparison.Ordinal);
        Assert.Contains("'Cert:\\LocalMachine\\My'", script, StringComparison.Ordinal);
        Assert.Contains("'Cert:\\LocalMachine\\TrustedPeople'", script, StringComparison.Ordinal);
    }

    private static void AssertAbsoluteWackPaths(string script)
    {
        Assert.Contains(
            "$PackageDirectory = (Resolve-Path -LiteralPath $PackageDirectory).Path",
            script,
            StringComparison.Ordinal);
        Assert.Contains(
            "$EvidenceDirectory = (Resolve-Path -LiteralPath $EvidenceDirectory).Path",
            script,
            StringComparison.Ordinal);
    }

    private static string Report(params TestResult[] tests)
    {
        var report = new XElement("REPORT",
            new XElement("TOOLSET_ARCHITECTURE", "x64"),
            new XElement("OS", "Windows"),
            new XElement("VERSION", "26100.0"),
            new XElement("OVERALL_RESULT", "PASS"),
            new XElement("TESTS",
                tests.Select(test =>
                    new XElement("TEST",
                        new XAttribute("Index", test.Id),
                        new XElement("Description", test.Name),
                        new XElement("OPTIONAL", test.Optional ? "TRUE" : "FALSE"),
                        new XElement("Result", test.Result),
                        new XElement("EXECUTIONTIME", "00:00:01")))));
        return report.ToString(SaveOptions.DisableFormatting);
    }

    private static async Task<ParseResult> ParseAsync(string xml)
    {
        PowerShellResult process = await RunParserAsync(xml);
        Assert.Equal(0, process.ExitCode);
        using JsonDocument json = JsonDocument.Parse(process.Output.Trim());
        JsonElement root = json.RootElement;
        return new ParseResult(
            root.GetProperty("Verdict").GetString()!,
            root.GetProperty("OverallResult").GetString()!,
            root.GetProperty("FailedTestNames").EnumerateArray()
                .Select(value => value.GetString()!)
                .ToArray(),
            root.GetProperty("InformationalTestNames").EnumerateArray()
                .Select(value => value.GetString()!)
                .ToArray());
    }

    private static async Task<PowerShellResult> RunParserAsync(string xml)
    {
        string directory = Path.Combine(
            Path.GetTempPath(),
            "podwin-wack-tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string report = Path.Combine(directory, "report.xml");
        string encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(xml));
        string script = Path.Combine(SourceTree.Root(), "tools", "Invoke-WackValidation.ps1");
        try
        {
            await File.WriteAllTextAsync(report, xml);
            string command =
                $". '{script.Replace("'", "''", StringComparison.Ordinal)}'; " +
                "$parsed = ConvertFrom-WackReport -Path '" +
                report.Replace("'", "''", StringComparison.Ordinal) +
                "'; $parsed | ConvertTo-Json -Compress -Depth 8";
            var start = new ProcessStartInfo("pwsh")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (string argument in new[]
                     {
                         "-NoLogo", "-NoProfile", "-NonInteractive", "-Command", command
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
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private sealed record TestResult(string Id, string Name, string Result, bool Optional);
    private sealed record ParseResult(
        string Verdict,
        string OverallResult,
        string[] FailedTestNames,
        string[] InformationalTestNames);
    private sealed record PowerShellResult(int ExitCode, string Output);
}

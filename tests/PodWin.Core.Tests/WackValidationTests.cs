using System.Diagnostics;
using System.Text.Json;
using System.Xml.Linq;

namespace PodWin.Core.Tests;

public sealed class WackValidationTests
{
    private const string expectedStoreVersion = "1." + "5.0.0";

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
    public async Task ReportParserAcceptsRealHostedReportShape()
    {
        ParseResult result = await ParseAsync(Report(
            new TestResult("31", "App manifest", "PASS", false),
            new TestResult("58", "General metadata correctness", "FAIL", true),
            new TestResult("88", "Blocked executables", "FAIL", true)));

        Assert.Equal("PASS", result.Verdict);
        Assert.Empty(result.FailedTestNames);
        Assert.Equal(
            ["General metadata correctness", "Blocked executables"],
            result.InformationalTestNames);
    }

    [Fact]
    public async Task ReportParserMatchesElementAndAttributeNamesCaseInsensitively()
    {
        string xml = $"""
            <rEpOrT overall_result="PASS" partial_run="FALSE" app_name="MightyB.PodWin"
                    app_version="{expectedStoreVersion}">
              <requirements><requirement>
                <tEsT index="17" name="Mixed-case launch" description="Fallback"
                      optional="FALSE" executiontime="00:00:01">
                  <rEsUlT><![CDATA[PASS]]></rEsUlT>
                </tEsT>
              </requirement></requirements>
            </rEpOrT>
            """;

        ParseResult result = await ParseAsync(xml);

        Assert.Equal("PASS", result.Verdict);
        Assert.Equal("PASS", result.OverallResult);
        Assert.Empty(result.FailedTestNames);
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

    [Theory]
    [InlineData("General metadata correctness", "WARNING")]
    [InlineData("General metadata correctness", "NOT RUN")]
    [InlineData("Blocked executables", "WARNING")]
    [InlineData("Blocked executables", "NOT RUN")]
    public async Task ReportParserDoesNotWaiveNonFailResultForOptionalKnownFinding(
        string name,
        string testResult)
    {
        ParseResult result = await ParseAsync(Report(
            new TestResult("39", name, testResult, true)));

        Assert.Equal("FAIL", result.Verdict);
        Assert.Equal([name], result.FailedTestNames);
        Assert.Empty(result.InformationalTestNames);
    }

    [Fact]
    public async Task ReportParserDoesNotWaiveNonOptionalKnownFinding()
    {
        ParseResult result = await ParseAsync(Report(
            new TestResult("58", "General metadata correctness", "FAIL", false)));

        Assert.Equal("FAIL", result.Verdict);
        Assert.Equal(["General metadata correctness"], result.FailedTestNames);
        Assert.Empty(result.InformationalTestNames);
    }

    [Theory]
    [InlineData("WARNING")]
    [InlineData("NOT RUN")]
    public async Task ReportParserFailsEveryNonPassResult(string testResult)
    {
        ParseResult result = await ParseAsync(Report(
            new TestResult("40", "Unexpected result", testResult, false)));

        Assert.Equal("FAIL", result.Verdict);
        Assert.Equal(["Unexpected result"], result.FailedTestNames);
    }

    [Fact]
    public async Task ReportParserUsesNameBeforeLongDescription()
    {
        ParseResult result = await ParseAsync(Report(
            new TestResult("88", "Blocked executables", "FAIL", true)));

        Assert.Equal("PASS", result.Verdict);
        Assert.Equal(["Blocked executables"], result.InformationalTestNames);
    }

    [Fact]
    public async Task ReportParserRejectsMissingResult()
    {
        XDocument report = XDocument.Parse(Report(
            new TestResult("31", "App manifest", "PASS", false)));
        report.Descendants("RESULT").Single().Remove();

        PowerShellResult result = await RunParserAsync(
            report.ToString(SaveOptions.DisableFormatting));

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("missing NAME/DESCRIPTION or RESULT", result.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReportParserRejectsMissingNameAndDescription()
    {
        XDocument report = XDocument.Parse(Report(
            new TestResult("31", "App manifest", "PASS", false)));
        XElement test = report.Descendants("TEST").Single();
        test.Attribute("NAME")!.Remove();
        test.Attribute("DESCRIPTION")!.Remove();

        PowerShellResult result = await RunParserAsync(
            report.ToString(SaveOptions.DisableFormatting));

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("missing NAME/DESCRIPTION or RESULT", result.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReportParserFailsOverallFailure()
    {
        ParseResult result = await ParseAsync(RealReport(
            "FAIL", false, "MightyB.PodWin",
            new TestResult("31", "App manifest", "PASS", false)));

        Assert.Equal("FAIL", result.OverallResult);
        Assert.Equal("FAIL", result.Verdict);
    }

    [Theory]
    [InlineData(true, "MightyB.PodWin", "partial run")]
    [InlineData(false, "Other.Identity", "unexpected APP_NAME")]
    public async Task ReportParserRejectsStaleOrForeignReport(
        bool partialRun,
        string appName,
        string expected)
    {
        PowerShellResult result = await RunParserAsync(RealReport(
            "PASS", partialRun, appName,
            new TestResult("31", "App manifest", "PASS", false)));

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains(expected, result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("PARTIAL_RUN", "PARTIAL_RUN is missing")]
    [InlineData("APP_NAME", "APP_NAME is missing")]
    [InlineData("APP_VERSION", "APP_VERSION is missing")]
    public async Task ReportParserRejectsMissingIdentityAttribute(
        string attribute,
        string expected)
    {
        XDocument report = XDocument.Parse(Report(
            new TestResult("31", "App manifest", "PASS", false)));
        report.Root!.Attribute(attribute)!.Remove();

        PowerShellResult result = await RunParserAsync(
            report.ToString(SaveOptions.DisableFormatting));

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains(expected, result.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReportParserRejectsWrongAppVersion()
    {
        XDocument report = XDocument.Parse(Report(
            new TestResult("31", "App manifest", "PASS", false)));
        report.Root!.SetAttributeValue("APP_VERSION", "9.9.9.9");

        PowerShellResult result = await RunParserAsync(
            report.ToString(SaveOptions.DisableFormatting));

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains(
            "unexpected APP_VERSION '9.9.9.9'",
            result.Output,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReportParserRejectsZeroTests()
    {
        PowerShellResult result = await RunParserAsync(
            $"<REPORT OVERALL_RESULT=\"PASS\" APP_NAME=\"MightyB.PodWin\" " +
            $"APP_VERSION=\"{expectedStoreVersion}\" PARTIAL_RUN=\"FALSE\" />");

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("no TEST entries", result.Output, StringComparison.Ordinal);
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
    public void ScriptRequiresExpectedVersionInCi()
    {
        string script = SourceTree.Read(@"tools\Invoke-WackValidation.ps1")
            .ReplaceLineEndings("\n");

        Assert.Contains(
            "if ([string]::IsNullOrWhiteSpace($ExpectedVersion) -and -not $AllowOutsideCi) {\n" +
            "        throw 'ExpectedVersion is required in CI.'\n" +
            "    }",
            script,
            StringComparison.Ordinal);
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

    [Fact]
    public void ScriptRejectsCaseInsensitiveWaiverAndDroppedReportGuards()
    {
        string script = SourceTree.Read(@"tools\Invoke-WackValidation.ps1")
            .ReplaceLineEndings("\n");
        string waivedCaseMutation = script.Replace(
            "$informationalNames -ccontains $name",
            "$informationalNames -contains $name",
            StringComparison.Ordinal);
        string reportGuardMutation = script
            .Replace(
                "$partialRun.Trim() -ine 'FALSE'",
                "$partialRun.Trim() -ieq 'FALSE'",
                StringComparison.Ordinal)
            .Replace(
                "$appName.Trim() -cne 'MightyB.PodWin'",
                "$appName.Trim() -ceq 'MightyB.PodWin'",
                StringComparison.Ordinal);

        Assert.NotEqual(script, waivedCaseMutation);
        Assert.NotEqual(script, reportGuardMutation);
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(
            () => AssertSafetyGuards(waivedCaseMutation));
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(
            () => AssertReportGuards(reportGuardMutation));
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
        Assert.Contains(
            "$informationalNames -ccontains $name",
            script,
            StringComparison.Ordinal);
        Assert.Contains("    finally {\n", script, StringComparison.Ordinal);
        Assert.Contains("Remove-AppxPackage", script, StringComparison.Ordinal);
        Assert.Contains("'Cert:\\LocalMachine\\My'", script, StringComparison.Ordinal);
        Assert.Contains("'Cert:\\LocalMachine\\TrustedPeople'", script, StringComparison.Ordinal);
        AssertReportGuards(script);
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

    private static void AssertReportGuards(string script)
    {
        Assert.Contains("[string]$ExpectedVersion", script, StringComparison.Ordinal);
        Assert.Contains(
            "[string]::IsNullOrWhiteSpace($partialRun)",
            script,
            StringComparison.Ordinal);
        Assert.Contains(
            "$partialRun.Trim() -ine 'FALSE'",
            script,
            StringComparison.Ordinal);
        Assert.Contains(
            "[string]::IsNullOrWhiteSpace($appName)",
            script,
            StringComparison.Ordinal);
        Assert.Contains(
            "$appName.Trim() -cne 'MightyB.PodWin'",
            script,
            StringComparison.Ordinal);
        Assert.Contains(
            "[string]::IsNullOrWhiteSpace($appVersion)",
            script,
            StringComparison.Ordinal);
        Assert.Contains(
            "$appVersion.Trim() -cne $ExpectedVersion",
            script,
            StringComparison.Ordinal);
        Assert.Contains(
            "if ($testResult -cne 'PASS')",
            script,
            StringComparison.Ordinal);
    }

    private static string Report(params TestResult[] tests)
        => RealReport("PASS", false, "MightyB.PodWin", tests);

    private static string RealReport(
        string overallResult,
        bool partialRun,
        string appName,
        params TestResult[] tests)
    {
        var report = new XElement("REPORT",
            new XAttribute("OVERALL_RESULT", overallResult),
            new XAttribute("VERSION", "10.0.26100.9457"),
            new XAttribute("TOOLSET_ARCHITECTURE", "x64"),
            new XAttribute("APP_TYPE", "Centennial"),
            new XAttribute("APP_NAME", appName),
            new XAttribute("APP_VERSION", expectedStoreVersion),
            new XAttribute("PARTIAL_RUN", partialRun ? "TRUE" : "FALSE"),
            new XElement("REQUIREMENTS",
                new XElement("REQUIREMENT",
                    new XAttribute("NUMBER", "12"),
                    new XAttribute("TITLE", "Package compliance test"),
                    tests.Select(test =>
                        new XElement("TEST",
                            new XAttribute("INDEX", test.Id),
                            new XAttribute("NAME", test.Name),
                            new XAttribute("DESCRIPTION", "Long hosted-kit description."),
                            new XAttribute("EXECUTIONTIME", "00h:00m:01s.00ms"),
                            new XAttribute("OPTIONAL", test.Optional ? "TRUE" : "FALSE"),
                            new XElement("MESSAGES",
                                new XElement("MESSAGE", test.Result == "FAIL" ? "Finding." : "Passed.")),
                            new XElement("RESULT", new XCData(test.Result)))))));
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
        string script = Path.Combine(SourceTree.Root(), "tools", "Invoke-WackValidation.ps1");
        try
        {
            await File.WriteAllTextAsync(report, xml);
            string command =
                $". '{script.Replace("'", "''", StringComparison.Ordinal)}'; " +
                "$parsed = ConvertFrom-WackReport -Path '" +
                report.Replace("'", "''", StringComparison.Ordinal) +
                    $"' -ExpectedVersion '{expectedStoreVersion}'; " +
                    "$parsed | ConvertTo-Json -Compress -Depth 8";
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

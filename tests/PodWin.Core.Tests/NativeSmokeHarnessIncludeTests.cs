using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace PodWin.Core.Tests;

public sealed class NativeSmokeHarnessIncludeTests
{
    private static readonly string[] expectedSyntheticParts =
        ["Test-Startup.One.ps1", "Test-Startup.Two.ps1"];

    [Fact]
    public void RealHarnessIncludesEveryPartExactlyOnceInTextualOrder()
    {
        var entry = HarnessSource.SourceEntry;
        var root = File.ReadAllText(entry);
        var expanded = HarnessSource.Expand(entry);
        var include = new Regex(
            @"(?m)^\. \(Join-Path \$PSScriptRoot '(?<part>Test-Startup\.[A-Za-z0-9]+\.ps1)'\)\r?\n",
            RegexOptions.CultureInvariant);
        var matches = include.Matches(root).Cast<Match>().ToArray();
        var included = matches.Select(match => match.Groups["part"].Value).ToArray();
        var toolDirectory = Path.GetDirectoryName(entry)!;
        var parts = Directory.EnumerateFiles(
                toolDirectory, "Test-Startup.*.ps1", SearchOption.TopDirectoryOnly)
            .Select(Path.GetFileName)
            .Where(file => file is not ("Test-Startup.ps1" or "Test-StartupDiagnostics.ps1"))
            .Order(StringComparer.Ordinal)
            .ToArray();
        var mainTryLine = root.Split('\n').Select((line, index) => (line, index))
            .Where(item => Regex.IsMatch(item.line, @"^try\s*\{\s*$", RegexOptions.CultureInvariant))
            .Select(item => item.index + 1)
            .Single();

        Assert.Equal(parts, included.Order(StringComparer.Ordinal));
        Assert.Equal(included.Length, included.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(parts.Length, matches.Length);
        Assert.All(matches, match =>
        {
            var line = root[..match.Index].Count(character => character == '\n') + 1;
            Assert.True(line > 432, $"Harness include starts too early: line {line}.");
            Assert.True(line < mainTryLine, $"Harness include starts inside the main try: line {line}.");
        });
        Assert.DoesNotContain("\n. (Join-Path $PSScriptRoot 'Test-Startup.", expanded,
            StringComparison.Ordinal);
        Assert.DoesNotContain('\uFEFF', expanded);

        foreach (var part in parts)
        {
            var outputPart = Path.Combine(
                AppContext.BaseDirectory, "StartupDiagnostics", part!);
            Assert.True(File.Exists(outputPart), $"Uncopied harness part: {part}");
            var bytes = File.ReadAllBytes(outputPart);
            Assert.True(
                bytes.Length >= 4 &&
                bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF,
                $"Harness part lacks a UTF-8 BOM: {part}");
            Assert.Equal((byte)'\n', bytes[^1]);
        }
    }

    [Fact]
    public void ExpansionCoversMissingDuplicateNestedUnknownAndFinalNewlineContracts()
    {
        var root = CreateSyntheticRoot();
        try
        {
            File.WriteAllText(Path.Combine(root, "Test-Startup.ps1"),
                ". (Join-Path $PSScriptRoot 'Test-Startup.Missing.ps1')\r\n");
            Assert.Throws<FileNotFoundException>(() =>
                HarnessSource.Expand(Path.Combine(root, "Test-Startup.ps1")));

            File.WriteAllText(Path.Combine(root, "Test-Startup.ps1"),
                ". (Join-Path $PSScriptRoot 'Test-Startup.One.ps1')\r\n" +
                ". (Join-Path $PSScriptRoot 'Test-Startup.One.ps1')\r\n");
            File.WriteAllText(Path.Combine(root, "Test-Startup.One.ps1"), "function One {}\r\n");
            Assert.Throws<InvalidDataException>(() =>
                HarnessSource.Expand(Path.Combine(root, "Test-Startup.ps1")));

            File.WriteAllText(Path.Combine(root, "Test-Startup.ps1"),
                ". (Join-Path $PSScriptRoot 'Test-Startup.One.ps1')\r\n");
            File.WriteAllText(Path.Combine(root, "Test-Startup.One.ps1"),
                ". (Join-Path $PSScriptRoot 'Test-Startup.Two.ps1')\r\n");
            Assert.Throws<InvalidDataException>(() =>
                HarnessSource.Expand(Path.Combine(root, "Test-Startup.ps1")));

            File.Delete(Path.Combine(root, "Test-Startup.One.ps1"));
            File.WriteAllText(Path.Combine(root, "Test-Startup.Unknown.ps1"), "function Unknown {}\r\n");
            File.WriteAllText(Path.Combine(root, "Test-Startup.ps1"), "function Root {}\r\n");
            Assert.Throws<InvalidDataException>(() =>
                HarnessSource.Expand(Path.Combine(root, "Test-Startup.ps1")));

            File.Delete(Path.Combine(root, "Test-Startup.Unknown.ps1"));
            File.WriteAllText(Path.Combine(root, "Test-Startup.One.ps1"), "function One {}");
            File.WriteAllText(Path.Combine(root, "Test-Startup.ps1"),
                ". (Join-Path $PSScriptRoot 'Test-Startup.One.ps1')\r\n");
            Assert.Throws<InvalidDataException>(() =>
                HarnessSource.Expand(Path.Combine(root, "Test-Startup.ps1")));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void ExpansionPreservesOrderStripsBomAndRejectsDuplicates()
    {
        var root = CreateSyntheticRoot();
        try
        {
            var entry = Path.Combine(root, "Test-Startup.ps1");
            var one = Path.Combine(root, "Test-Startup.One.ps1");
            var two = Path.Combine(root, "Test-Startup.Two.ps1");
            File.WriteAllText(entry,
                "before\r\n. (Join-Path $PSScriptRoot 'Test-Startup.One.ps1')\r\n" +
                ". (Join-Path $PSScriptRoot 'Test-Startup.Two.ps1')\r\nafter\r\n");
            File.WriteAllText(one, "function One {}\r\n",
                new System.Text.UTF8Encoding(true));
            File.WriteAllText(two, "function Two {}\r\n",
                new System.Text.UTF8Encoding(true));

            var expanded = HarnessSource.Expand(entry);
            Assert.Equal("before\r\nfunction One {}\r\nfunction Two {}\r\nafter\r\n", expanded);
            Assert.DoesNotContain('\uFEFF', expanded);
            Assert.Equal(
                expectedSyntheticParts,
                HarnessSource.IncludedParts(entry));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void FreshReadsAndMaterializationDetectChangesCorruptionAndRaces()
    {
        var root = CreateSyntheticRoot();
        try
        {
            var entry = Path.Combine(root, "Test-Startup.ps1");
            var expandedRoot = Path.Combine(root, "expanded");
            File.WriteAllText(entry, "one\r\n");
            var firstText = HarnessSource.Expand(entry);
            var firstPath = HarnessSource.Materialize(firstText, expandedRoot);

            File.WriteAllText(entry, "two\r\n");
            var secondText = HarnessSource.Expand(entry);
            var secondPath = HarnessSource.Materialize(secondText, expandedRoot);
            Assert.Equal("two\r\n", HarnessSource.Expand(entry));
            Assert.NotEqual(firstPath, secondPath);

            var bytes = File.ReadAllBytes(secondPath);
            File.WriteAllBytes(secondPath,
                new System.Text.UTF8Encoding(true).GetBytes("corrupted\r\n"));
            Assert.Throws<InvalidDataException>(() =>
                HarnessSource.Materialize(secondText, expandedRoot));
            Assert.True(bytes.Length > 0);

            var raceRoot = Path.Combine(root, "race");
            var text = "identical\r\n";
            var paths = new ConcurrentBag<string>();
            Parallel.For(0, 16, _ =>
                paths.Add(HarnessSource.Materialize(text, raceRoot)));
            Assert.All(paths, path => Assert.Equal(paths.First(), path));
            Assert.Equal(text, File.ReadAllText(paths.First()));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void AllPublicSourceReaderShapesReadFreshText()
    {
        var root = CreateSyntheticRoot();
        try
        {
            var entry = Path.Combine(root, "Test-Startup.ps1");
            var expandedRoot = Path.Combine(root, "expanded");
            var testDirectory = Path.Combine(root, "tests");
            Directory.CreateDirectory(testDirectory);

            File.WriteAllText(entry, "one\r\n");
            Assert.Equal("one\r\n", HarnessSource.ReadSource(entry));
            Assert.Equal("one\r\n", HarnessSource.ReadOutput(entry));

            File.WriteAllText(entry, "two\r\n");
            Assert.Equal("two\r\n", HarnessSource.ReadSource(entry));
            Assert.Equal("two\r\n", HarnessSource.ReadOutput(entry));
            Assert.Equal("two\r\n", File.ReadAllText(
                HarnessSource.ExpandedSourcePath(entry, expandedRoot)));
            Assert.Equal("two\r\n", File.ReadAllText(
                HarnessSource.ExpandedOutputPath(entry, expandedRoot)));

            var nativeSmoke = Path.Combine(testDirectory, "NativeSmokeRuntimeTests.cs");
            File.WriteAllText(nativeSmoke, "one");
            Assert.Equal("one", HarnessSource.ReadNativeSmokeRuntimeTestsSource(testDirectory));
            File.WriteAllText(nativeSmoke, "two");
            Assert.Equal("two", HarnessSource.ReadNativeSmokeRuntimeTestsSource(testDirectory));

            var staticFields = typeof(HarnessSource).GetFields(
                System.Reflection.BindingFlags.Static |
                System.Reflection.BindingFlags.Public |
                System.Reflection.BindingFlags.NonPublic);
            Assert.All(staticFields, field =>
            {
                Assert.True(
                    field.Name is "entry" or "include",
                    $"Unexpected HarnessSource static field: {field.Name}");
                Assert.False(field.FieldType.IsGenericType &&
                    field.FieldType.GetGenericTypeDefinition().FullName == "System.Lazy`1",
                    $"Lazy source cache forbidden: {field.Name}");
            });
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void RawHarnessLiteralGuardAndAllowlistRemainExact()
    {
        var testRoot = Path.Combine(SourceTree.Root(), "tests", "PodWin.Core.Tests");
        var allowed = new HashSet<(string File, string Member)>(
            new[]
            {
                ("NativeSmokeRuntimeTests.CrashPreview.cs", "MissingEvidenceDirectoryFailsBeforeLaunchingPodWin"),
                ("NativeSmokeRuntimeTests.CrashPreview.cs", "CrashPreviewHarnessUsesTaskDialogNamesAndSafeDismissal"),
                ("NativeSmokeRuntimeTests.CloseWithDialog.cs", "ConsentUxHarnessPinsSafeDefaultsTonesAndNeutralButtonPixels"),
                ("HarnessParameterBindingTests.cs", "InvalidResolverPairStopsBeforeHarnessLaunch"),
                ("NativeSmokeHarnessIncludeTests.cs", "RealHarnessIncludesEveryPartExactlyOnceInTextualOrder"),
                ("NativeSmokeHarnessIncludeTests.cs", "ExpansionCoversMissingDuplicateNestedUnknownAndFinalNewlineContracts"),
                ("NativeSmokeHarnessIncludeTests.cs", "ExpansionPreservesOrderStripsBomAndRejectsDuplicates"),
                ("NativeSmokeHarnessIncludeTests.cs", "FreshReadsAndMaterializationDetectChangesCorruptionAndRaces"),
                ("NativeSmokeHarnessIncludeTests.cs", "AllPublicSourceReaderShapesReadFreshText"),
                ("NativeSmokeHarnessIncludeTests.cs", "ContainsRawHarnessPathLiteral"),
                ("NativeSmokeHarnessIncludeTests.cs", "RawHarnessLiteralGuardAndAllowlistRemainExact")
            }.Select(item => (item.Item1, item.Item2)));

        foreach (var file in Directory.EnumerateFiles(testRoot, "*.cs", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(testRoot, file).Replace('\\', '/');
            var source = File.ReadAllText(file);
            if (relative.Equals("HarnessSource.cs", StringComparison.Ordinal))
                continue;

            foreach (var member in FindMembers(source))
            {
                var rawReference = ContainsRawHarnessPathLiteral(member.Body);
                if (rawReference)
                {
                    var fileName = Path.GetFileName(file);
                    Assert.True(
                        allowed.Contains((fileName, member.Name)),
                        $"Raw harness reference outside allowlist: {fileName}.{member.Name}");
                }
            }
        }

        var nsrt = HarnessSource.ReadNativeSmokeRuntimeTestsSource();
        var hpbt = File.ReadAllText(Path.Combine(testRoot, "HarnessParameterBindingTests.cs"));
        Assert.Contains("MissingEvidenceDirectoryFailsBeforeLaunchingPodWin", nsrt, StringComparison.Ordinal);
        Assert.Contains("CrashPreviewHarnessUsesTaskDialogNamesAndSafeDismissal", nsrt, StringComparison.Ordinal);
        Assert.Contains("ConsentUxHarnessPinsSafeDefaultsTonesAndNeutralButtonPixels", nsrt, StringComparison.Ordinal);
        Assert.Contains("InvalidResolverPairStopsBeforeHarnessLaunch", hpbt, StringComparison.Ordinal);
        Assert.Equal(11, allowed.Count);
    }

    [Fact]
    public void WindowsPowerShellCanParseAndDotSourceEveryRealHarnessPart()
    {
        var realEntry = HarnessSource.SourceEntry;
        var escapedEntry = realEntry.Replace("'", "''");
        var script = $$"""
            $ErrorActionPreference = 'Stop'
            $tokens = $null
            $errors = $null
            $root = [Management.Automation.Language.Parser]::ParseFile('{{escapedEntry}}', [ref] $tokens, [ref] $errors)
            if ($errors.Count) { throw ($errors | Out-String) }
            if ($root.EndBlock.Statements.Count -eq 0 -or
                $root.EndBlock.Statements[-1] -isnot [Management.Automation.Language.TryStatementAst]) {
                throw 'The harness root last top-level statement is not the main try.'
            }
            $parts = @(Get-ChildItem -LiteralPath '{{Path.GetDirectoryName(realEntry)!.Replace("'", "''")}}' -Filter 'Test-Startup.*.ps1' |
                Where-Object Name -NotIn @('Test-Startup.ps1', 'Test-StartupDiagnostics.ps1') |
                Sort-Object Name)
            foreach ($part in $parts) {
                $partTokens = $null
                $partErrors = $null
                $ast = [Management.Automation.Language.Parser]::ParseFile(
                    $part.FullName, [ref] $partTokens, [ref] $partErrors)
                if ($partErrors.Count) { throw "$($part.Name): $($partErrors | Out-String)" }
                if ($null -ne $ast.ParamBlock) { throw "$($part.Name): param block moved into a part." }
                if ($ast.UsingStatements.Count -ne 0) { throw "$($part.Name): using statement moved into a part." }
                if ($null -ne $ast.ScriptRequirements) { throw "$($part.Name): #requires moved into a part." }
                if ($null -ne $ast.BeginBlock) { throw "$($part.Name): begin block moved into a part." }
                if ($null -ne $ast.ProcessBlock) { throw "$($part.Name): process block moved into a part." }
                if ($null -ne $ast.DynamicParamBlock) { throw "$($part.Name): dynamicparam block moved into a part." }
                if ($null -ne $ast.EndBlock -and -not $ast.EndBlock.Unnamed) {
                    throw "$($part.Name): named end block moved into a part."
                }
                $strictModeCommands = @($ast.FindAll({
                    param($node)
                    if ($node -isnot [Management.Automation.Language.CommandAst]) { return }
                    if ($node.CommandElements.Count -eq 0) { return }
                    $name = $node.CommandElements[0]
                    if ($name -is [Management.Automation.Language.StringConstantExpressionAst] -and
                        $name.Value -ieq 'Set-StrictMode') { $node }
                }, $true))
                if ($strictModeCommands.Count -ne 0) { throw "$($part.Name): Set-StrictMode moved into a part." }
                if (@($ast.EndBlock.Statements | Where-Object {
                    $_ -isnot [Management.Automation.Language.FunctionDefinitionAst]
                }).Count) { throw "$($part.Name): non-function top-level statement." }
                $errorActionAssignments = @($ast.FindAll({
                    param($node)
                    if ($node -isnot [Management.Automation.Language.AssignmentStatementAst]) { return }
                    if ($node.Left -is [Management.Automation.Language.VariableExpressionAst] -and
                        $node.Left.VariablePath.UserPath -ieq 'ErrorActionPreference') { $node }
                }, $true))
                if ($errorActionAssignments.Count -ne 0) { throw "$($part.Name): ErrorActionPreference assignment moved into a part." }
                $exitStatements = @($ast.FindAll({
                    param($node)
                    $node -is [Management.Automation.Language.ExitStatementAst]
                }, $true))
                if ($exitStatements.Count -ne 0) { throw "$($part.Name): exit statement moved into a part." }
                $specialVariables = @($ast.FindAll({
                    param($node)
                    if ($node -isnot [Management.Automation.Language.VariableExpressionAst]) { return }
                    if ($node.VariablePath.UserPath -iin @('PSCommandPath', 'MyInvocation')) { $node }
                }, $true))
                if ($specialVariables.Count -ne 0) {
                    $names = @($specialVariables | ForEach-Object {
                        $_.VariablePath.UserPath
                    } | Select-Object -Unique)
                    throw "$($part.Name): forbidden variable use $($names -join ', ')."
                }
                $rootLaunches = @($ast.FindAll({
                    param($node)
                    if ($node -isnot [Management.Automation.Language.AssignmentStatementAst]) { return }
                    if ($node.Left -isnot [Management.Automation.Language.VariableExpressionAst] -or
                        $node.Left.VariablePath.UserPath -ne 'process') { return }
                    $commands = @($node.Right.FindAll({
                        param($rightNode)
                        $rightNode -is [Management.Automation.Language.CommandAst]
                    }, $true))
                    if ($commands.Count -ne 1) { return }
                    $command = $commands[0]
                    if ($command.CommandElements.Count -ne 2) { return }
                    $name = $command.CommandElements[0]
                    $argument = $command.CommandElements[1]
                    if ($name -is [Management.Automation.Language.StringConstantExpressionAst] -and
                        $name.Value -ieq 'Invoke-StartupProcess' -and
                        $argument -is [Management.Automation.Language.VariableExpressionAst] -and
                        $argument.VariablePath.UserPath -ieq 'startInfo') { $node }
                }, $true))
                if ($rootLaunches.Count -ne 0) {
                    throw "$($part.Name): root launch line moved into a part."
                }
                $expected = @($ast.EndBlock.Statements |
                    ForEach-Object Name | Sort-Object -Unique)
                $runspace = [runspacefactory]::CreateRunspace()
                try {
                    $runspace.Open()
                    $loader = [powershell]::Create()
                    try {
                        $loader.Runspace = $runspace
                        [void]$loader.AddScript('Set-StrictMode -Version Latest').Invoke()
                        $loader.Commands.Clear()
                        $baseline = @($loader.AddScript(
                            'Get-ChildItem Function: | ForEach-Object Name').Invoke())
                        $loader.Commands.Clear()
                        [void]$loader.AddScript(". '$($part.FullName)'").Invoke()
                        if ($loader.HadErrors) { throw "$($part.Name): $($loader.Streams.Error | Out-String)" }
                        $loader.Commands.Clear()
                        $actual = @($loader.AddScript(
                            'Get-ChildItem Function: | ForEach-Object Name').Invoke() |
                                Where-Object { $_ -notin $baseline } | Sort-Object -Unique)
                        if (@(Compare-Object $expected $actual).Count -ne 0) {
                            throw "$($part.Name): function definitions differ after dot-source."
                        }
                    }
                    finally {
                        $loader.Dispose()
                    }
                }
                finally {
                    $runspace.Dispose()
                }
            }
            """;

        RunWindowsPowerShell(script);
    }

    private static void RunWindowsPowerShell(string script)
    {
        var start = new System.Diagnostics.ProcessStartInfo(
            Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", script })
            start.ArgumentList.Add(argument);

        using var process = System.Diagnostics.Process.Start(start)!;
        Assert.True(process.WaitForExit(120000), "Windows PowerShell include-contract child timed out.");
        var output = process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        Assert.True(process.ExitCode == 0, error);
        Assert.True(string.IsNullOrWhiteSpace(error), error);
        Assert.True(string.IsNullOrWhiteSpace(output), output);
    }

    private static bool ContainsRawHarnessPathLiteral(string body)
    {
        var stringLiteral = new Regex(
            @"(?:\$@|@\$|\$|@)?""(?<value>(?:[^""\r\n]|"""")*)""",
            RegexOptions.CultureInvariant);
        foreach (Match match in stringLiteral.Matches(body))
        {
            var value = match.Groups["value"].Value.Replace("\"\"", "\"", StringComparison.Ordinal);
            if (value.EndsWith("Test-Startup.ps1", StringComparison.Ordinal) ||
                Regex.IsMatch(
                    value,
                    @"(?:^|[\\/])Test-Startup\.[A-Za-z0-9_-]+\.ps1$",
                    RegexOptions.CultureInvariant))
                return true;
        }

        return false;
    }

    private static string CreateSyntheticRoot()
    {
        var root = Path.Combine(
            SourceTree.Root(), "artifacts", "HarnessSourceTests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private static List<(string Name, string Body)> FindMembers(string source)
    {
        var members = new List<(string Name, string Body)>();
        var signature = new Regex(
            @"\b(?:public|private|internal|protected)\s+(?:static\s+|async\s+|sealed\s+)*[^\s({;]+\s+(?<name>[A-Za-z_][A-Za-z0-9_]*)\s*\(",
            RegexOptions.CultureInvariant);
        var matches = signature.Matches(source).Cast<Match>().ToArray();

        for (var index = 0; index < matches.Length; index++)
        {
            var match = matches[index];
            var memberName = match.Groups["name"].Value;
            if (memberName is "NativeSmokeRuntimeTests" or "HarnessParameterBindingTests"
                or "NativeSmokeHarnessIncludeTests")
                continue;
            var end = index + 1 < matches.Length ? matches[index + 1].Index : source.Length;
            members.Add((memberName, source.Substring(match.Index, end - match.Index)));
        }

        return members;
    }
}

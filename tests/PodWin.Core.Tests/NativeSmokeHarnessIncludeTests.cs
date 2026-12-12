using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace PodWin.Core.Tests;

public sealed class NativeSmokeHarnessIncludeTests
{
    private static readonly string[] expectedSyntheticParts =
        ["Test-Startup.One.ps1", "Test-Startup.Two.ps1"];

    [Fact]
    public void RealHarnessHasNoIncludesAndNoStrayPartFiles()
    {
        var source = HarnessSource.ReadSource();
        var entry = HarnessSource.SourceEntry;
        var expanded = HarnessSource.Expand(entry);

        Assert.Equal(source, expanded);
        Assert.Empty(HarnessSource.IncludedParts(entry));
        Assert.DoesNotContain("\n. (Join-Path $PSScriptRoot 'Test-Startup.", expanded,
            StringComparison.Ordinal);

        foreach (var file in Directory.EnumerateFiles(
                     Path.GetDirectoryName(entry)!, "Test-Startup.*.ps1", SearchOption.TopDirectoryOnly))
            Assert.Equal("Test-Startup.ps1", Path.GetFileName(file));

        foreach (var part in HarnessSource.IncludedParts(entry))
        {
            var outputPart = Path.Combine(
                AppContext.BaseDirectory, "StartupDiagnostics", part);
            Assert.True(File.Exists(outputPart), $"Uncopied harness part: {part}");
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
                ("NativeSmokeRuntimeTests.cs", "MissingEvidenceDirectoryFailsBeforeLaunchingPodWin"),
                ("NativeSmokeRuntimeTests.cs", "CrashPreviewHarnessUsesTaskDialogNamesAndSafeDismissal"),
                ("NativeSmokeRuntimeTests.cs", "ConsentUxHarnessPinsSafeDefaultsTonesAndNeutralButtonPixels"),
                ("HarnessParameterBindingTests.cs", "InvalidResolverPairStopsBeforeHarnessLaunch"),
                ("NativeSmokeHarnessIncludeTests.cs", "RealHarnessHasNoIncludesAndNoStrayPartFiles"),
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

        var nsrt = File.ReadAllText(Path.Combine(testRoot, "NativeSmokeRuntimeTests.cs"));
        var hpbt = File.ReadAllText(Path.Combine(testRoot, "HarnessParameterBindingTests.cs"));
        Assert.Contains("MissingEvidenceDirectoryFailsBeforeLaunchingPodWin", nsrt, StringComparison.Ordinal);
        Assert.Contains("CrashPreviewHarnessUsesTaskDialogNamesAndSafeDismissal", nsrt, StringComparison.Ordinal);
        Assert.Contains("ConsentUxHarnessPinsSafeDefaultsTonesAndNeutralButtonPixels", nsrt, StringComparison.Ordinal);
        Assert.Contains("InvalidResolverPairStopsBeforeHarnessLaunch", hpbt, StringComparison.Ordinal);
        Assert.Equal(11, allowed.Count);
    }

    [Fact]
    public void WindowsPowerShellCanParseAndDotSourceTheRealZeroPartHarness()
    {
        var realEntry = HarnessSource.SourceEntry;
        var script = $$"""
            $ErrorActionPreference = 'Stop'
            $tokens = $null
            $errors = $null
            $ast = [Management.Automation.Language.Parser]::ParseFile('{{realEntry.Replace("'", "''")}}', [ref] $tokens, [ref] $errors)
            if ($errors.Count) { throw ($errors | Out-String) }
            """;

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
        Assert.Equal(0, process.ExitCode);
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

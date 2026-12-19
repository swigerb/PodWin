using System.Text.Json;
using System.Text.RegularExpressions;

namespace PodWin.Core.Tests;

public sealed partial class NativeSmokeRuntimeTests
{
    public static TheoryData<string, string, string, bool> FailureRecordRedactionResidualRows =>
        new()
        {
            { @"C:\Users\alice", @"C:\Users\alice smith\x", @"<USERPROFILE>\x", true },
            { @"C:\Users\alice", @"\\fileserver\home\Users\brian\x", @"<UNC>\<redacted>\x", true },
            { @"C:\Users\alice", @"\\?\UNC\branch\share\Users\dana\x", @"<UNC>\<redacted>\x", true },
            { @"D:\Profiles\alice", @"D:\Profiles\carol\AppData\x.log", @"<PROFILE_ROOT>\<redacted>\AppData\x.log", true },
            { @"D:\Profiles\alice", "D:\\Profiles\\carol\r\nnext", "<PROFILE_ROOT>\\<redacted>\r\nnext", true },
            { @"D:\Profiles\alice", "'D:\\Profiles\\carol'.\r\nAt line 3", "'<PROFILE_ROOT>\\<redacted>\r\nAt line 3", true },
            { @"D:\Profiles\alice", @"D:\Profiles\carol", @"<PROFILE_ROOT>\<redacted>", true },
            { @"D:\Profiles\alice", @"D:\Profiles\alice.CORP\x", @"<USERPROFILE>\x", true },
            { @"D:\Profiles\alice", @"PATH=D:\Profiles\carol;D:\tools", @"PATH=<PROFILE_ROOT>\<redacted>;D:\tools", true },
            { @"D:\Profiles\alice", @"PATH=D:\Profiles\carol;D:\Profiles\dave", @"PATH=<PROFILE_ROOT>\<redacted>;<PROFILE_ROOT>\<redacted>", true },
            { @"D:\Profiles\alice", @"list D:\Profiles\carol, D:\Profiles\dave, end", @"list <PROFILE_ROOT>\<redacted>, <PROFILE_ROOT>\<redacted>", true },
            { @"D:\Profiles\alice", "'D:\\Profiles\\carol' because it does not exist.", "'<PROFILE_ROOT>\\<redacted>", true },
            { @"D:\Profiles\alice", @"D:\Profiles\aliceb\x.log", @"<PROFILE_ROOT>\<redacted>\x.log", true },
            { @"D:\Profiles\alice", @"D:/Profiles/aliceb/x.log", @"<PROFILE_ROOT>\<redacted>\x.log", true },
            { @"E:\Data\Users\alice", @"E:\Data\Users\bob\x", @"<PROFILE_ROOT>\<redacted>\x", true },
            { @"D:\alice", @"D:\alice\x; D:\tools\build\x.log", @"<USERPROFILE>\x; D:\tools\build\x.log", false },
            { @"C:\Users\alice", @"\\.\UNC\fileserver\share\Users\bob\x", @"<UNC>\<redacted>\x", true },
            { @"C:\Users\alice", @"//./UNC/fileserver/share/Users/bob/x", @"<UNC>\<redacted>\x", true },
            { @"C:\Users\alice", @"\\.\C:\Users\bob\x", @"\\.\<USERS>\<redacted>\x", true },
            { @"C:\Users\alice", @"//./C:/Users/bob/x", @"//./<USERS>\<redacted>\x", true },
            { @"C:\Users\alice", @"PATH=C:\Users\bob;C:\Users\dave", @"PATH=<USERS>\<redacted>;<USERS>\<redacted>", true },
            { @"C:\Users\alice", @"denied: C:\Users\bob, C:\Users\dave", @"denied: <USERS>\<redacted>, <USERS>\<redacted>", true },
            { @"C:\Users\alice", "denied: C:\\Users\\bob because access was denied.", "denied: <USERS>\\<redacted>", true },
            { @"C:\Users\alice", "prefix C:\\Users\\dana\r\nsuffix", "prefix <USERS>\\<redacted>\r\nsuffix", true },
            { @"C:\Users\alice", @"C:\Program Files\PodWin\logs\x.log", @"C:\Program Files\PodWin\logs\x.log", false },
            { @"C:\Users\alice", @"C:\Users", @"C:\Users", false },
            { @"D:\Profiles\alice", @"D:\ProfilesBackup\carol\x", @"D:\ProfilesBackup\carol\x", false },
            { @"D:\Profiles\alice", @"D:/ProfilesBackup/aliceb/x", @"D:/ProfilesBackup/aliceb/x", false },
            { @"C:\Users\alice", @"\\.\UNC\fileserver\share\Documents\bob\x", @"\\.\UNC\fileserver\share\Documents\bob\x", false },
        };

    public static TheoryData<string, string, string, string> FailureRecordRedactionSpacedLeafRows =>
        new()
        {
            { @"C:\Users\alice", @"C:\Users\John Smith", @"<USERS>\<redacted>", "Smith" },
            { @"C:\Users\alice", @"Access denied: C:\Users\John Smith now", @"Access denied: <USERS>\<redacted>", "Smith" },
            { @"C:\Users\alice", @"Cannot find 'C:\Users\John Smith' because it does not exist.", @"Cannot find '<USERS>\<redacted>", "Smith" },
            { @"C:\Users\alice", "Cannot find \"C:\\Users\\John Smith\" because it does not exist.", "Cannot find \"<USERS>\\<redacted>", "Smith" },
            { @"D:\Profiles\alice", @"open D:\Profiles\Mary Ann Lee failed", @"open <PROFILE_ROOT>\<redacted>", "Ann Lee" },
            { @"C:\Users\alice", @"\\srv\share\Users\John Smith", @"<UNC>\<redacted>", "Smith" },
            { @"C:\Users\alice", @"\\srv\share\Users\John Smith\AppData\Local\file.txt", @"<UNC>\<redacted>\AppData\Local\file.txt", "John Smith" },
            { @"C:\Users\alice", @"\\srv\share\Users\John Smith <text> C:\Users\bob\x", @"<UNC>\<redacted> <USERS>\<redacted>\x", "John Smith" },
            { @"C:\Users\alice", @"\\srv\share\Users\John Smith, C:\Users\bob\x", @"<UNC>\<redacted>, <USERS>\<redacted>\x", "John Smith" },
            { @"C:\Users\alice", @"C:\Users\Smith, John", @"<USERS>\<redacted>", "John" },
            { @"C:\Users\alice", @"C:\Users\D' Souza Ray now", @"<USERS>\<redacted>", "D' Souza Ray" },
            { @"C:\Users\alice", @"C:\Users\Ann 'Bo' Lee now", @"<USERS>\<redacted>", "Ann 'Bo' Lee" },
            { @"C:\Users\alice", @"C:\Users\John Because Smith x", @"<USERS>\<redacted>", "John Because Smith" },
            { @"C:\Users\alice", @"HOME=C:\Users\John Smith, TEMP=C:\Users\John Smith\AppData\Local\Temp", @"HOME=<USERS>\<redacted><USERS>\<redacted>\AppData\Local\Temp", "John Smith" },
            { @"C:\Users\alice", @"C:\Users\bob <text> C:\Users\bob\x", @"<USERS>\<redacted> <USERS>\<redacted>\x", "bob" },
            { @"C:\Users\alice", @"copy C:\Users\bob->D:\backup failed", @"copy <USERS>\<redacted>D:\backup failed", "bob" },
            { @"C:\Users\alice", @"copy C:\Users\Ann Lee->D:\backup failed", @"copy <USERS>\<redacted>D:\backup failed", "Ann Lee" },
            { @"C:\Users\alice", @"C:\Users\Ann Lee(C:\x)", @"<USERS>\<redacted>C:\x)", "Ann Lee" },
            { @"C:\Users\alice", @"\\srv\share\Users\Ann Lee->C:\x", @"<UNC>\<redacted>C:\x", "Ann Lee" },
            { @"C:\Users\alice", "'C:\\Users\\O'Neil Ryan' was locked", "'<USERS>\\<redacted>", "Neil" },
            { @"C:\Users\alice", "'C:\\Users\\O'Neil Ryan' was locked", "'<USERS>\\<redacted>", "Ryan" },
        };

    [Theory]
    [MemberData(nameof(FailureRecordRedactionSpacedLeafRows))]
    public async Task LocalFailureRecordRedactsTheWholeSpacedProfileLeaf(
        string userProfile, string message, string expected, string forbiddenFragment)
    {
        var raw = await RunFailureRecordWriterAsync($$"""
            $env:USERPROFILE = '{{userProfile.Replace("'", "''")}}'
            $failure = New-SyntheticFailure '{{message.Replace("'", "''")}}'
            """);

        var actual = FirstRecordedMessage(raw);
        Assert.Equal(expected, actual);
        Assert.DoesNotContain(forbiddenFragment, actual, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [MemberData(nameof(FailureRecordRedactionResidualRows))]
    public async Task LocalFailureRecordRedactsResidualPathShapesWithoutOverRedacting(
        string userProfile, string message, string expected, bool shouldRedact)
    {
        var raw = await RunFailureRecordWriterAsync($$"""
            $env:USERPROFILE = '{{userProfile.Replace("'", "''")}}'
            $failure = New-SyntheticFailure '{{message.Replace("'", "''")}}'
            """);

        var actual = FirstRecordedMessage(raw);
        Assert.Equal(expected, actual);
        if (shouldRedact)
        {
            var identity = Regex.Match(message, @"(?:Users|Profiles)[\\/]+([^\\/\\\r\n]+)", RegexOptions.IgnoreCase)
                .Groups[1].Value;
            Assert.DoesNotContain(identity, raw, StringComparison.OrdinalIgnoreCase);
        }
    }

    public static TheoryData<string, string, string, string> FailureRecordRedactionEnvironmentCollisionRows =>
        new()
        {
            { @"USERPROFILE=C:\Users\john", @"Cannot find path 'C:\Users\john smith' because it does not exist.", @"Cannot find path '<USERPROFILE>", @"smith" },
            { @"USERPROFILE=C:\Users\alice", @"C:\Users\alice;Smith\x", @"<USERPROFILE>\x", @"Smith" },
            { @"USERPROFILE=C:\Users\alice", @"C:\Users\alice'Smith'", @"<USERPROFILE>", @"Smith" },
            { @"USERPROFILE=C:\Users\alice", @"C:\Users\alice)Smith", @"<USERPROFILE>", @"Smith" },
            { @"USERPROFILE=D:\Profiles\alice", @"D:\Profiles\alice Smith", @"<USERPROFILE>", @"Smith" },
            { @"USERPROFILE=D:\CORP\alice;USERDOMAIN=CORP", @"Cannot open 'D:\CORP\Bob Ray\x.log'", @"Cannot open '<PROFILE_ROOT>\<redacted>\x.log'", @"Bob" },
            { @"USERPROFILE=C:\Users\alice;USERNAME=Users", @"\\srv\share\Users\Bob Ray\x", @"<UNC>\<redacted>\x", @"Bob" },
            { @"USERPROFILE=D:\jdoe;USERNAME=jsmith", @"Cannot find path 'D:\jdoe' because it does not exist.", @"Cannot find path '<USERPROFILE>", @"because" },
            { @"USERPROFILE=D:\jdoe;USERNAME=jsmith", @"Access denied: D:\jdoe failed", @"Access denied: <USERPROFILE>", @"jdoe" },
            { @"USERPROFILE=D:\John Smith;USERNAME=jsmith", @"Cannot find 'D:\John Smith' because", @"Cannot find '<USERPROFILE>", @"John" },
            { @"USERPROFILE=D:\jdoe;LOCALAPPDATA=D:\jdoe\AppData\Local", @"D:\jdoe\AppData\Local;Smith", @"<LOCALAPPDATA>", @"Smith" },
            { @"USERPROFILE=C:\Users\alice", "x \uE0029\uE003 y \uE00299999999999\uE003 " + @"C:\Users\Joe" + "\uE002Tail", @"x ?9? y ?99999999999? <USERS>\<redacted>", "Tail" },
        };

    [Theory]
    [MemberData(nameof(FailureRecordRedactionEnvironmentCollisionRows))]
    public async Task LocalFailureRecordKeepsAnotherUsersNameOutOfEnvironmentVariableMatches(
        string variables, string message, string expected, string forbiddenFragment)
    {
        var assignments = string.Join(
            "\n",
            variables.Split(';').Select(pair =>
            {
                var parts = pair.Split('=', 2);
                return $"$env:{parts[0]} = '{parts[1]}'";
            }));
        var raw = await RunFailureRecordWriterAsync($$"""
            {{assignments}}
            $failure = New-SyntheticFailure '{{message.Replace("'", "''")}}'
            """);

        var actual = FirstRecordedMessage(raw);
        Assert.Equal(expected, actual);
        Assert.DoesNotContain(forbiddenFragment, actual, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task LocalFailureRecordDropsANameCutByTheInputBound()
    {
        var raw = await RunFailureRecordWriterAsync("""
            $env:USERPROFILE = 'C:\Users\alice'
            $env:USERNAME = 'johnsmith'
            $head = 'C:\Users\Bob ' + ('x' * 9000) + "`n"
            $failure = New-SyntheticFailure ($head + ('y' * (16384 - 6 - $head.Length)) + 'johnsmith tail')
            """);

        var message = FirstRecordedMessage(raw);
        Assert.DoesNotContain("john", message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Bob", message, StringComparison.Ordinal);
        Assert.EndsWith("y", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LocalFailureRecordLeafNeverSwallowsAnEarlierValuePlaceholder()
    {
        var raw = await RunFailureRecordWriterAsync("""
            $env:USERPROFILE = 'Q:\Home\Zed'
            $failure = New-SyntheticFailure 'C:\Users\Bob Q:\Home\Zed\k'
            """);

        Assert.Equal(@"<USERS>\<redacted> <USERPROFILE>\k", FirstRecordedMessage(raw));
    }

    [Fact]
    public async Task LocalFailureRecordMatchesProfilePathsCaseInsensitively()
    {
        var raw = await RunFailureRecordWriterAsync("""
            $env:USERPROFILE = 'C:\Users\Alice'
            $failure = New-SyntheticFailure 'c:\USERS\alice\x; C:\users\BOB\y'
            """);

        Assert.Equal(@"<USERPROFILE>\x; <USERS>\<redacted>\y", FirstRecordedMessage(raw));
    }

    [Fact]
    public async Task LocalFailureRecordBoundsAHugeWhitespaceRunBeforeRedacting()
    {
        var started = System.Diagnostics.Stopwatch.StartNew();
        var raw = await RunFailureRecordWriterAsync("""
            $env:USERPROFILE = 'C:\Users\alice'
            $failure = New-SyntheticFailure ('C:\Users\Bob' + (' ' * 400000) + 'z')
            """);

        Assert.DoesNotContain("Bob", raw, StringComparison.Ordinal);
        Assert.True(started.Elapsed < TimeSpan.FromSeconds(30), started.Elapsed.ToString());
    }

    // Differential corpus: every row must redact the profile names it contains, whatever the quoting, separators or root.
    private const string redactionCorpusGenerator = """"
        function New-RedactionCorpus([int] $Stride = 1) {
            # Distinctive names: no three-character window of any name occurs in a template word.
            $names = @(
                "Qv'Zorn Wyk", 'Zoé Qvistx', 'Üwe Xqznk', '山田 太郎', ' Wqx Yzv ', 'Kzq$Vwx', 'Wqz&Vxy', 'Xqz(Vyw)',
                'Kqz;Vwx', 'Qzx,Wvy', 'Zqk-Wvx', 'Vqz.Xwk', "Jq'Zw'Kx", 'Wqk"Zvx', 'JQZVXW~1')
            $roots = @(
                @{ Profile = 'C:\Users\alice'; Root = 'C:\Users'; Sep = '\' }
                @{ Profile = 'C:\Users\alice'; Root = 'C:/Users'; Sep = '/' }
                @{ Profile = 'C:\Users\alice'; Root = 'c:\users'; Sep = '\' }
                @{ Profile = 'C:\Users\alice'; Root = 'C:\Users'; Sep = '/' }
                @{ Profile = 'D:\Profiles\alice'; Root = 'D:\Profiles'; Sep = '\' }
                @{ Profile = 'D:\Profiles\alice'; Root = 'D:/Profiles'; Sep = '/' }
                @{ Profile = 'E:\Data\Users\alice'; Root = 'E:\Data\Users'; Sep = '\' }
                @{ Profile = 'C:\Users\alice'; Root = '\\srv\share\Users'; Sep = '\' }
                @{ Profile = 'C:\Users\alice'; Root = '//srv/share/Users'; Sep = '/' }
                @{ Profile = 'C:\Users\alice'; Root = '\\?\C:\Users'; Sep = '\' }
                @{ Profile = 'C:\Users\alice'; Root = '\\?\UNC\srv\share\Users'; Sep = '\' }
                @{ Profile = 'C:\Users\alice'; Root = '\\srv\c$\Users'; Sep = '\' }
                @{ Profile = 'C:\Users\alice'; Root = 'C:\\Users'; Sep = '\\' })
            $quotes = @(@('', ''), @("'", "'"), @('"', '"'), @("'", '"'), @('"', "'"), @('"''', '''"'))
            $prefixes = @('', 'copy ', 'Cannot find ', '   at Run() in ', 'PATH=')
            $tails = @('', '\AppData\Local\Temp', ' not found', ' because access was denied.', '\x.log:line 5', '->D:\backup failed', '(C:\x)', '|D:\x', ', end', '; next')
            $second = "Ztq'Vk Wnx"
            $joins = @('', '; ', ', ', ' ')
            $index = 0
            foreach ($name in $names) {
                foreach ($r in $roots) {
                    foreach ($q in $quotes) {
                        foreach ($prefix in $prefixes) {
                            foreach ($tail in $tails) {
                                foreach ($join in $joins) {
                                    $index++
                                    if ($index % $Stride -ne 0) { continue }
                                    $sep = $r.Sep
                                    $path = $r.Root + $sep + $name
                                    $one = $prefix + $q[0] + $path + $tail.Replace('\', $sep) + $q[1]
                                    if ($join.Length -gt 0) {
                                        $one += $join + $r.Root + $sep + $second + $sep + 'y.txt'
                                    }
                                    [pscustomobject]@{ Profile = $r.Profile; Message = $one; Fragments = @($name.Trim()) + $(if ($join.Length -gt 0) { @($second) } else { @() }) }
                                }
                            }
                        }
                    }
                }
            }
            foreach ($name in $names) {
                foreach ($offset in -30, -3, 0, 3, 30) {
                    $path = 'C:\Users\' + $name + '\AppData'
                    $padLength = 8192 - $path.Length + $offset
                    if ($padLength -lt 0) { continue }
                    [pscustomobject]@{ Profile = 'C:\Users\alice'; Message = ('m' * $padLength) + $path; Fragments = @($name.Trim()) }
                    [pscustomobject]@{ Profile = 'C:\Users\alice'; Message = ('m' * ($padLength - 1)) + " '" + $path + "' done"; Fragments = @($name.Trim()) }
                }
            }
        }
        """";

    [Fact]
    public async Task LocalFailureRecordLeaksNoProfileNameFragmentAcrossTheDifferentialCorpus()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"podwin-293-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var recordPath = Path.Combine(directory, "record.json");
        var resultPath = Path.Combine(directory, "results.jsonl");
        try
        {
            var run = await RunExtractedHarnessFunctionsAsync(["Write-LocalFailureRecord"], redactionCorpusGenerator + $$"""

                foreach ($n in 'USERPROFILE', 'LOCALAPPDATA', 'APPDATA', 'TEMP', 'USERNAME', 'COMPUTERNAME',
                    'USERDOMAIN', 'USERDNSDOMAIN', 'LOGONSERVER') { [Environment]::SetEnvironmentVariable($n, $null) }
                $phase = 'synthetic phase'
                $resolvedScenario = 'Startup'
                $process = $null
                $FailureRecordPath = '{{recordPath}}'
                $lines = New-Object System.Collections.Generic.List[string]
                foreach ($row in (New-RedactionCorpus -Stride 397)) {
                    $env:USERPROFILE = $row.Profile
                    if (Test-Path -LiteralPath $FailureRecordPath) { Remove-Item -LiteralPath $FailureRecordPath }
                    try { throw [System.InvalidOperationException]::new($row.Message) } catch { $failure = $_ }
                    Write-LocalFailureRecord $failure 2>$null | Out-Null
                    $message = (Get-Content -LiteralPath $FailureRecordPath -Raw -Encoding UTF8 | ConvertFrom-Json).Exceptions[0].Message
                    $lines.Add((ConvertTo-Json -Compress -InputObject ([ordered]@{ In = $row.Message; Out = $message; Fr = @($row.Fragments) })))
                }
                [IO.File]::WriteAllLines('{{resultPath}}', $lines, [Text.UTF8Encoding]::new($false))
                """, completionBound: TimeSpan.FromMinutes(8));
            Assert.True(run.ExitCode == 0, $"{run.Output}\n{run.Error}");

            var rows = (await File.ReadAllLinesAsync(resultPath)).Select(line => JsonElement.Parse(line)).ToArray();
            Assert.True(rows.Length >= 500, $"The corpus produced only {rows.Length} rows.");
            var failures = new List<string>();
            foreach (var row in rows)
            {
                var input = row.GetProperty("In").GetString()!;
                var output = row.GetProperty("Out").GetString()!;
                foreach (var fragment in row.GetProperty("Fr").EnumerateArray().Select(item => item.GetString()!))
                {
                    for (var start = 0; start + 3 <= fragment.Length; start++)
                    {
                        var window = fragment.Substring(start, 3);
                        if (output.Contains(window, StringComparison.OrdinalIgnoreCase))
                        {
                            failures.Add($"{window} survived: {input} => {output}");
                            break;
                        }
                    }
                }

                // A row that was truncated may legitimately cut the path; every other row must show a redaction token.
                if (output.Length < 8192 && !Regex.IsMatch(output, "<(USERS|UNC|PROFILE_ROOT|USERPROFILE)>"))
                    failures.Add($"No redaction token: {input} => {output}");
            }

            Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures.Take(10)));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}

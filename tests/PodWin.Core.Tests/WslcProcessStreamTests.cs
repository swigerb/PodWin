using System.Diagnostics;
using System.Globalization;
using System.Text;
using PodWin.Core;

namespace PodWin.Core.Tests;

public sealed class WslcProcessStreamTests
{
    private static readonly TimeSpan startupBound = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan completionBound = TimeSpan.FromSeconds(10);
    private static readonly RuntimeSession session = new(7, "synthetic-session");
    private static readonly string powerShell = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.System),
        "WindowsPowerShell", "v1.0", "powershell.exe");
    private const string inheritedProcessLauncher = """
        using System;
        using System.ComponentModel;
        using System.Runtime.InteropServices;
        using System.Text;
        public static class PodWinInheritedProcessLauncher
        {
            [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
            private struct StartupInfo
            {
                public int cb;
                public string lpReserved, lpDesktop, lpTitle;
                public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
                public short wShowWindow, cbReserved2;
                public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
            }
            [StructLayout(LayoutKind.Sequential)]
            private struct ProcessInformation
            {
                public IntPtr hProcess, hThread;
                public int dwProcessId, dwThreadId;
            }
            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            private static extern bool CreateProcess(
                string application, StringBuilder commandLine, IntPtr processAttributes, IntPtr threadAttributes,
                bool inheritHandles, uint creationFlags, IntPtr environment, string currentDirectory,
                ref StartupInfo startupInfo, out ProcessInformation processInformation);
            [DllImport("kernel32.dll", SetLastError = true)]
            private static extern bool GetProcessTimes(
                IntPtr process, out long creationTime, out long exitTime, out long kernelTime, out long userTime);
            [DllImport("kernel32.dll")] private static extern IntPtr GetStdHandle(int standardHandle);
            [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
            [DllImport("kernel32.dll", SetLastError = true)]
            private static extern bool DuplicateHandle(
                IntPtr sourceProcess, IntPtr sourceHandle, IntPtr targetProcess, out IntPtr targetHandle,
                uint desiredAccess, bool inheritHandle, uint options);
            [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);

            public static string Start(string application, string commandLine)
            {
                var currentProcess = GetCurrentProcess();
                IntPtr output;
                IntPtr error;
                if (!DuplicateHandle(currentProcess, GetStdHandle(-11), currentProcess, out output, 0, true, 2) ||
                    !DuplicateHandle(currentProcess, GetStdHandle(-12), currentProcess, out error, 0, true, 2))
                    throw new Win32Exception(Marshal.GetLastWin32Error());

                try
                {
                    var startupInfo = new StartupInfo
                    {
                        cb = Marshal.SizeOf(typeof(StartupInfo)),
                        dwFlags = 0x100,
                        hStdInput = GetStdHandle(-10),
                        hStdOutput = output,
                        hStdError = error
                    };
                    ProcessInformation processInformation;
                    if (!CreateProcess(
                        application, new StringBuilder(commandLine), IntPtr.Zero, IntPtr.Zero, true, 0x08000000,
                        IntPtr.Zero, null, ref startupInfo, out processInformation))
                        throw new Win32Exception(Marshal.GetLastWin32Error());
                    CloseHandle(processInformation.hThread);
                    try
                    {
                        long creationTime;
                        long exitTime;
                        long kernelTime;
                        long userTime;
                        if (!GetProcessTimes(
                            processInformation.hProcess,
                            out creationTime,
                            out exitTime,
                            out kernelTime,
                            out userTime))
                            throw new Win32Exception(Marshal.GetLastWin32Error());
                        return processInformation.dwProcessId + ":" +
                            DateTime.FromFileTimeUtc(creationTime).Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    }
                    finally
                    {
                        CloseHandle(processInformation.hProcess);
                    }
                }
                finally
                {
                    CloseHandle(output);
                    CloseHandle(error);
                }
            }
        }
        """;

    [Fact]
    public async Task ReadsOrderedUntrustedLinesAndReportsMalformedRecordsWithoutTheirContent()
    {
        var items = await ReadAll(
            "[Console]::WriteLine('{\"sequence\":1}'); [Console]::WriteLine('sensitive-invalid-row'); [Console]::WriteLine('{\"sequence\":2}')");

        Assert.Equal([1L, 2L, 3L], items.Select(item => item.LineNumber));
        Assert.Equal("{\"sequence\":1}", items[0].Value!.Text.TrimEnd('\r'));
        Assert.Equal(WslcJsonLineDiagnosticKind.MalformedRecord, items[1].Diagnostic!.Kind);
        Assert.Null(items[1].Value);
        Assert.Equal("{\"sequence\":2}", items[2].Value!.Text.TrimEnd('\r'));
        Assert.DoesNotContain("sensitive-invalid-row", items[1].ToString());
    }

    [Fact]
    public async Task DrainsLargeStandardErrorAndFailsOnlyAfterBoundedCaptureLimit()
    {
        const string script = """
            [Console]::Error.Write('stderr-secret')
            $bytes = New-Object byte[] 1048576
            [Console]::OpenStandardError().Write($bytes, 0, $bytes.Length)
            [Console]::WriteLine('{"sequence":1}')
            """;

        var error = await Assert.ThrowsAsync<WslcProcessStreamException>(() =>
            ReadAll(script, maxStandardErrorBytes: 128 * 1024).WaitAsync(TimeSpan.FromSeconds(10)));

        Assert.DoesNotContain("stderr-secret", error.ToString());
    }

    [Fact]
    public async Task AcceptsStandardErrorExactlyAtTheByteLimit()
    {
        const string script = """
            [Console]::OpenStandardError().Write([byte[]](97, 98, 99), 0, 3)
            [Console]::WriteLine('{"sequence":1}')
            """;

        var items = await ReadAll(script, maxStandardErrorBytes: 3);

        Assert.Single(items);
        Assert.Equal("{\"sequence\":1}", items[0].Value!.Text.TrimEnd('\r'));
    }

    [Theory]
    [InlineData("", "exit 7")]
    [InlineData("[Console]::Write('{\"sequence\":');", "exit 7")]
    public async Task NonzeroExitNeverBecomesSuccessfulEmptyOrPartialOutput(string output, string exit)
    {
        var error = await Assert.ThrowsAsync<WslcJsonLineStreamException>(() =>
            ReadAll($"{output} {exit}"));

        Assert.Equal(WslcJsonLineStreamFailureKind.ProcessFailed, error.Kind);
        Assert.DoesNotContain("sensitive", error.ToString());
    }

    // WSLc refuses a call once the organization turned off containers, and it says so only on standard error. The stream keeps
    // that one code name and nothing else of what the process printed, so the resource usage can tell the person why.
    [Theory]
    [InlineData("[Console]::Error.WriteLine('Error code: WSLC_E_CONTAINER_DISABLED'); exit 1", true)]
    [InlineData("[Console]::Error.Write('Error code: WSLC_E_CONTAINER_DISABLED'); exit 1", true)]
    [InlineData("[Console]::Error.WriteLine('Error code: WSLC_E_CONTAINER_DISABLED_LATER'); exit 1", false)]
    [InlineData("[Console]::Error.WriteLine('Error code: WSLC_E_OTHER'); exit 1", false)]
    [InlineData("exit 1", false)]
    public async Task AFailedStreamNamesTheRefusalOfTurnedOffContainersAndKeepsNoOtherText(string script, bool refused)
    {
        var error = await Assert.ThrowsAsync<WslcJsonLineStreamException>(() =>
            ReadAll("[Console]::Error.WriteLine('secret-private-text'); " + script));

        Assert.Equal(WslcJsonLineStreamFailureKind.ProcessFailed, error.Kind);
        Assert.Equal(1, error.ExitCode);
        Assert.Equal(
            refused ? WslcSdkFailure.ContainersBlockedByPolicy : WslcSdkFailure.None, WslcSdkFailures.Classify(error));
        Assert.DoesNotContain("secret-private-text", error.ToString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExactConsentAndReadyGateAreRequiredBeforeStartingProcess(bool consent)
    {
        var markerPath = Path.Combine(Path.GetTempPath(), $"PodWin-stream-{Guid.NewGuid():N}.marker");
        var scriptPath = WriteScript($"[IO.File]::WriteAllText('{markerPath}', 'started')");
        try
        {
            var gate = new FakeRuntimePrerequisites
            {
                Report = new([new RuntimePrerequisiteIssue(PrerequisiteFailure.PlatformMissing)])
            };
            var stream = WslcProcessStreamReader.ReadAsync(
                powerShell, session, consent ? session : null, gate, RuntimeOperation.JsonEvents, ["events"], Parse,
                Prefix(scriptPath));

            if (consent)
            {
                await Assert.ThrowsAsync<RuntimePrerequisiteException>(() => ReadAll(stream));
                Assert.Equal([RuntimeOperation.JsonEvents], gate.Calls);
            }
            else
            {
                var error = await Assert.ThrowsAsync<InvalidOperationException>(() => ReadAll(stream));
                Assert.Equal("Explicit consent for this exact session is required.", error.Message);
                Assert.Empty(gate.Calls);
            }
            Assert.False(File.Exists(markerPath));
        }
        finally
        {
            File.Delete(scriptPath);
            File.Delete(markerPath);
        }
    }

    [Theory]
    [InlineData("invalid-session-id", "missing-consent")]
    [InlineData("invalid-session-id", "different-session-consent")]
    [InlineData("blank-session-name", "missing-consent")]
    [InlineData("blank-session-name", "different-session-consent")]
    [InlineData("leading-dash-session-name", "missing-consent")]
    [InlineData("leading-dash-session-name", "different-session-consent")]
    [InlineData("default-session-name", "missing-consent")]
    [InlineData("default-session-name", "different-session-consent")]
    [InlineData("unsupported-operation", "missing-consent")]
    [InlineData("unsupported-operation", "different-session-consent")]
    [InlineData("bad-command-arguments", "missing-consent")]
    [InlineData("bad-command-arguments", "different-session-consent")]
    public async Task UnconsentedInvalidRequestsAreRefusedBeforeValidation(string invalidKind, string consentKind)
    {
        var markerPath = Path.Combine(Path.GetTempPath(), $"PodWin-stream-{Guid.NewGuid():N}.marker");
        var scriptPath = WriteScript($"[IO.File]::WriteAllText('{markerPath}', 'started')");
        try
        {
            var request = InvalidRequest(invalidKind);
            var confirmedSession = consentKind == "different-session-consent"
                ? new RuntimeSession(session.Id + 1, "other-valid-session")
                : null;
            var gate = new FakeRuntimePrerequisites();
            var stream = WslcProcessStreamReader.ReadAsync(
                powerShell, request.Session, confirmedSession, gate, request.Operation, request.Arguments, Parse, Prefix(scriptPath));

            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => ReadAll(stream));

            Assert.Equal("Explicit consent for this exact session is required.", error.Message);
            Assert.Empty(gate.Calls);
            Assert.False(File.Exists(markerPath));
        }
        finally
        {
            File.Delete(scriptPath);
            File.Delete(markerPath);
        }
    }

    [Theory]
    [InlineData("missing-consent")]
    [InlineData("same-name-different-id")]
    [InlineData("same-id-different-name")]
    public async Task ValidRequestsRequireConsentForTheExactSession(string consentKind)
    {
        var markerPath = Path.Combine(Path.GetTempPath(), $"PodWin-stream-{Guid.NewGuid():N}.marker");
        var scriptPath = WriteScript($"[IO.File]::WriteAllText('{markerPath}', 'started')");
        try
        {
            var confirmedSession = consentKind switch
            {
                "missing-consent" => null,
                "same-name-different-id" => new RuntimeSession(session.Id + 1, session.Name),
                "same-id-different-name" => new RuntimeSession(session.Id, "other-valid-session"),
                _ => throw new ArgumentOutOfRangeException(nameof(consentKind))
            };
            var gate = new FakeRuntimePrerequisites();
            var stream = WslcProcessStreamReader.ReadAsync(
                powerShell, session, confirmedSession, gate, RuntimeOperation.JsonEvents, ["events"], Parse, Prefix(scriptPath));

            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => ReadAll(stream));

            Assert.Equal("Explicit consent for this exact session is required.", error.Message);
            Assert.Empty(gate.Calls);
            Assert.False(File.Exists(markerPath));
        }
        finally
        {
            File.Delete(scriptPath);
            File.Delete(markerPath);
        }
    }

    [Theory]
    [InlineData("invalid-session-id")]
    [InlineData("blank-session-name")]
    [InlineData("leading-dash-session-name")]
    [InlineData("default-session-name")]
    [InlineData("unsupported-operation")]
    [InlineData("bad-command-arguments")]
    public async Task ConsentedInvalidRequestsKeepTheirValidationExceptions(string invalidKind)
    {
        var markerPath = Path.Combine(Path.GetTempPath(), $"PodWin-stream-{Guid.NewGuid():N}.marker");
        var scriptPath = WriteScript($"[IO.File]::WriteAllText('{markerPath}', 'started')");
        try
        {
            var request = InvalidRequest(invalidKind);
            var gate = new FakeRuntimePrerequisites();
            var stream = WslcProcessStreamReader.ReadAsync(
                powerShell, request.Session, request.Session, gate, request.Operation, request.Arguments, Parse, Prefix(scriptPath));

            var error = await Record.ExceptionAsync(() => ReadAll(stream));

            Assert.NotNull(error);
            Assert.Equal(
                invalidKind == "unsupported-operation" ? typeof(ArgumentOutOfRangeException) : typeof(ArgumentException),
                error.GetType());
            Assert.Equal(
                invalidKind switch
                {
                    "unsupported-operation" =>
                        "Only JSON stats and events streams are supported. (Parameter 'operation')",
                    "bad-command-arguments" =>
                        "Provide subcommand arguments without session or format options. (Parameter 'commandArguments')",
                    _ => "An exact existing nondefault WSLc session is required. (Parameter 'session')"
                },
                error.Message);
            Assert.Empty(gate.Calls);
            Assert.False(File.Exists(markerPath));
        }
        finally
        {
            File.Delete(scriptPath);
            File.Delete(markerPath);
        }
    }

    [Fact]
    public async Task StandardInputIsClosedAndCallerDirectoryAndEnvironmentAreInherited()
    {
        var path = WriteScript("""
            Add-Type -TypeDefinition @'
            using System;
            using System.Runtime.InteropServices;
            public static class PodWinInputHandle
            {
                [DllImport("kernel32.dll")] public static extern IntPtr GetStdHandle(int handle);
                [DllImport("kernel32.dll")] public static extern uint GetFileType(IntPtr handle);
            }
            '@
            $inputIsPipe = [PodWinInputHandle]::GetFileType([PodWinInputHandle]::GetStdHandle(-10)) -eq 3
            $inputEnded = [Console]::In.Read() -eq -1
            $directoryMatches = [Environment]::CurrentDirectory -eq '{directory}'
            $environmentInherited = $env:SystemRoot -eq [Environment]::GetFolderPath('Windows')
            [Console]::WriteLine((ConvertTo-Json -Compress @{
                inputEnded = $inputEnded
                inputIsPipe = $inputIsPipe
                directoryMatches = $directoryMatches
                environmentInherited = $environmentInherited
            }))
            """
            .Replace("{directory}", EscapePowerShellString(Environment.CurrentDirectory), StringComparison.Ordinal));
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            var stream = WslcProcessStreamReader.ReadAsync(
                powerShell, session, session, new FakeRuntimePrerequisites(), RuntimeOperation.JsonEvents,
                ["events"], Parse, Prefix(path), cancellationToken: cancellation.Token);
            var items = await ReadAll(stream);
            using var document = System.Text.Json.JsonDocument.Parse(items.Single().Value!.Text);

            Assert.True(document.RootElement.GetProperty("inputEnded").GetBoolean());
            Assert.True(document.RootElement.GetProperty("inputIsPipe").GetBoolean());
            Assert.True(document.RootElement.GetProperty("directoryMatches").GetBoolean());
            Assert.True(document.RootElement.GetProperty("environmentInherited").GetBoolean());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("null-session", "missing")]
    [InlineData("null-session", "different")]
    [InlineData("blank-executable", "missing")]
    [InlineData("blank-executable", "different")]
    [InlineData("blank-executable", "matching")]
    [InlineData("zero-stderr-limit", "missing")]
    [InlineData("zero-stderr-limit", "different")]
    [InlineData("zero-stderr-limit", "matching")]
    [InlineData("negative-stderr-limit", "missing")]
    [InlineData("negative-stderr-limit", "different")]
    [InlineData("negative-stderr-limit", "matching")]
    public async Task CallerConfigurationValidationRequiresExactConsent(string invalidKind, string consentKind)
    {
        var markerPath = Path.Combine(Path.GetTempPath(), $"PodWin-stream-{Guid.NewGuid():N}.marker");
        var scriptPath = WriteScript($"[IO.File]::WriteAllText('{markerPath}', 'started')");
        try
        {
            var requestedSession = invalidKind == "null-session" ? null : session;
            var confirmedSession = consentKind switch
            {
                "missing" => null,
                "different" => new RuntimeSession(session.Id + 1, "other-valid-session"),
                "matching" => session,
                _ => throw new ArgumentOutOfRangeException(nameof(consentKind))
            };
            var executable = invalidKind == "blank-executable" ? " " : powerShell;
            var limit = invalidKind switch
            {
                "zero-stderr-limit" => 0,
                "negative-stderr-limit" => -1,
                _ => 65_536
            };
            var gate = new FakeRuntimePrerequisites();
            var stream = WslcProcessStreamReader.ReadAsync(
                executable, requestedSession!, confirmedSession, gate, RuntimeOperation.JsonEvents,
                ["events"], Parse, Prefix(scriptPath), limit);

            if (consentKind == "matching")
            {
                if (invalidKind == "blank-executable")
                {
                    var error = await Assert.ThrowsAsync<ArgumentException>(() => ReadAll(stream));
                    Assert.Equal("executable", error.ParamName);
                    Assert.Equal("The value cannot be an empty string or composed entirely of whitespace. (Parameter 'executable')",
                        error.Message);
                }
                else
                {
                    var error = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => ReadAll(stream));
                    Assert.Equal("maxStandardErrorBytes", error.ParamName);
                    Assert.Equal(limit, error.ActualValue);
                    Assert.Equal(
                        $"maxStandardErrorBytes ('{limit}') must be greater than '0'. (Parameter 'maxStandardErrorBytes'){Environment.NewLine}Actual value was {limit}.",
                        error.Message);
                }
            }
            else
            {
                var error = await Assert.ThrowsAsync<InvalidOperationException>(() => ReadAll(stream));
                Assert.Equal("Explicit consent for this exact session is required.", error.Message);
            }
            Assert.Empty(gate.Calls);
            Assert.False(File.Exists(markerPath));
        }
        finally
        {
            File.Delete(scriptPath);
            File.Delete(markerPath);
        }
    }

    [Fact]
    public async Task PassesExactSessionAndCommandArgumentsBeforeJsonFormat()
    {
        var scriptPath = WriteScript(
            "[Console]::WriteLine((ConvertTo-Json -InputObject ([Environment]::GetCommandLineArgs()) -Compress))");
        var namedSession = new RuntimeSession(8, "session with \"quotes\" and spaces");
        try
        {
            var stream = WslcProcessStreamReader.ReadAsync(
                powerShell, namedSession, namedSession, new FakeRuntimePrerequisites(), RuntimeOperation.JsonEvents,
                ["events", "--since", "two words"], Parse, Prefix(scriptPath));
            var items = await ReadAll(stream);
            using var document = System.Text.Json.JsonDocument.Parse(items.Single().Value!.Text.TrimEnd('\r'));
            var arguments = document.RootElement.EnumerateArray().Select(value => value.GetString()!).ToArray();

            Assert.Equal(["-NoLogo", "-NoProfile", "-NonInteractive", "-File", scriptPath], arguments.Skip(1).Take(5));
            Assert.Equal(
                ["--session", namedSession.Name, "events", "--since", "two words", "--format", "json"],
                arguments.Skip(6));
        }
        finally
        {
            File.Delete(scriptPath);
        }
    }

    [Fact]
    public void InheritedLauncherCapturesIdentityBeforeClosingProcessHandle()
    {
        const string launcherSnapshot = @"tests\PodWin.Core.Tests\Fixtures\InheritedProcessLauncher.canonical.txt";
        const string fixtureSnapshot =
            @"tests\PodWin.Core.Tests\Fixtures\EscapedDescendantFixture.canonical.txt";
        const string fixtureReviewMessage =
            "The identity fixture changed. Re-review identity-capture ordering before updating its canonical copy.";
        var source = SourceTree.Read(@"tests\PodWin.Core.Tests\WslcProcessStreamTests.cs");
        var code = SourceTree.StripCommentsAndLiterals(source);
        var methodMatches = System.Text.RegularExpressions.Regex.Matches(
            code,
            @"Task\s+EarlyDisposalIsBoundedWhenEscapedDescendantKeepsStandardErrorOpen\s*\(");
        Assert.Single(methodMatches);
        var methodMatch = methodMatches[0];
        var processIdsIndex = code.IndexOf("int[] processIds = [];",
            methodMatch.Index,
            StringComparison.Ordinal);
        Assert.True(processIdsIndex >= 0);
        var fixtureSetupRegion = source[methodMatch.Index..processIdsIndex];

        Assert.True(
            NormalizeFixtureWhitespace(inheritedProcessLauncher) ==
            NormalizeFixtureWhitespace(SourceTree.Read(launcherSnapshot)),
            fixtureReviewMessage);

        // Deliberate reviewed update: whitespace collapsing must not hide // or # comment lines or join scripts onto one line.
        Assert.True(
            NormalizeFixtureWhitespace(fixtureSetupRegion) ==
            NormalizeFixtureWhitespace(SourceTree.Read(fixtureSnapshot)),
            fixtureReviewMessage);

        var intermediateStart = fixtureSetupRegion.IndexOf(
            "var intermediatePath = WriteScript(\"\"\"", StringComparison.Ordinal);
        Assert.True(intermediateStart >= 0);
        var intermediateEnd = fixtureSetupRegion.IndexOf(
            "\n            .Replace(\"{launcher}\"", intermediateStart, StringComparison.Ordinal);
        Assert.True(intermediateEnd >= 0);
        var intermediateScript = fixtureSetupRegion[intermediateStart..intermediateEnd];

        var start = inheritedProcessLauncher.IndexOf(
            "public static string Start(", StringComparison.Ordinal);
        Assert.True(start >= 0);
        var startBody = inheritedProcessLauncher[start..];
        var normalizedStartBody = NormalizeFixtureWhitespace(startBody);
        var getProcessTimes = normalizedStartBody.IndexOf(
            "GetProcessTimes( processInformation.hProcess,", StringComparison.Ordinal);
        var closeProcessHandle = normalizedStartBody.IndexOf(
            "CloseHandle(processInformation.hProcess);", StringComparison.Ordinal);
        var launchLine = intermediateScript.IndexOf(
            "$launched = [PodWinInheritedProcessLauncher]::Start(", StringComparison.Ordinal);
        Assert.True(launchLine >= 0);
        var afterLaunch = intermediateScript[(
            launchLine + intermediateScript[launchLine..].IndexOf('\n') + 1)..];

        Assert.True(getProcessTimes >= 0);
        Assert.True(closeProcessHandle >= 0);
        Assert.True(getProcessTimes < closeProcessHandle);
        Assert.Equal(1, startBody.Split(
            "CloseHandle(processInformation.hProcess);", StringSplitOptions.None).Length - 1);
        Assert.Contains("DateTime.FromFileTimeUtc(creationTime)", startBody, StringComparison.Ordinal);
        Assert.DoesNotContain("GetProcessById", startBody, StringComparison.Ordinal);
        Assert.DoesNotContain("Process.", startBody, StringComparison.Ordinal);
        Assert.DoesNotContain("OpenProcess(", startBody, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"processInformation\s*\.\s*hProcess\s*=", startBody);
        Assert.DoesNotMatch(
            @"(?im)StartTime|Get-Process|GetProcessById|Get-CimInstance|Win32_Process|\$identity\s*\[[^\]]+\]\s*=",
            afterLaunch);
        Assert.Contains("$identity = $launched.Split(':')", intermediateScript);
        Assert.Contains("@($identity[0], $identity[1])", intermediateScript);
    }

    private static string NormalizeFixtureWhitespace(string value) =>
        System.Text.RegularExpressions.Regex.Replace(
            value.ReplaceLineEndings("\n"),
            @"\s+",
            " ").Trim();

    [Fact]
    public void ReportedProcessIdentityDoesNotAdoptAReusedPid()
    {
        var start = new ProcessStartInfo(powerShell)
        {
            UseShellExecute = false,
            CreateNoWindow = true
        };
        start.ArgumentList.Add("-NoLogo");
        start.ArgumentList.Add("-NoProfile");
        start.ArgumentList.Add("-NonInteractive");
        start.ArgumentList.Add("-Command");
        start.ArgumentList.Add("Start-Sleep -Seconds 30");

        using var replacement = Process.Start(start)
            ?? throw new InvalidOperationException("The replacement process did not start.");
        try
        {
            var staleStartTimeTicks = replacement.StartTime.ToUniversalTime().Ticks - 1;
            var value = "{\"pids\":\"" +
                replacement.Id.ToString(CultureInfo.InvariantCulture) + ":" +
                staleStartTimeTicks.ToString(CultureInfo.InvariantCulture) + "\"}";
            TestProcessIdentity[] identities = [];
            try
            {
                identities = OpenProcesses(value).ToArray();
                Assert.Empty(identities);
                replacement.Refresh();
                Assert.False(replacement.HasExited);
            }
            finally
            {
                foreach (var identity in identities)
                    identity.Dispose();
            }
        }
        finally
        {
            replacement.Refresh();
            if (!replacement.HasExited)
                replacement.Kill(entireProcessTree: true);
            replacement.WaitForExit(5_000);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CancellationAndEarlyDisposalKillAndAwaitTheProcessTree(bool cancel)
    {
        var path = WriteScript(ProcessTreeScript());
        using var cancellation = new CancellationTokenSource();
        int[] processIds = [];
        List<TestProcessIdentity> processIdentities = [];
        var stream = WslcProcessStreamReader.ReadAsync(
            powerShell, session, session, new FakeRuntimePrerequisites(), RuntimeOperation.JsonEvents,
            ["events"], Parse, Prefix(path), cancellationToken: cancellation.Token).GetAsyncEnumerator();
        Task<bool>? pendingMove = null;
        Task? disposal = null;
        try
        {
            pendingMove = stream.MoveNextAsync().AsTask();
            Assert.True(await AwaitWithinAsync(
                pendingMove, startupBound,
                $"The child process tree did not produce a first record within {startupBound.TotalSeconds:0} seconds."));
            pendingMove = null;
            processIds = ReadProcessIds(stream.Current.Value!.Text);
            processIdentities.AddRange(OpenProcesses(stream.Current.Value!.Text));

            if (cancel)
            {
                cancellation.Cancel();
                pendingMove = stream.MoveNextAsync().AsTask();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(
                    () => AwaitWithinAsync(
                        pendingMove, completionBound,
                        $"Cancellation did not complete within {completionBound.TotalSeconds:0} seconds after it was requested."));
                pendingMove = null;
            }
            else
            {
                disposal = stream.DisposeAsync().AsTask();
                await AwaitWithinAsync(
                    disposal, completionBound,
                    $"Early disposal did not complete within {completionBound.TotalSeconds:0} seconds after it started.");
            }
            await AssertProcessesExit(processIdentities);
        }
        finally
        {
            cancellation.Cancel();
            StopProcesses(processIdentities);
            if (await SettlePendingMoveAsync(pendingMove))
                await SettleDisposalAsync(stream, disposal);
            File.Delete(path);
        }
    }

    [Fact]
    public async Task EarlyDisposalIsBoundedWhenEscapedDescendantKeepsStandardErrorOpen()
    {
        var rootPidPath = Path.Combine(Path.GetTempPath(), $"PodWin-stream-{Guid.NewGuid():N}.root-pid");
        var intermediatePidPath = Path.Combine(Path.GetTempPath(), $"PodWin-stream-{Guid.NewGuid():N}.intermediate-pid");
        var pidPath = Path.Combine(Path.GetTempPath(), $"PodWin-stream-{Guid.NewGuid():N}.pid");
        var statusPath = Path.Combine(Path.GetTempPath(), $"PodWin-stream-{Guid.NewGuid():N}.status");
        var intermediatePath = WriteScript("""
            trap { [IO.File]::WriteAllText('{statusPath}', ($_ | Format-List * -Force | Out-String)); exit 1 }
            $current = [Diagnostics.Process]::GetCurrentProcess()
            [IO.File]::WriteAllLines('{intermediatePidPath}', @([string]$PID, [string]$current.StartTime.ToUniversalTime().Ticks))
            Add-Type -TypeDefinition @'
            {launcher}
            '@
            $powershell = Join-Path $PSHOME 'powershell.exe'
            $commandLine = '"' + $powershell + '" -NoProfile -NonInteractive -Command "Start-Sleep -Seconds 60"'
            $launched = [PodWinInheritedProcessLauncher]::Start($powershell, $commandLine)
            $identity = $launched.Split(':')
            [IO.File]::WriteAllLines('{pidPath}', @($identity[0], $identity[1]))
            """
            .Replace("{launcher}", inheritedProcessLauncher, StringComparison.Ordinal)
            .Replace("{statusPath}", EscapePowerShellString(statusPath), StringComparison.Ordinal)
            .Replace("{intermediatePidPath}", EscapePowerShellString(intermediatePidPath), StringComparison.Ordinal)
            .Replace("{pidPath}", EscapePowerShellString(pidPath), StringComparison.Ordinal));
        var scriptPath = WriteScript("""
            trap { [IO.File]::WriteAllText('{statusPath}', ($_ | Format-List * -Force | Out-String)); exit 1 }
            $current = [Diagnostics.Process]::GetCurrentProcess()
            [IO.File]::WriteAllLines('{rootPidPath}', @([string]$PID, [string]$current.StartTime.ToUniversalTime().Ticks))
            Add-Type -TypeDefinition @'
            {launcher}
            '@
            $powershell = Join-Path $PSHOME 'powershell.exe'
            $commandLine = '"' + $powershell + '" -NoProfile -NonInteractive -File "{intermediatePath}"'
            $launched = [PodWinInheritedProcessLauncher]::Start($powershell, $commandLine)
            $intermediateId = [int]$launched.Split(':')[0]
            $deadline = [DateTime]::UtcNow.AddSeconds(60)
            while (!(Test-Path '{pidPath}') -or (Get-Process -Id $intermediateId -ErrorAction SilentlyContinue)) {
                if ([DateTime]::UtcNow -gt $deadline) { throw 'Detached process setup timed out after 60 seconds.' }
                Start-Sleep -Milliseconds 25
            }
            $descendantId = [int]([IO.File]::ReadAllLines('{pidPath}')[0])
            $intermediateIdentity = [IO.File]::ReadAllLines('{intermediatePidPath}')
            $descendantIdentity = [IO.File]::ReadAllLines('{pidPath}')
            $current = [Diagnostics.Process]::GetCurrentProcess()
            [Console]::WriteLine(('{"pids":"' + $PID + ':' + $current.StartTime.ToUniversalTime().Ticks + ' ' + $intermediateId + ':' + $intermediateIdentity[1] + ' ' + $descendantId + ':' + $descendantIdentity[1] + '"}'))
            Start-Sleep -Seconds 60
            """
            .Replace("{launcher}", inheritedProcessLauncher, StringComparison.Ordinal)
            .Replace("{statusPath}", EscapePowerShellString(statusPath), StringComparison.Ordinal)
            .Replace("{rootPidPath}", EscapePowerShellString(rootPidPath), StringComparison.Ordinal)
            .Replace("{intermediatePath}", EscapePowerShellString(intermediatePath), StringComparison.Ordinal)
            .Replace("{intermediatePidPath}", EscapePowerShellString(intermediatePidPath), StringComparison.Ordinal)
            .Replace("{pidPath}", EscapePowerShellString(pidPath), StringComparison.Ordinal));
        int[] processIds = [];
        List<TestProcessIdentity> processIdentities = [];
        using var cancellation = new CancellationTokenSource();
        var stream = WslcProcessStreamReader.ReadAsync(
            powerShell, session, session, new FakeRuntimePrerequisites(), RuntimeOperation.JsonEvents,
            ["events"], Parse, Prefix(scriptPath), cancellationToken: cancellation.Token).GetAsyncEnumerator();
        Task<bool>? pendingMove = null;
        Task? disposeTask = null;
        try
        {
            try
            {
                pendingMove = stream.MoveNextAsync().AsTask();
                Assert.True(await AwaitWithinAsync(
                    pendingMove, startupBound,
                    $"The escaped-descendant child tree did not produce a first record within {startupBound.TotalSeconds:0} seconds."));
                pendingMove = null;
            }
            catch when (File.Exists(statusPath))
            {
                throw new InvalidOperationException(File.ReadAllText(statusPath));
            }
            processIds = ReadProcessIds(stream.Current.Value!.Text);
            processIdentities.AddRange(OpenProcesses(stream.Current.Value!.Text));
            foreach (var identityPath in new[] { rootPidPath, intermediatePidPath, pidPath })
            {
                var identity = TestProcessIdentity.OpenFile(identityPath, "powershell");
                if (identity is not null)
                    processIdentities.Add(identity);
            }
            var descendant = processIdentities.LastOrDefault(identity => identity.ProcessId == processIds[^1]);
            Assert.NotNull(descendant);
            Assert.True(descendant.IsRunning());

            disposeTask = stream.DisposeAsync().AsTask();
            await AwaitWithinAsync(
                disposeTask, completionBound,
                $"Early disposal did not complete within {completionBound.TotalSeconds:0} seconds after it started.");
        }
        finally
        {
            cancellation.Cancel();
            foreach (var path in new[] { rootPidPath, intermediatePidPath, pidPath })
            {
                var identity = TestProcessIdentity.OpenFile(path, "powershell");
                if (identity is not null)
                    processIdentities.Add(identity);
            }

            try
            {
                StopProcesses(processIdentities);
                if (await SettlePendingMoveAsync(pendingMove))
                    await SettleDisposalAsync(stream, disposeTask);
            }
            finally
            {
                File.Delete(scriptPath);
                File.Delete(intermediatePath);
                File.Delete(rootPidPath);
                File.Delete(intermediatePidPath);
                File.Delete(pidPath);
                File.Delete(statusPath);
            }
        }
    }

    private static async Task<List<WslcJsonLineStreamItem<Payload>>> ReadAll(
        string script, int maxStandardErrorBytes = 65_536)
    {
        var path = WriteScript(script);
        try
        {
            var stream = WslcProcessStreamReader.ReadAsync(
                powerShell, session, session, new FakeRuntimePrerequisites(), RuntimeOperation.JsonEvents,
                ["events"], Parse, Prefix(path), maxStandardErrorBytes);
            return await ReadAll(stream);
        }
        finally { File.Delete(path); }
    }

    private static async Task<List<WslcJsonLineStreamItem<Payload>>> ReadAll(
        IAsyncEnumerable<WslcJsonLineStreamItem<Payload>> stream)
    {
        List<WslcJsonLineStreamItem<Payload>> items = [];
        await foreach (var item in stream)
            items.Add(item);
        return items;
    }

    private static Payload Parse(string line)
    {
        using var _ = System.Text.Json.JsonDocument.Parse(line);
        return new(line);
    }

    private static string[] Prefix(string path) => ["-NoLogo", "-NoProfile", "-NonInteractive", "-File", path];

    private static (RuntimeSession Session, RuntimeOperation Operation, string[] Arguments) InvalidRequest(string kind)
    {
        var invalidSession = kind switch
        {
            "invalid-session-id" => new RuntimeSession(-1, session.Name),
            "blank-session-name" => new RuntimeSession(session.Id, " "),
            "leading-dash-session-name" => new RuntimeSession(session.Id, "-invalid"),
            "default-session-name" => new RuntimeSession(session.Id, "default"),
            _ => session
        };
        var operation = kind == "unsupported-operation" ? RuntimeOperation.Discover : RuntimeOperation.JsonEvents;
        string[] arguments = kind == "bad-command-arguments" ? ["events", "--format"] : ["events"];
        return (invalidSession, operation, arguments);
    }

    private static string EscapePowerShellString(string value) => value.Replace("'", "''", StringComparison.Ordinal);

    private static string WriteScript(string script)
    {
        var path = Path.Combine(Path.GetTempPath(), $"PodWin-stream-{Guid.NewGuid():N}.ps1");
        File.WriteAllText(path, script, new UTF8Encoding(false));
        return path;
    }

    private static string ProcessTreeScript() => """
        $child = Start-Process -FilePath (Join-Path $PSHOME 'powershell.exe') -ArgumentList '-NoProfile','-NonInteractive','-Command','Start-Sleep -Seconds 60' -WindowStyle Hidden -PassThru
        $root = [Diagnostics.Process]::GetCurrentProcess()
        [Console]::WriteLine(('{"pids":"' + $PID + ':' + $root.StartTime.ToUniversalTime().Ticks + ' ' + $child.Id + ':' + $child.StartTime.ToUniversalTime().Ticks + '"}'))
        Start-Sleep -Seconds 60
        """;

    private static int[] ReadProcessIds(string value) =>
        System.Text.Json.JsonElement.Parse(value.TrimEnd('\r')).GetProperty("pids")
            .GetString()!.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(value => int.Parse(value.Split(':', 2)[0], CultureInfo.InvariantCulture)).ToArray();

    private static IEnumerable<TestProcessIdentity> OpenProcesses(string value)
    {
        var identities = System.Text.Json.JsonElement.Parse(value.TrimEnd('\r')).GetProperty("pids")
            .GetString()!.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        foreach (var identity in identities)
        {
            var values = identity.Split(':', 2);
            if (values.Length == 2 &&
                int.TryParse(values[0], out var processId) &&
                long.TryParse(values[1], out var startTimeTicks))
            {
                var process = TestProcessIdentity.Open(
                    processId, new DateTime(startTimeTicks, DateTimeKind.Utc), "powershell");
                if (process is not null)
                    yield return process;
            }
        }
    }

    private static async Task AssertProcessesExit(IEnumerable<TestProcessIdentity> identities)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var processes = identities.ToArray();
        while (processes.Any(identity => identity.IsRunning()))
            await Task.Delay(50, timeout.Token);
        Assert.All(processes, identity => Assert.False(identity.IsRunning()));
    }

    private static async Task<T> AwaitWithinAsync<T>(Task<T> task, TimeSpan bound, string timeoutMessage)
    {
        try
        {
            return await task.WaitAsync(bound);
        }
        catch (TimeoutException) when (!task.IsCompleted)
        {
            throw new TimeoutException(timeoutMessage);
        }
    }

    private static async Task AwaitWithinAsync(Task task, TimeSpan bound, string timeoutMessage)
    {
        try
        {
            await task.WaitAsync(bound);
        }
        catch (TimeoutException) when (!task.IsCompleted)
        {
            throw new TimeoutException(timeoutMessage);
        }
    }

    private static async Task<bool> SettlePendingMoveAsync(Task<bool>? pendingMove)
    {
        if (pendingMove is null)
            return true;
        try
        {
            await pendingMove.WaitAsync(startupBound);
            return true;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return pendingMove.IsCompleted;
        }
    }

    private static async Task SettleDisposalAsync<T>(
        IAsyncEnumerator<T> stream, Task? disposal)
    {
        try
        {
            disposal ??= stream.DisposeAsync().AsTask();
            await disposal.WaitAsync(startupBound);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
        }
    }

    private static void StopProcesses(IEnumerable<TestProcessIdentity> identities)
    {
        foreach (var identity in identities)
        {
            using (identity)
                identity.StopProcessTree();
        }
    }

    private sealed record Payload(string Text);

    private sealed class FakeRuntimePrerequisites : IRuntimePrerequisites
    {
        public List<RuntimeOperation> Calls { get; } = [];
        public RuntimePrerequisiteReport Report { get; init; } = new([]);

        public Task<RuntimePrerequisiteReport> CheckAsync(RuntimeOperation operation, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls.Add(operation);
            return Task.FromResult(Report);
        }
    }
}

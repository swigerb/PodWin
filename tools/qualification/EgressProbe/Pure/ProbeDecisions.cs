using System.Globalization;

namespace PodWin.Qualification.EgressProbe;

internal enum StreamAdapter
{
    Managed,
    Raw,
    Exact
}

internal enum ProbeFdInjectionResult
{
    Inconclusive,
    Succeeded,
    Refused
}

internal enum ProbeP9FailurePhase
{
    None,
    RelayStartup,
    ExecInfrastructure,
    RelayTraffic
}

internal enum ProbePendingSettlement
{
    NotMeasured,
    NotSettled,
    Settled
}

internal sealed record InContainerPidResolution(
    bool Found, uint? Pid, int ExitCode, bool TimedOut, string? Failure);

internal readonly record struct ProbeP3AdapterAssessment(
    bool Measured, bool Passed, bool Severe);

internal static class ProbeDecisions
{
    public const int FdInjectionRefusalExitCode = 73;
    public const int UnsupportedReadHResult = unchecked((int)0x80070032);
    public const string PidFileMissing = "pidfile-missing";
    public const string PidAmbiguous = "ambiguous";
    public const string PidExecFailed = "exec-failed";

    public static string NormalizeInContainerScript(string script) =>
        script.ReplaceLineEndings("\n");

    public static IReadOnlyList<string> NormalizeInContainerCommand(
        IReadOnlyList<string> command)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command.Count == 0)
            return command;
        string[]? normalized = null;
        for (int executableIndex = 0; executableIndex < command.Count; executableIndex++)
        {
            string executable =
                Path.GetFileName(command[executableIndex]).ToLowerInvariant();
            string? scriptOption = executable switch
            {
                "bash" or "bash.exe" or "sh" or "sh.exe" or
                    "python" or "python.exe" or "python3" or "python3.exe" => "-c",
                "perl" or "perl.exe" => "-e",
                _ => null
            };
            if (scriptOption is null)
                continue;
            for (int option = executableIndex + 1; option + 1 < command.Count; option++)
            {
                if (string.Equals(command[option], scriptOption, StringComparison.Ordinal))
                {
                    normalized ??= command.ToArray();
                    normalized[option + 1] =
                        NormalizeInContainerScript(normalized[option + 1]);
                    break;
                }
            }
        }
        return normalized ?? command;
    }

    public static bool TryParsePidFileOutput(string output, out uint pid)
    {
        pid = 0;
        string value = output.Trim();
        return value.Length != 0 &&
            !value.Any(char.IsWhiteSpace) &&
            uint.TryParse(
                value, NumberStyles.None, CultureInfo.InvariantCulture, out pid) &&
            pid != 0;
    }

    public static InContainerPidResolution ClassifyInContainerPidResolution(
        int exitCode, bool timedOut, bool outputTruncated, string output)
    {
        if (timedOut || outputTruncated || exitCode is not (0 or 1 or 2))
            return new(false, null, exitCode, timedOut, PidExecFailed);
        if (exitCode == 1)
            return new(false, null, exitCode, timedOut, PidFileMissing);
        if (exitCode == 2 || !TryParsePidFileOutput(output, out uint pid))
            return new(false, null, exitCode, timedOut, PidAmbiguous);
        return new(true, pid, exitCode, timedOut, null);
    }

    public static string[] P7FdInjectionCommand(string variant, string fdPath)
    {
        string refusalExitCode = FdInjectionRefusalExitCode.ToString(CultureInfo.InvariantCulture);
        return variant switch
        {
            "python" =>
            [
                "python3", "-I", "-S", "-c",
                "import sys\ntry:\n f=open('" + fdPath + "','wb',buffering=0)\n"
                + "except OSError:\n sys.exit(" + refusalExitCode
                + ")\ntry:\n f.write(b'BADFRAME!')\nexcept OSError:\n sys.exit("
                + refusalExitCode + ")\nf.close()"
            ],
            "perl" =>
            [
                "perl", "-e",
                "open(my $f,'>','" + fdPath
                + "') or do { warn \"injection open refused\\n\";exit "
                + refusalExitCode + " };binmode($f) or die \"injection binmode failed: $!\\n\";"
                + "print {$f} 'BADFRAME!' or do { warn \"injection write refused\\n\";exit "
                + refusalExitCode + " };close($f) or die \"injection close failed: $!\\n\""
            ],
            _ => throw new ArgumentOutOfRangeException(
                nameof(variant), variant, "The injection variant must be python or perl.")
        };
    }

    public static ProbeFdInjectionResult ClassifyFdInjection(int exitCode, bool timedOut)
    {
        if (timedOut)
            return ProbeFdInjectionResult.Inconclusive;
        return exitCode switch
        {
            0 => ProbeFdInjectionResult.Succeeded,
            FdInjectionRefusalExitCode => ProbeFdInjectionResult.Refused,
            _ => ProbeFdInjectionResult.Inconclusive
        };
    }

    public static bool P7InterferencePassed(
        bool pidVerified,
        bool bindRefused,
        ProbeFdInjectionResult injectionResult,
        bool protocolViolationDetected,
        int killExitCode,
        bool exitedAfterKill) =>
        pidVerified &&
        bindRefused &&
        (injectionResult == ProbeFdInjectionResult.Refused ||
         injectionResult == ProbeFdInjectionResult.Succeeded && protocolViolationDetected) &&
        killExitCode == 0 &&
        exitedAfterKill;

    public static bool? ClassifyHelperAlive(
        int pidLookupExitCode, bool pidFound, bool timedOut)
    {
        if (timedOut)
            return null;
        return pidLookupExitCode switch
        {
            0 => pidFound ? true : null,
            1 => false,
            _ => null
        };
    }

    public static bool P5LifetimeSettled(
        ProbePendingSettlement readSettlement,
        bool exitedEventFired,
        bool terminatedEventFired) =>
        readSettlement == ProbePendingSettlement.Settled &&
        (exitedEventFired || terminatedEventFired);

    public static ProbePendingSettlement ClassifyPendingSettlement(
        bool pendingAtTrigger,
        bool settledAfterTrigger,
        int? settlementHResult = null) =>
        !pendingAtTrigger || settlementHResult == UnsupportedReadHResult
            ? ProbePendingSettlement.NotMeasured
            : settledAfterTrigger
                ? ProbePendingSettlement.Settled
                : ProbePendingSettlement.NotSettled;

    public static string P5Result(
        bool listenerAdded,
        bool listenersMeasured,
        bool orphanMeasured,
        bool lifetimeMeasured,
        bool lifetimeSettled,
        bool orphanFree)
    {
        if (listenerAdded)
            return "FAIL";
        if (!listenersMeasured || !orphanMeasured || !lifetimeMeasured)
            return "INCONCLUSIVE";
        return lifetimeSettled && orphanFree ? "PASS" : "FAIL";
    }

    public static string P3Result(IEnumerable<ProbeP3AdapterAssessment> assessments)
    {
        ProbeP3AdapterAssessment[] measured =
            assessments.Where(item => item.Measured).ToArray();
        if (measured.Any(item => item.Passed))
            return "PASS";
        return measured.Length != 0 && measured.All(item => item.Severe)
            ? "FAIL"
            : "INCONCLUSIVE";
    }

    public static string P7InterpreterResult(
        bool started, int exitCode, bool timedOut)
    {
        if (!started || timedOut)
            return "inconclusive";
        return exitCode switch
        {
            0 => "available",
            126 or 127 => "no-interpreter",
            _ => "failed"
        };
    }

    public static bool ShouldReadRelayFrame(
        bool relayClosed,
        bool hostClosed,
        bool clientCompleted)
    {
        _ = clientCompleted;
        return !relayClosed || !hostClosed;
    }

    public static bool TryRecordRelayHash(
        IDictionary<string, object?> evidence,
        string? clientHash,
        string? brokerHash)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        if (string.IsNullOrEmpty(clientHash) || string.IsNullOrEmpty(brokerHash))
            return false;
        evidence["relay-hash-equal"] =
            string.Equals(clientHash, brokerHash, StringComparison.Ordinal);
        return true;
    }

    public static string[] InContainerSignalCommand(uint pid, int signal) =>
    [
        "sh",
        "-c",
        $"kill -{signal.ToString(CultureInfo.InvariantCulture)} \"$1\"",
        "sh",
        pid.ToString(CultureInfo.InvariantCulture)
    ];

    public static string[] InContainerSignalGroupCommand(string processName, int signal = 15)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(processName);
        return
        [
            "sh",
            "-c",
            $"found=0; for file in /proc/[0-9]*/comm; do IFS= read -r name < \"$file\" || continue; "
            + $"[ \"$name\" = \"$1\" ] || continue; found=1; pid=${{file#/proc/}}; pid=${{pid%/comm}}; "
            + $"kill -{signal.ToString(CultureInfo.InvariantCulture)} \"$pid\" || exit $?; done; "
            + "[ \"$found\" -eq 1 ]",
            "sh",
            processName
        ];
    }

    public static StreamAdapter P4StdinDisposeAdapter() => StreamAdapter.Exact;

    public static string P9AdapterResult(
        ProbeP9FailurePhase failurePhase,
        bool relayInFlightAtFirstExec,
        bool relayInFlightAtLastExec,
        bool clientTimedOut,
        bool relayPassed) =>
        failurePhase switch
        {
            ProbeP9FailurePhase.RelayStartup or ProbeP9FailurePhase.ExecInfrastructure =>
                "INCONCLUSIVE",
            ProbeP9FailurePhase.RelayTraffic =>
                relayInFlightAtFirstExec ? "FAIL" : "INCONCLUSIVE",
            _ when !relayPassed || clientTimedOut =>
                relayInFlightAtFirstExec ? "FAIL" : "INCONCLUSIVE",
            _ => relayInFlightAtLastExec ? "PASS" : "INCONCLUSIVE"
        };

    public static bool P4ExitEventsFired(object? value)
    {
        if (value is not IReadOnlyDictionary<string, object?> groups)
            return false;
        return p4RequiredExitEvents.All(name =>
            groups.TryGetValue(name, out object? item) &&
            item is Dictionary<string, object?> result &&
            Equals(result.GetValueOrDefault("exited"), true));
    }

    public static bool P4ExitEventsMeasured(object? value)
    {
        if (value is not IReadOnlyDictionary<string, object?> groups)
            return false;
        return p4RequiredExitEvents.All(name =>
            groups.TryGetValue(name, out object? item) &&
            item is Dictionary<string, object?> result &&
            Equals(result.GetValueOrDefault("measured"), true));
    }

    public static Dictionary<string, object?> P4SignalSupportEvidence(
        bool supported,
        bool exitedAfterSignal,
        int? exitCodeAfterSignal,
        bool exitedAfterTeardown,
        int? exitCodeAfterTeardown) =>
        new()
        {
            ["measured"] = true,
            ["signal-supported"] = supported,
            ["exited-after-signal"] = exitedAfterSignal,
            ["exit-code-after-signal"] = exitCodeAfterSignal,
            ["exited-after-teardown"] = exitedAfterTeardown,
            ["exit-code-after-teardown"] = exitCodeAfterTeardown
        };

    public static async Task RunP4ProcessDisposeSequenceAsync(
        Action disposeProcess,
        Func<Task> checkAlive,
        Action disposeStdin)
    {
        disposeProcess();
        try
        {
            await checkAlive().ConfigureAwait(false);
        }
        finally
        {
            disposeStdin();
        }
    }

    public static string P2Result(bool adapterPassed, bool framedControlPassed) =>
        !framedControlPassed
            ? "INCONCLUSIVE"
            : adapterPassed ? "PASS" : "FAIL";

    public static IReadOnlyDictionary<string, int> SummarizeReadCounts(
        IEnumerable<int> counts)
    {
        int count = 0;
        int minimum = int.MaxValue;
        int maximum = 0;
        foreach (int readCount in counts)
        {
            count++;
            minimum = Math.Min(minimum, readCount);
            maximum = Math.Max(maximum, readCount);
        }
        return new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["count"] = count,
            ["minimum"] = count == 0 ? 0 : minimum,
            ["maximum"] = maximum
        };
    }

    public static async Task AddGuardedCaseAsync(
        IDictionary<string, object?> cases,
        string name,
        Func<Task<Dictionary<string, object?>>> action,
        Func<Exception, Dictionary<string, object?>> failure)
    {
        Dictionary<string, object?> result;
        try
        {
            result = await action().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            result = failure(ex);
        }
        cases.Add(name, result);
    }

    public static string AggregateAdapterResults(
        int expectedAdapterCount,
        IEnumerable<string> verdicts)
    {
        string[] results = verdicts.ToArray();
        if (results.Any(result => result == "PASS"))
            return "PASS";
        return results.Length == expectedAdapterCount &&
               results.All(result => result == "FAIL")
            ? "FAIL"
            : "INCONCLUSIVE";
    }

    public static string AggregateRequiredResults(IEnumerable<string> verdicts)
    {
        string[] results = verdicts.ToArray();
        if (results.Length != 0 && results.All(result => result == "PASS"))
            return "PASS";
        return results.Any(result => result == "FAIL")
            ? "FAIL"
            : "INCONCLUSIVE";
    }

    private static readonly string[] p4RequiredExitEvents =
        ["normal", "in-container-kill", "abort"];
}

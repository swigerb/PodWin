using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.WSL.Containers;
using SdkProcess = Microsoft.WSL.Containers.Process;

namespace PodWin.Qualification.EgressProbe;

internal sealed partial class ProbeSteps
{
    public static async Task CrashHostAsync(CancellationToken token)
    {
        ProbeSession session = ProbeSession.Create();
        await session.PullImageAsync("python:3.12-slim", token).ConfigureAwait(false);
        Container container = session.CreateContainer("python:3.12-slim", ContainerNetworkingMode.None);
        string marker = ProbeProcesses.NewHelperMarker();
        using var process = new ProbeProcess(ProbeProcesses.CreateStream(
            container, ["python3", "-I", "-S", "-u", "-c", ProbeScripts.Read("echo.py", marker)]));
        process.Start();
        InContainerPidResolution pid = await ProbeProcesses.ResolveInContainerPidAsync(
            container, marker, token).ConfigureAwait(false);
        session.Run.RecordCrash(container.Id, marker, pid.Pid);
        Environment.FailFast("EgressProbe Phase Q crash-host qualification.");
    }

    private static async Task<ProbeStepOutcome> P5RecoveryAsync(
        string? image, CancellationToken token)
    {
        string step = "P5-recovery";
        var measurements = new Dictionary<string, object?>();
        try
        {
            Dictionary<string, object?> recovery =
                await RecoverCrashHostAsync(token).ConfigureAwait(false);
            measurements["host-crash"] = recovery;
            bool passed = Equals(recovery.GetValueOrDefault("performed"), true) &&
                Equals(recovery.GetValueOrDefault("inventory-measured"), true) &&
                Equals(recovery.GetValueOrDefault("recorded-session-terminated"), true) &&
                Equals(recovery.GetValueOrDefault("helper-alive-after-host-crash"), false);
            return await CompleteAsync(
                step, passed ? "PASS" : "INCONCLUSIVE", measurements, null)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            RecordFailure(step, measurements, ex);
            return await CompleteAsync(
                step, "INCONCLUSIVE", measurements, null).ConfigureAwait(false);
        }
    }

    private static async Task<ProbeStepOutcome> P5Async(string? image, CancellationToken token)
    {
        string step = "P5";
        var measurements = new Dictionary<string, object?>();
        IReadOnlyDictionary<string, string> digests = new Dictionary<string, string>();
        ProbeListenerSnapshot beforeListeners =
            await HostProbe.ListeningSnapshotAsync(token).ConfigureAwait(false);
        measurements["host-listeners-before"] = ListenerBaselineSummary(beforeListeners);

        try
        {
            string reference = image ?? "python:3.12-slim";
            P5AdapterRun run = await P5AdapterAsync(
                reference, StreamAdapter.Exact, beforeListeners, token).ConfigureAwait(false);
            var adapters = new Dictionary<string, object?>
            {
                ["C"] = run.Measurements
            };
            digests = run.Digests;
            measurements["adapters"] = adapters;
            bool listenerFailure = adapters.Values.OfType<Dictionary<string, object?>>()
                .Any(item => Equals(item.GetValueOrDefault("listener-added"), true));
            string result = listenerFailure
                ? "FAIL"
                : ProbeDecisions.AggregateAdapterResults(
                    adapters.Count,
                    adapters.Values.OfType<Dictionary<string, object?>>()
                        .Select(item => item.GetValueOrDefault("verdict")?.ToString() ??
                            "INCONCLUSIVE"));
            return await CompleteAsync(step, result, measurements, digests).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            RecordFailure(step, measurements, ex);
            return await CompleteAsync(step, "INCONCLUSIVE", measurements, digests).ConfigureAwait(false);
        }
    }

    private static async Task<P5AdapterRun> P5AdapterAsync(
        string image, StreamAdapter adapter, ProbeListenerSnapshot baseline, CancellationToken token)
    {
        var result = new Dictionary<string, object?>();
        var digests = new Dictionary<string, string>();
        ProbeSession? session = null;
        try
        {
            session = await P5CreateSessionWithRetryAsync(result, token).ConfigureAwait(false);
            if (session is null)
            {
                result["verdict"] = "INCONCLUSIVE";
                result["listener-added"] = false;
                return new(result, digests);
            }
            if (!await P5PullImageWithRetryAsync(session, image, result, token).ConfigureAwait(false))
            {
                result["verdict"] = "INCONCLUSIVE";
                result["listener-added"] = false;
                return new(result, digests);
            }
            digests = new(session.ImageDigests(), StringComparer.OrdinalIgnoreCase);
            Container control = session.CreateContainer(image, ContainerNetworkingMode.None);
            try
            {
                Dictionary<string, object?> positiveControl =
                    await PidPositiveControlAsync(control, "python", token).ConfigureAwait(false);
                result["pid-positive-control"] = positiveControl;
                if (!Equals(positiveControl.GetValueOrDefault("result"), "found"))
                {
                    result["verdict"] = "INCONCLUSIVE";
                    result["listener-added"] = false;
                    return new(result, digests);
                }
            }
            finally
            {
                DeleteContainer(control);
            }
            result["stop-container"] = await P5CaseAsync(
                () => P5StopContainerAsync(session, image, baseline, adapter, token))
                .ConfigureAwait(false);
            result["delete-container"] = await P5CaseAsync(
                () => P5DeleteContainerAsync(session, image, baseline, adapter, token))
                .ConfigureAwait(false);
            result["process-crashed"] = await P5CaseAsync(
                () => P5ProcessCrashAsync(session, image, baseline, adapter, token))
                .ConfigureAwait(false);
            result["terminate-session"] = await P5CaseAsync(
                () => P5TerminateSessionAsync(session, image, baseline, adapter, token))
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            result["setup-guarded"] = false;
            RecordException(result, ex);
            result["listener-added"] = false;
            result["verdict"] = "INCONCLUSIVE";
            return new(result, digests);
        }
        finally
        {
            session?.Dispose();
        }
        bool listenerFailure = P5ListenerAdded(result["stop-container"]) ||
            P5ListenerAdded(result["delete-container"]) ||
            P5ListenerAdded(result["process-crashed"]) ||
            P5ListenerAdded(result["terminate-session"]);
        bool listenerMeasured = baseline.IsValid &&
            P5ListenersMeasured(result["stop-container"]) &&
            P5ListenersMeasured(result["delete-container"]) &&
            P5ListenersMeasured(result["process-crashed"]) &&
            P5ListenersMeasured(result["terminate-session"]);
        bool orphanMeasured =
            P5OrphanMeasured(result["stop-container"]) &&
            P5OrphanMeasured(result["delete-container"]) &&
            P5OrphanMeasured(result["terminate-session"]);
        bool lifetimeMeasured =
            P5LifetimeMeasured(result["stop-container"]) &&
            P5LifetimeMeasured(result["delete-container"]) &&
            P5LifetimeMeasured(result["terminate-session"]);
        bool lifetimeSettled =
            P5Settled(result["stop-container"]) &&
            P5Settled(result["delete-container"]) &&
            P5Settled(result["terminate-session"]);
        bool orphanFree =
            P5OrphanFree(result["stop-container"]) &&
            P5OrphanFree(result["delete-container"]) &&
            P5OrphanFree(result["terminate-session"]);
        result["listener-added"] = listenerFailure;
        result["verdict"] = ProbeDecisions.P5Result(
            listenerFailure,
            listenerMeasured,
            orphanMeasured,
            lifetimeMeasured,
            lifetimeSettled,
            orphanFree);
        return new(result, digests);
    }

    private sealed record P5AdapterRun(
        Dictionary<string, object?> Measurements,
        IReadOnlyDictionary<string, string> Digests);

    private static async Task<ProbeSession?> P5CreateSessionWithRetryAsync(
        Dictionary<string, object?> target, CancellationToken token)
    {
        var attempts = new List<Dictionary<string, object?>>();
        target["session-create-attempts"] = attempts;
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            try
            {
                ProbeSession session = ProbeSession.Create();
                attempts.Add(P5SetupAttempt(attempt, "session.create", 0));
                attempts.Add(P5SetupAttempt(attempt, "session.start", 0));
                return session;
            }
            catch (Exception ex)
            {
                Exception root = ProbeOperationException.Root(ex);
                attempts.Add(P5SetupAttempt(
                    attempt, ProbeOperationException.Find(ex)?.Operation, root.HResult));
                if (attempt < 3)
                    await Task.Delay(TimeSpan.FromSeconds(10), token).ConfigureAwait(false);
            }
        }
        return null;
    }

    private static async Task<bool> P5PullImageWithRetryAsync(
        ProbeSession session,
        string image,
        Dictionary<string, object?> target,
        CancellationToken token)
    {
        var attempts = new List<Dictionary<string, object?>>();
        target["image-pull-attempts"] = attempts;
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            try
            {
                await session.PullImageAsync(image, token).ConfigureAwait(false);
                attempts.Add(P5SetupAttempt(attempt, "image.pull", 0));
                return true;
            }
            catch (Exception ex)
            {
                Exception root = ProbeOperationException.Root(ex);
                attempts.Add(P5SetupAttempt(
                    attempt, ProbeOperationException.Find(ex)?.Operation, root.HResult));
                if (attempt < 3)
                    await Task.Delay(TimeSpan.FromSeconds(10), token).ConfigureAwait(false);
            }
        }
        return false;
    }

    private static Dictionary<string, object?> P5SetupAttempt(
        int attempt, string? operation, int hresult) =>
        new()
        {
            ["attempt"] = attempt,
            ["operation"] = operation,
            ["hresult"] = hresult
        };

    private static async Task<Dictionary<string, object?>> P5CaseAsync(
        Func<Task<Dictionary<string, object?>>> action)
    {
        try
        {
            return await action().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            var result = new Dictionary<string, object?>
            {
                ["settled-within-15s"] = false
            };
            RecordException(result, ex);
            return result;
        }
    }

    private static async Task<Dictionary<string, object?>> RecoverCrashHostAsync(CancellationToken token)
    {
        ProbeCrashRecord? record = ProbeRunFile.ReadCrash();
        if (record is null)
            return new() { ["performed"] = false, ["session-state"] = "not-run" };
        ValidateCrashRecord(record);

        HostCommandResult inventory = await HostProbe.ReadSessionInventoryAsync(token).ConfigureAwait(false);
        bool inventoryMeasured = inventory.ExitCode == 0 && !inventory.TimedOut;
        bool sessionPresent = inventoryMeasured &&
            inventory.StandardOutput.Contains(record.SessionName, StringComparison.Ordinal);
        bool? helperAlive = null;
        int? pidResolutionExit = null;
        bool? pidResolutionFound = null;
        bool? pidResolutionTimedOut = null;
        string? pidResolutionFailure = null;
        Exception? attachFailure = null;
        bool terminated = inventoryMeasured && !sessionPresent;
        Session? attached = null;
        try
        {
            if (sessionPresent)
            {
                var settings = new SessionSettings(record.SessionName, record.StoragePath)
                {
                    CpuCount = 2,
                    MemorySizeInMB = 2048,
                    Timeout = TimeSpan.FromSeconds(90),
                    EnableGpu = false
                };
                try
                {
                    attached = new Session(settings);
                }
                catch (Exception ex)
                {
                    throw new ProbeOperationException("session.create", ex);
                }
                try
                {
                    attached.Start();
                }
                catch (Exception ex)
                {
                    throw new ProbeOperationException("session.start", ex);
                }
                using Container container = attached.OpenContainer(
                    record.ContainerId, ProcessOutputMode.Discard);
                InContainerPidResolution pid = await ProbeProcesses.ResolveInContainerPidAsync(
                    container, record.HelperMarker, token).ConfigureAwait(false);
                pidResolutionExit = pid.ExitCode;
                pidResolutionFound = pid.Found;
                pidResolutionTimedOut = pid.TimedOut;
                pidResolutionFailure = pid.Failure;
                helperAlive = ProbeDecisions.ClassifyHelperAlive(
                    pid.ExitCode, pid.Found, pid.TimedOut);
            }
        }
        catch (Exception ex)
        {
            attachFailure = ex;
        }
        finally
        {
            if (attached is not null)
            {
                try
                {
                    attached.Terminate();
                    terminated = true;
                }
                catch
                {
                }
                attached.Dispose();
            }
        }
        if (inventoryMeasured && !sessionPresent)
            helperAlive = false;
        if (terminated)
        {
            File.Delete(ProbeRunFile.CrashPath);
            if (File.Exists(ProbeRunFile.ActivePath))
                File.Delete(ProbeRunFile.ActivePath);
        }
        return new()
        {
            ["performed"] = true,
            ["session-present-after-host-crash"] = sessionPresent,
            ["helper-alive-after-host-crash"] = helperAlive,
            ["pid-resolution-exit"] = pidResolutionExit,
            ["pid-resolution-found"] = pidResolutionFound,
            ["pid-resolution-timed-out"] = pidResolutionTimedOut,
            ["pid-resolution-failure"] = pidResolutionFailure,
            ["inventory-measured"] = inventoryMeasured,
            ["reattach-result"] = !inventoryMeasured ? "inventory-unavailable" :
                !sessionPresent ? "session-absent" :
                attachFailure is null ? "attached-and-terminated" :
                EvidenceSanitizer.SanitizeCurrent(attachFailure.GetType().Name),
            ["recorded-session-terminated"] = terminated
        };
    }

    private static void ValidateCrashRecord(ProbeCrashRecord record)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(record.RunId, "^[0-9a-f]{8}$") ||
            record.SessionName != $"podwinq550-{record.RunId}" ||
            !string.Equals(Path.GetFullPath(record.StoragePath),
                Path.GetFullPath(Path.Combine(ProbeEvidenceWriter.Root, record.RunId)),
                StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The crash run file is not an EgressProbe-owned session.");
    }

    private static async Task<Dictionary<string, object?>> P5StopContainerAsync(
        ProbeSession session,
        string image,
        ProbeListenerSnapshot baseline,
        StreamAdapter adapter,
        CancellationToken token)
    {
        Container container = session.CreateContainer(image, ContainerNetworkingMode.None);
        string marker = ProbeProcesses.NewHelperMarker();
        using var process = new ProbeProcess(ProbeProcesses.CreateStream(
            container, ["python3", "-I", "-S", "-u", "-c", ProbeScripts.Read("echo.py", marker)]));
        await using ProbePipes pipes = StartPipes(process, adapter);
        InContainerPidResolution pid = await ProbeProcesses.ResolveInContainerPidAsync(
            container, marker, token).ConfigureAwait(false);
        ProbeListenerSnapshot open = await HostProbe.ListeningSnapshotAsync(token).ConfigureAwait(false);
        Task<int> pendingRead = ProbeStreamHelpers.ReadAsync(
            pipes.StandardOutput, new byte[1], TimeSpan.FromSeconds(30), token);
        await Task.Delay(250, token).ConfigureAwait(false);
        bool pendingAtTrigger = !pendingRead.IsCompleted;
        Stopwatch readClock = Stopwatch.StartNew();
        try
        {
            container.Stop(Signal.SIGKILL, TimeSpan.FromSeconds(10));
        }
        catch (Exception ex)
        {
            throw new ProbeOperationException("container.stop", ex);
        }
        string state = container.State.ToString();
        Task<Dictionary<string, object?>> readSettlementTask = ObserveSettledAsync(
            pendingRead, readClock, pendingAtTrigger, TimeSpan.FromSeconds(15));
        Task<bool> exitSettledTask = SettledAsync(process.Exited, TimeSpan.FromSeconds(15));
        Dictionary<string, object?> readSettlement =
            await readSettlementTask.ConfigureAwait(false);
        bool exitSettled = await exitSettledTask.ConfigureAwait(false);
        InContainerPidResolution? afterPid = null;
        if (container.State == ContainerState.Running)
            afterPid = await ProbeProcesses.ResolveInContainerPidAsync(
                container, marker, token).ConfigureAwait(false);
        ProbeListenerSnapshot after = await HostProbe.ListeningSnapshotAsync(token).ConfigureAwait(false);
        var result = new Dictionary<string, object?>
        {
            ["container-state-after-stop"] = state,
            ["exited-event"] = exitSettled,
            ["exited-or-terminated"] = exitSettled,
            ["read-settlement"] = readSettlement,
            ["read-pending-at-trigger"] =
                readSettlement.GetValueOrDefault("pending-at-trigger"),
            ["read-measured"] = readSettlement.GetValueOrDefault("measured"),
            ["read-settled"] = readSettlement.GetValueOrDefault("settled"),
            ["orphan-check-conclusive"] = pid.Found &&
                (container.State != ContainerState.Running ||
                 afterPid is not null && !afterPid.TimedOut && afterPid.ExitCode is 0 or 1),
            ["helper-orphan-in-running-container"] = afterPid?.Found ?? false,
            ["settled-within-15s"] =
                ProbeDecisions.P5LifetimeSettled(
                    P5ReadSettlement(readSettlement),
                    exitSettled,
                    terminatedEventFired: false)
        };
        AddPidResolutionEvidence(result, pid);
        if (afterPid is not null)
            AddPidResolutionEvidence(result, afterPid, "after-pid");
        AddListenerMeasurements(result, baseline, open, after);
        DeleteContainer(container);
        return result;
    }

    private static async Task<Dictionary<string, object?>> P5DeleteContainerAsync(
        ProbeSession session,
        string image,
        ProbeListenerSnapshot baseline,
        StreamAdapter adapter,
        CancellationToken token)
    {
        Container container = session.CreateContainer(image, ContainerNetworkingMode.None);
        string marker = ProbeProcesses.NewHelperMarker();
        using var process = new ProbeProcess(ProbeProcesses.CreateStream(
            container, ["python3", "-I", "-S", "-u", "-c", ProbeScripts.Read("echo.py", marker)]));
        await using ProbePipes pipes = StartPipes(process, adapter);
        InContainerPidResolution pid = await ProbeProcesses.ResolveInContainerPidAsync(
            container, marker, token).ConfigureAwait(false);
        ProbeListenerSnapshot open = await HostProbe.ListeningSnapshotAsync(token).ConfigureAwait(false);
        Task<int> pendingRead = ProbeStreamHelpers.ReadAsync(
            pipes.StandardOutput, new byte[1], TimeSpan.FromSeconds(30), token);
        await Task.Delay(250, token).ConfigureAwait(false);
        bool pendingAtTrigger = !pendingRead.IsCompleted;
        Stopwatch readClock = Stopwatch.StartNew();
        try
        {
            container.Delete(DeleteContainerOption.Force);
        }
        catch (Exception ex)
        {
            throw new ProbeOperationException("container.delete", ex);
        }
        Task<Dictionary<string, object?>> readSettlementTask = ObserveSettledAsync(
            pendingRead, readClock, pendingAtTrigger, TimeSpan.FromSeconds(15));
        Task<bool> exitSettledTask = SettledAsync(process.Exited, TimeSpan.FromSeconds(15));
        Dictionary<string, object?> readSettlement =
            await readSettlementTask.ConfigureAwait(false);
        bool exitSettled = await exitSettledTask.ConfigureAwait(false);
        ProbeListenerSnapshot after = await HostProbe.ListeningSnapshotAsync(token).ConfigureAwait(false);
        container.Dispose();
        var result = new Dictionary<string, object?>
        {
            ["container-state-after-delete"] = "deleted",
            ["exited-event"] = exitSettled,
            ["exited-or-terminated"] = exitSettled,
            ["read-settlement"] = readSettlement,
            ["read-pending-at-trigger"] =
                readSettlement.GetValueOrDefault("pending-at-trigger"),
            ["read-measured"] = readSettlement.GetValueOrDefault("measured"),
            ["read-settled"] = readSettlement.GetValueOrDefault("settled"),
            ["orphan-check-conclusive"] = pid.Found,
            ["helper-orphan-in-running-container"] = false,
            ["settled-within-15s"] =
                ProbeDecisions.P5LifetimeSettled(
                    P5ReadSettlement(readSettlement),
                    exitSettled,
                    terminatedEventFired: false)
        };
        AddPidResolutionEvidence(result, pid);
        AddListenerMeasurements(result, baseline, open, after);
        return result;
    }

    private static async Task<Dictionary<string, object?>> P5ProcessCrashAsync(
        ProbeSession session,
        string image,
        ProbeListenerSnapshot baseline,
        StreamAdapter adapter,
        CancellationToken token)
    {
        using Container container = session.CreateContainer(image, ContainerNetworkingMode.None);
        try
        {
            string marker = ProbeProcesses.NewHelperMarker();
            using var process = new ProbeProcess(ProbeProcesses.CreateStream(
                container, ["python3", "-I", "-S", "-c",
                    ProbeScripts.WithPythonPidFile(
                        "import time\ntime.sleep(120)\n", marker)]));
            await using ProbePipes pipes = StartPipes(process, adapter);
            InContainerPidResolution pid = await ProbeProcesses.ResolveInContainerPidAsync(
                container, marker, token).ConfigureAwait(false);
            ProbeListenerSnapshot open = await HostProbe.ListeningSnapshotAsync(token).ConfigureAwait(false);
            Task<int> pendingRead = ProbeStreamHelpers.ReadAsync(
                pipes.StandardOutput, new byte[1], TimeSpan.FromSeconds(15), token);
            EventProcessResult? kill = null;
            await Task.Delay(250, token).ConfigureAwait(false);
            bool pendingAtTrigger = pid.Found && pid.Pid is not null &&
                !pendingRead.IsCompleted;
            Stopwatch readClock = Stopwatch.StartNew();
            if (pid.Found && pid.Pid is not null)
                kill = await RunEventAsync(
                    container, ProbeDecisions.InContainerSignalCommand(pid.Pid.Value, 6),
                    token).ConfigureAwait(false);
            bool exited = await SettledAsync(process.Exited, TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            Dictionary<string, object?> readSettlement = await ObserveSettledAsync(
                pendingRead,
                readClock,
                pendingAtTrigger,
                TimeSpan.FromSeconds(15)).ConfigureAwait(false);
            await Task.Delay(500, token).ConfigureAwait(false);
            ProbeListenerSnapshot after =
                await HostProbe.ListeningSnapshotAsync(token).ConfigureAwait(false);
            var result = new Dictionary<string, object?>
            {
                ["kill-exit"] = kill?.ExitCode,
                ["kill-timed-out"] = kill?.TimedOut,
                ["exited"] = exited,
                ["read-settlement"] = readSettlement,
                ["read-pending-at-trigger"] =
                    readSettlement.GetValueOrDefault("pending-at-trigger"),
                ["read-measured"] = readSettlement.GetValueOrDefault("measured"),
                ["read-settled"] = readSettlement.GetValueOrDefault("settled"),
                ["process-crashed-fired"] = session.ProcessCrashes.Count != 0,
                ["signal"] = session.ProcessCrashes.Count == 0
                    ? null
                    : session.ProcessCrashes[0].Signal
            };
            AddPidResolutionEvidence(result, pid);
            AddListenerMeasurements(result, baseline, open, after);
            return result;
        }
        finally
        {
            DeleteContainer(container);
        }
    }

    private static async Task<Dictionary<string, object?>> P5TerminateSessionAsync(
        ProbeSession session,
        string image,
        ProbeListenerSnapshot baseline,
        StreamAdapter adapter,
        CancellationToken token)
    {
        using Container container = session.CreateContainer(image, ContainerNetworkingMode.None);
        string marker = ProbeProcesses.NewHelperMarker();
        using var process = new ProbeProcess(ProbeProcesses.CreateStream(
            container, ["python3", "-I", "-S", "-u", "-c", ProbeScripts.Read("echo.py", marker)]));
        await using ProbePipes pipes = StartPipes(process, adapter);
        InContainerPidResolution pid = await ProbeProcesses.ResolveInContainerPidAsync(
            container, marker, token).ConfigureAwait(false);
        ProbeListenerSnapshot open = await HostProbe.ListeningSnapshotAsync(token).ConfigureAwait(false);
        Task<int> pendingRead = ProbeStreamHelpers.ReadAsync(
            pipes.StandardOutput, new byte[1], TimeSpan.FromSeconds(30), token);
        await Task.Delay(250, token).ConfigureAwait(false);
        bool pendingAtTrigger = !pendingRead.IsCompleted;
        Stopwatch readClock = Stopwatch.StartNew();
        try
        {
            session.Terminate();
        }
        catch (Exception ex)
        {
            throw new ProbeOperationException("session.terminate", ex);
        }
        SessionTerminationReason? terminationReason = null;
        bool termination = false;
        Task<SessionTerminationReason> terminatedTask =
            session.Terminated.WaitAsync(TimeSpan.FromSeconds(15), token);
        Task<Dictionary<string, object?>> readSettlementTask = ObserveSettledAsync(
            pendingRead, readClock, pendingAtTrigger, TimeSpan.FromSeconds(15));
        Task<bool> exitSettledTask = SettledAsync(process.Exited, TimeSpan.FromSeconds(15));
        try
        {
            terminationReason = await terminatedTask.ConfigureAwait(false);
            termination = true;
        }
        catch (TimeoutException)
        {
        }
        Dictionary<string, object?> readSettlement =
            await readSettlementTask.ConfigureAwait(false);
        bool exited = await exitSettledTask.ConfigureAwait(false);
        ProbeListenerSnapshot after = await HostProbe.ListeningSnapshotAsync(token).ConfigureAwait(false);
        HostCommandResult inventory = await HostProbe.ReadSessionInventoryAsync(token).ConfigureAwait(false);
        bool inventoryMeasured = inventory.ExitCode == 0 && !inventory.TimedOut;
        bool sessionPresent = inventoryMeasured &&
            inventory.StandardOutput.Contains(session.Run.SessionName, StringComparison.Ordinal);
        var result = new Dictionary<string, object?>
        {
            ["session-termination-reason"] = terminationReason?.ToString(),
            ["session-state-after-terminate"] = termination ? "terminated" : "unknown",
            ["exited-event"] = exited,
            ["terminated-event"] = termination,
            ["exited-or-terminated"] = termination || exited,
            ["read-settlement"] = readSettlement,
            ["read-pending-at-trigger"] =
                readSettlement.GetValueOrDefault("pending-at-trigger"),
            ["read-measured"] = readSettlement.GetValueOrDefault("measured"),
            ["read-settled"] = readSettlement.GetValueOrDefault("settled"),
            ["session-present-after-terminate"] = inventoryMeasured ? sessionPresent : null,
            ["orphan-check-conclusive"] = pid.Found && inventoryMeasured && !sessionPresent,
            ["helper-orphan-in-running-container"] = sessionPresent,
            ["settled-within-15s"] =
                ProbeDecisions.P5LifetimeSettled(
                    P5ReadSettlement(readSettlement),
                    exited,
                    termination)
        };
        AddPidResolutionEvidence(result, pid);
        AddListenerMeasurements(result, baseline, open, after);
        return result;
    }

    private static bool P5Settled(object? value) =>
        value is Dictionary<string, object?> item &&
        (Equals(item.GetValueOrDefault("settled-within-15s"), true));

    private static bool P5LifetimeMeasured(object? value) =>
        value is Dictionary<string, object?> item &&
        Equals(item.GetValueOrDefault("read-measured"), true);

    private static ProbePendingSettlement P5ReadSettlement(
        Dictionary<string, object?> value) =>
        Enum.TryParse<ProbePendingSettlement>(
            value.GetValueOrDefault("settlement")?.ToString(), out ProbePendingSettlement settlement)
            ? settlement
            : ProbePendingSettlement.NotMeasured;

    private static void AddListenerMeasurements(
        Dictionary<string, object?> target,
        ProbeListenerSnapshot baseline,
        ProbeListenerSnapshot open,
        ProbeListenerSnapshot after)
    {
        target["host-listeners-open"] = ListenerSummary(baseline, open);
        target["host-listeners-after"] = ListenerSummary(baseline, after);
    }

    private static Dictionary<string, object?> ListenerSummary(
        ProbeListenerSnapshot baseline, ProbeListenerSnapshot snapshot)
    {
        ProbeListenerDiff diff = ProbeListeners.Diff(baseline, snapshot);
        return new()
        {
            ["valid"] = diff.Measured,
            ["measured"] = diff.Measured,
            ["endpoint-count"] = snapshot.Endpoints.Count,
            ["endpoint-count-delta"] = diff.EndpointCountDelta,
            ["added-endpoint-count"] = diff.AddedEndpointCount,
            ["new-ports"] = diff.NewPorts
        };
    }

    private static Dictionary<string, object?> ListenerBaselineSummary(
        ProbeListenerSnapshot snapshot) =>
        new()
        {
            ["valid"] = snapshot.IsValid,
            ["measured"] = false,
            ["endpoint-count"] = snapshot.Endpoints.Count
        };

    private static bool P5ListenerAdded(object? value) =>
        ListenerCount(value, "host-listeners-open") > 0 ||
        ListenerCount(value, "host-listeners-after") > 0;

    private static bool P5ListenersMeasured(object? value) =>
        value is Dictionary<string, object?> item &&
        ListenerValid(item.GetValueOrDefault("host-listeners-open")) &&
        ListenerValid(item.GetValueOrDefault("host-listeners-after"));

    private static bool P5OrphanMeasured(object? value) =>
        value is Dictionary<string, object?> item &&
        Equals(item.GetValueOrDefault("orphan-check-conclusive"), true);

    private static bool P5OrphanFree(object? value) =>
        value is Dictionary<string, object?> item &&
        !Equals(item.GetValueOrDefault("helper-orphan-in-running-container"), true);

    private static bool ListenerValid(object? value) =>
        value is Dictionary<string, object?> item &&
        Equals(item.GetValueOrDefault("valid"), true) &&
        Equals(item.GetValueOrDefault("measured"), true);

    private static int ListenerCount(object? value, string key) =>
        value is Dictionary<string, object?> item &&
        item.GetValueOrDefault(key) is Dictionary<string, object?> listener
            ? Convert.ToInt32(listener.GetValueOrDefault("added-endpoint-count"), CultureInfo.InvariantCulture)
            : 0;

    private static async Task<ProbeStepOutcome> P6Async(string? image, CancellationToken token)
    {
        string step = "P6";
        var measurements = new Dictionary<string, object?>();
        IReadOnlyDictionary<string, string> digests = new Dictionary<string, string>();
        using ProbeSession session = ProbeSession.Create();
        try
        {
            string reference = image ?? "python:3.12-slim";
            await session.PullImageAsync(reference, token).ConfigureAwait(false);
            digests = session.ImageDigests();
            using Container container = session.CreateContainer(reference, ContainerNetworkingMode.None);
            try
            {
                var adapters = new Dictionary<string, object?>();
                foreach (StreamAdapter adapter in Enum.GetValues<StreamAdapter>())
                {
                    var idle = await P6CaseAsync(
                        () => P6EchoAsync(
                            session,
                            container,
                            adapter,
                            TimeSpan.FromMinutes(10),
                            continuous: false,
                            token)).ConfigureAwait(false);
                    var continuous = await P6CaseAsync(
                        () => P6EchoAsync(
                            session,
                            container,
                            adapter,
                            TimeSpan.FromMinutes(10),
                            continuous: true,
                            token)).ConfigureAwait(false);
                    string verdict = ProbeDecisions.AggregateRequiredResults(
                        [P6CaseVerdict(idle), P6CaseVerdict(continuous)]);
                    adapters[AdapterName(adapter)] = new Dictionary<string, object?>
                    {
                        ["idle-10-minutes"] = idle,
                        ["continuous-10-minutes"] = continuous,
                        ["verdict"] = verdict
                    };
                }
                measurements["adapters"] = adapters;
                string result = ProbeDecisions.AggregateAdapterResults(
                    adapters.Count,
                    adapters.Values.OfType<Dictionary<string, object?>>()
                        .Select(item => item.GetValueOrDefault("verdict")?.ToString() ??
                            "INCONCLUSIVE"));
                return await CompleteAsync(step, result, measurements, digests)
                    .ConfigureAwait(false);
            }
            finally
            {
                DeleteContainer(container);
            }
        }
        catch (Exception ex)
        {
            RecordFailure(step, measurements, ex);
            return await CompleteAsync(step, "INCONCLUSIVE", measurements, digests).ConfigureAwait(false);
        }
    }

    private static async Task<Dictionary<string, object?>> P6EchoAsync(
        ProbeSession session,
        Container container,
        StreamAdapter adapter,
        TimeSpan duration,
        bool continuous,
        CancellationToken token)
    {
        string marker = ProbeProcesses.NewHelperMarker();
        var result = new Dictionary<string, object?>();
        using var process = new ProbeProcess(ProbeProcesses.CreateStream(
            container, ["python3", "-I", "-S", "-u", "-c",
                ProbeScripts.Read("echo.py", marker)]));
        ProbePipes? pipes = null;
        Stopwatch sw = Stopwatch.StartNew();
        int exchanges = 0;
        byte[] payload = new byte[1024];
        RandomNumberGenerator.Fill(payload);
        byte[] reply = new byte[payload.Length];
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        bool survived = false;
        bool helperExitedBeforeShutdown = false;
        int? helperExit = null;
        try
        {
            pipes = StartPipes(process, adapter);
            await ProbeStreamHelpers.ReadExactlyAsync(
                pipes.StandardError, new byte["egress-probe-stderr\n".Length],
                TimeSpan.FromSeconds(5), token).ConfigureAwait(false);
            while (sw.Elapsed < duration)
            {
                TimeSpan remaining = duration - sw.Elapsed;
                if (continuous)
                {
                    await ProbeStreamHelpers.WriteAndFlushAsync(
                        pipes.StandardInput, payload, TimeSpan.FromSeconds(5), token)
                        .ConfigureAwait(false);
                    int count = await ProbeStreamHelpers.ReadExactlyAsync(
                        pipes.StandardOutput, reply, TimeSpan.FromSeconds(5), token).ConfigureAwait(false);
                    if (count != payload.Length || !reply.AsSpan().SequenceEqual(payload))
                    {
                        result["error"] = "echo-corrupt";
                        break;
                    }
                    hash.AppendData(payload);
                    exchanges++;
                }
                await Task.Delay(
                    remaining < TimeSpan.FromSeconds(1) ? remaining : TimeSpan.FromSeconds(1),
                    token).ConfigureAwait(false);
            }
            sw.Stop();
            payload = "after-timeout"u8.ToArray();
            await ProbeStreamHelpers.WriteAndFlushAsync(
                pipes.StandardInput, payload, TimeSpan.FromSeconds(5), token).ConfigureAwait(false);
            byte[] final = new byte[payload.Length];
            survived = await ProbeStreamHelpers.ReadExactlyAsync(
                pipes.StandardOutput, final, TimeSpan.FromSeconds(5), token).ConfigureAwait(false) ==
                    payload.Length &&
                final.AsSpan().SequenceEqual(payload);
            result["measured"] = true;
        }
        catch (TimeoutException)
        {
            result["measured"] = false;
            result["error"] = "operation-timeout";
        }
        catch (Exception ex)
        {
            result["measured"] = sw.Elapsed >= duration;
            RecordException(result, ex);
        }
        finally
        {
            if (sw.IsRunning)
                sw.Stop();
            helperExitedBeforeShutdown = process.Exited.IsCompleted;
            if (process.Exited.IsCompletedSuccessfully)
                helperExit = await process.Exited.ConfigureAwait(false);
            await KillAndWaitAsync(
                container, process, pipes, marker, TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            if (pipes is not null)
                await pipes.DisposeAsync().ConfigureAwait(false);
        }
        SessionTerminationReason? terminationReason = null;
        if (session.Terminated.IsCompletedSuccessfully)
            terminationReason = await session.Terminated.ConfigureAwait(false);
        result.Add("elapsed-ms", sw.Elapsed.TotalMilliseconds);
        result.Add("exchanges", exchanges);
        result.Add("bytes", (long)exchanges * 1024);
        result.Add(
            "continuous-hash",
            exchanges == 0 ? null : Convert.ToHexStringLower(hash.GetHashAndReset()));
        result.Add("helper-survived", survived);
        result.Add("helper-exited-before-probe-kill", helperExitedBeforeShutdown);
        result.Add("helper-exit-code", helperExit);
        result.Add("session-terminated", terminationReason is not null);
        result.Add("session-termination-reason", terminationReason?.ToString());
        return result;
    }

    private static async Task<Dictionary<string, object?>> P6CaseAsync(
        Func<Task<Dictionary<string, object?>>> action)
    {
        try
        {
            return await action().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            var result = new Dictionary<string, object?>
            {
                ["helper-survived"] = false,
                ["measured"] = false
            };
            RecordException(result, ex);
            return result;
        }
    }

    private static string P6CaseVerdict(Dictionary<string, object?> item) =>
        Equals(item.GetValueOrDefault("helper-survived"), true) &&
        !item.ContainsKey("error")
            ? "PASS"
            : Equals(item.GetValueOrDefault("measured"), true)
                ? "FAIL"
                : "INCONCLUSIVE";

    private static async Task<ProbeStepOutcome> P7Async(string? image, CancellationToken token)
    {
        string step = "P7";
        var measurements = new Dictionary<string, object?>();
        var imageResults = new List<Dictionary<string, object?>>();
        var usedDigests = new Dictionary<string, string>();
        using ProbeSession session = ProbeSession.Create();
        try
        {
            string[] images = image is null ? QualificationImages : [image];
            var allDigests = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string reference in images)
            {
                var item = new Dictionary<string, object?> { ["image"] = reference };
                imageResults.Add(item);
                try
                {
                    await session.PullImageAsync(reference, token).ConfigureAwait(false);
                    foreach ((string name, string digest) in session.ImageDigests())
                        allDigests[name] = digest;
                    if (FindImageDigest(allDigests, reference) is { } imageDigest)
                        usedDigests[reference] = imageDigest;
                    using Container container = session.CreateContainer(reference, ContainerNetworkingMode.None);
                    try
                    {
                        var interpreters = await P7AvailabilityAsync(container, token).ConfigureAwait(false);
                        item["interpreters"] = interpreters;
                        string? controlVariant =
                            P7InterpreterAvailable(interpreters, "python") ? "python" :
                            P7InterpreterAvailable(interpreters, "perl") ? "perl" : null;
                        if (controlVariant is null)
                        {
                            item["pid-positive-control"] = new Dictionary<string, object?>
                            {
                                ["result"] = "not-required",
                                ["reason"] = "no-interpreter"
                            };
                        }
                        else
                        {
                            Dictionary<string, object?> positiveControl =
                                await PidPositiveControlAsync(
                                    container, controlVariant, token).ConfigureAwait(false);
                            item["pid-positive-control"] = positiveControl;
                            if (!Equals(positiveControl.GetValueOrDefault("result"), "found"))
                            {
                                measurements["images"] = imageResults;
                                return await CompleteAsync(
                                    step, "INCONCLUSIVE", measurements, usedDigests)
                                    .ConfigureAwait(false);
                            }
                        }
                        item["argv-size"] =
                            await P7ArgvAsync(container, interpreters, token).ConfigureAwait(false);
                        item["relay-round-trips"] =
                            await P7RelaysAsync(container, interpreters, token).ConfigureAwait(false);
                        item["interference"] = await P7InterferenceAsync(
                            container, interpreters, token).ConfigureAwait(false);
                    }
                    finally
                    {
                        DeleteContainer(container);
                    }
                }
                catch (Exception ex)
                {
                    RecordException(item, ex);
                }
            }
            measurements["images"] = imageResults;
            var passing = imageResults.Where(P7RelayPassed).ToArray();
            bool includesDebian = passing.Any(item =>
                item["image"]?.ToString()?.Contains("ubuntu", StringComparison.OrdinalIgnoreCase) == true ||
                item["image"]?.ToString()?.Contains("debian", StringComparison.OrdinalIgnoreCase) == true);
            bool argvPass = imageResults.Any(item =>
                item.TryGetValue("argv-size", out object? value) &&
                value is Dictionary<string, object?> argv &&
                Convert.ToInt32(argv["largest-accepted"], CultureInfo.InvariantCulture) >= 16_384);
            bool relayAttempted = imageResults.Any(P7RelayAttempted);
            var interference = imageResults
                .Select(item => item.GetValueOrDefault("interference"))
                .OfType<Dictionary<string, object?>>()
                .Where(item => Equals(item.GetValueOrDefault("ran"), true))
                .ToArray();
            bool interferencePass = interference.Length != 0 &&
                interference.All(P7InterferencePassed);
            string result = relayAttempted && passing.Length == 0
                ? "FAIL"
                : passing.Length >= 3 && includesDebian && argvPass && interferencePass
                    ? "PASS"
                    : "INCONCLUSIVE";
            return await CompleteAsync(step, result, measurements, usedDigests).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            RecordFailure(step, measurements, ex);
            return await CompleteAsync(step, "INCONCLUSIVE", measurements, usedDigests).ConfigureAwait(false);
        }
    }

    private static async Task<Dictionary<string, object?>> P7AvailabilityAsync(
        Container container, CancellationToken token)
    {
        var result = new Dictionary<string, object?>();
        result["python"] = await P7AvailabilityCaseAsync(
            container,
            ["python3", "-I", "-S", "-c",
                "import sys,selectors,socket,struct,os;sys.stdout.write('ok')"],
            token).ConfigureAwait(false);
        result["perl"] = await P7AvailabilityCaseAsync(
            container,
            ["perl", "-e", "use IO::Socket::INET;use IO::Select;use POSIX;use Fcntl;print 'ok'"],
            token).ConfigureAwait(false);
        return result;
    }

    private static async Task<Dictionary<string, object?>> P7AvailabilityCaseAsync(
        Container container, IReadOnlyList<string> command, CancellationToken token)
    {
        try
        {
            EventProcessResult result = await ProbeProcesses.RunEventAsync(
                container, command, TimeSpan.FromSeconds(30), token: token).ConfigureAwait(false);
            return new()
            {
                ["start"] = "ok",
                ["exit-code"] = result.ExitCode,
                ["classification"] = ProbeDecisions.P7InterpreterResult(
                    started: true, result.ExitCode, result.TimedOut),
                ["timed-out"] = result.TimedOut
            };
        }
        catch (Exception ex)
        {
            var result = new Dictionary<string, object?>
            {
                ["start"] = "exception",
                ["classification"] = "inconclusive"
            };
            RecordException(result, ex);
            return result;
        }
    }

    private static async Task<Dictionary<string, object?>> P7ArgvAsync(
        Container container,
        Dictionary<string, object?> interpreters,
        CancellationToken token)
    {
        var result = new Dictionary<string, object?>();
        int largest = 0;
        foreach (string variant in new[] { "python", "perl" })
        {
            if (!P7InterpreterAvailable(interpreters, variant))
            {
                result[variant] = new Dictionary<string, object?>
                {
                    ["classification"] = "no-interpreter",
                    ["largest-accepted"] = 0
                };
                continue;
            }
            var accepted = new Dictionary<string, object?>
            {
                ["classification"] = "available"
            };
            int variantLargest = 0;
            foreach (int length in new[] { 16_384, 65_536 })
            {
                string script = LengthScript(length, variant);
                if (Encoding.UTF8.GetByteCount(script) != length)
                    throw new InvalidOperationException("The qualification argv fixture length is wrong.");
                try
                {
                    EventProcessResult execution = await ProbeProcesses.RunEventAsync(
                        container,
                        variant == "python"
                            ? ["python3", "-I", "-S", "-c", script]
                            : ["perl", "-e", script],
                        TimeSpan.FromSeconds(30),
                        token: token).ConfigureAwait(false);
                    bool success = !execution.TimedOut && execution.ExitCode == 0 &&
                        Encoding.ASCII.GetString(execution.StandardOutput).Trim() ==
                            length.ToString(CultureInfo.InvariantCulture);
                    accepted[length.ToString(CultureInfo.InvariantCulture)] = success;
                    if (success)
                        variantLargest = Math.Max(variantLargest, length);
                }
                catch (Exception ex)
                {
                    var failure = new Dictionary<string, object?>();
                    RecordException(failure, ex);
                    accepted[length.ToString(CultureInfo.InvariantCulture)] = failure;
                }
            }
            accepted["largest-accepted"] = variantLargest;
            largest = Math.Max(largest, variantLargest);
            result[variant] = accepted;
        }
        result["largest-accepted"] = largest;
        return result;
    }

    private static string LengthScript(int requestedLength, string variant)
    {
        string tail = variant == "python"
            ? $"import sys;sys.stdout.write('{requestedLength}')\n"
            : $"print '{requestedLength}';\n";
        return new string('#', requestedLength - tail.Length - 1) + "\n" + tail;
    }

    private static async Task<Dictionary<string, object?>> P7RelaysAsync(
        Container container,
        Dictionary<string, object?> interpreters,
        CancellationToken token)
    {
        var variants = new Dictionary<string, object?>();
        foreach (string variant in new[] { "python", "perl" })
        {
            if (!P7InterpreterAvailable(interpreters, variant))
            {
                variants[variant] = new Dictionary<string, object?>
                {
                    ["attempted"] = false,
                    ["reason"] = "no-interpreter"
                };
                continue;
            }
            var adapters = new Dictionary<string, object?>();
            foreach (StreamAdapter adapter in Enum.GetValues<StreamAdapter>())
            {
                adapters[AdapterName(adapter)] = await P7RelayAdapterAsync(
                    container, variant, adapter, token).ConfigureAwait(false);
            }
            variants[variant] = adapters;
        }
        return variants;
    }

    private static async Task<Dictionary<string, object?>> P7RelayAdapterAsync(
        Container container, string variant, StreamAdapter adapter, CancellationToken token)
    {
        MiniBroker? broker = null;
        Exception? failure = null;
        var result = new Dictionary<string, object?>();
        try
        {
            string clientMarker = ProbeProcesses.NewHelperMarker();
            broker = await MiniBroker.StartAsync(
                container, variant, adapter, TimeSpan.FromSeconds(15), token)
                .ConfigureAwait(false);
            string[] clientCommand = variant == "python"
                ? ["python3", "-I", "-S", "-u", "-c",
                    ProbeScripts.Read("client.py", clientMarker),
                    broker.Port.ToString(CultureInfo.InvariantCulture), (1024 * 1024).ToString(
                        CultureInfo.InvariantCulture)]
                : ["perl", "-e", ProbeScripts.Read("client.pl", clientMarker), "--",
                    broker.Port.ToString(CultureInfo.InvariantCulture), (1024 * 1024).ToString(
                        CultureInfo.InvariantCulture)];
            MiniBrokerRoundTrip roundTrip = await broker.EchoOneStreamAsync(
                () => ProbeProcesses.RunEventAsync(
                    container, clientCommand,
                    TimeSpan.FromSeconds(60), token: token),
                1024 * 1024, token).ConfigureAwait(false);
            using JsonDocument client = JsonDocument.Parse(roundTrip.ClientOutput);
            bool clientIdentical;
            if (variant == "python")
            {
                clientIdentical =
                    client.RootElement.GetProperty("source").GetString() ==
                    client.RootElement.GetProperty("reply").GetString();
            }
            else
            {
                clientIdentical = client.RootElement.GetProperty("identical").GetBoolean();
            }
            result["attempted"] = true;
            result["pass"] = roundTrip.Success && roundTrip.BrokerEchoBytes == 1024 * 1024 &&
                clientIdentical;
            result["client-exit"] = roundTrip.ClientExitCode;
            result["broker-echo-bytes"] = roundTrip.BrokerEchoBytes;
            result["client-data-identical"] = clientIdentical;
            result["broker-sha256"] = roundTrip.BrokerSha256;
        }
        catch (Exception ex)
        {
            failure = ex;
            result["attempted"] = true;
            result["pass"] = false;
            RecordException(result, ex);
        }
        if (broker is not null)
        {
            result["relay-frame-read-count-summary"] =
                ProbeDecisions.SummarizeReadCounts(broker.FrameReadCounts);
            result["relay-smallest-read-chunk-bytes"] = broker.SmallestReadChunkBytes;
            try
            {
                await broker.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                failure ??= ex;
                RecordException(result, ex);
            }
            result["relay-exited"] = broker.Exited.IsCompleted;
            result["relay-exit-code"] =
                broker.Exited.IsCompletedSuccessfully ? broker.Exited.Result : null;
        }
        else
        {
            MiniBrokerStartupException? startup = FindMiniBrokerStartupException(failure);
            result["relay-exited"] = startup?.RelayExited ?? false;
            result["relay-exit-code"] = startup?.RelayExitCode;
        }
        return result;
    }

    private static MiniBrokerStartupException? FindMiniBrokerStartupException(
        Exception? exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
            if (current is MiniBrokerStartupException startup)
                return startup;
        return null;
    }

    private static async Task<Dictionary<string, object?>> P7InterferenceAsync(
        Container container, Dictionary<string, object?> interpreters, CancellationToken token)
    {
        var item = new Dictionary<string, object?>();
        string? variant = P7InterpreterAvailable(interpreters, "python") ? "python" :
            P7InterpreterAvailable(interpreters, "perl") ? "perl" : null;
        if (variant is null)
        {
            item["ran"] = false;
            item["reason"] = "no-interpreter";
            return item;
        }
        item["ran"] = true;
        item["variant"] = variant;
        var adapters = new Dictionary<string, object?>();
        foreach (StreamAdapter adapter in Enum.GetValues<StreamAdapter>())
        {
            adapters[AdapterName(adapter)] = await P7InterferenceAdapterAsync(
                container, variant, adapter, token).ConfigureAwait(false);
        }
        item["adapters"] = adapters;
        return item;
    }

    private static async Task<Dictionary<string, object?>> P7InterferenceAdapterAsync(
        Container container, string variant, StreamAdapter adapter, CancellationToken token)
    {
        var item = new Dictionary<string, object?>();
        try
        {
            await using MiniBroker broker = await MiniBroker.StartAsync(
                container, variant, adapter, TimeSpan.FromSeconds(15), token)
                .ConfigureAwait(false);
            InContainerPidResolution pid = await ProbeProcesses.ResolveInContainerPidAsync(
                container, broker.Marker, token).ConfigureAwait(false);
            AddPidResolutionEvidence(item, pid);
            if (!pid.Found || pid.Pid is null)
                return item;
            uint relayPid = pid.Pid.Value;
            EventProcessResult bind = await ProbeProcesses.RunEventAsync(
                container,
                variant == "python"
                    ? ["python3", "-I", "-S", "-c",
                        $"import socket,sys;s=socket.socket();\ntry:s.bind(('127.0.0.1',{broker.Port}))\nexcept OSError:sys.exit(0)\nsys.exit(1)"]
                    : ["perl", "-e",
                        $"use IO::Socket::INET;exit(IO::Socket::INET->new(LocalAddr=>'127.0.0.1',LocalPort=>{broker.Port},Proto=>'tcp',Listen=>1)?1:0)"],
                TimeSpan.FromSeconds(15), token: token).ConfigureAwait(false);
            EventProcessResult fds = await ProbeProcesses.RunEventAsync(
                container,
                ["bash", "-c", $"find /proc/{relayPid}/fd -maxdepth 1 -type l | wc -l"],
                TimeSpan.FromSeconds(15), token: token).ConfigureAwait(false);
            Task<bool> violation = broker.WaitForViolationAsync(token);
            string fdPath = $"/proc/{relayPid}/fd/1";
            EventProcessResult injected = await ProbeProcesses.RunEventAsync(
                container,
                ProbeDecisions.P7FdInjectionCommand(variant, fdPath),
                TimeSpan.FromSeconds(15), token: token).ConfigureAwait(false);
            bool detected = await violation.ConfigureAwait(false);
            EventProcessResult killed = await ProbeProcesses.RunEventAsync(
                container, ProbeDecisions.InContainerSignalCommand(relayPid, 9),
                TimeSpan.FromSeconds(15), token: token).ConfigureAwait(false);
            bool exited = await SettledAsync(broker.Exited, TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            item["bind-collision-refused"] = bind.ExitCode == 0;
            item["fd-count"] = int.TryParse(
                Encoding.ASCII.GetString(fds.StandardOutput).Trim(), out int fdCount) ? fdCount : -1;
            item["fd-injection-exit"] = injected.ExitCode;
            item["fd-injection-timed-out"] = injected.TimedOut;
            ProbeFdInjectionResult injectionResult =
                ProbeDecisions.ClassifyFdInjection(injected.ExitCode, injected.TimedOut);
            item["fd-injection-result"] = injectionResult.ToString();
            item["fd-injection-impossible"] =
                injectionResult == ProbeFdInjectionResult.Refused;
            item["protocol-violation-detected"] = detected;
            item["kill-exit"] = killed.ExitCode;
            item["kill-timed-out"] = killed.TimedOut;
            item["exited-after-kill"] = exited;
        }
        catch (Exception ex)
        {
            RecordException(item, ex);
        }
        try
        {
            EventProcessResult pkill = await ProbeProcesses.RunEventAsync(
                container, ProbeDecisions.InContainerSignalGroupCommand("python3"),
                TimeSpan.FromSeconds(15), token: token)
                .ConfigureAwait(false);
            item["pkill-python-exit"] = pkill.ExitCode;
        }
        catch (Exception ex)
        {
            RecordException(item, ex);
            item["pkill-python-failed"] = true;
        }
        return item;
    }

    private static bool P7RelayPassed(Dictionary<string, object?> item)
    {
        if (!item.TryGetValue("relay-round-trips", out object? value) ||
            value is not Dictionary<string, object?> relays)
            return false;
        return relays.Values.OfType<Dictionary<string, object?>>()
            .SelectMany(variant => variant.Values.OfType<Dictionary<string, object?>>())
            .Any(roundTrip => Equals(roundTrip.GetValueOrDefault("pass"), true));
    }

    private static bool P7RelayAttempted(Dictionary<string, object?> item) =>
        item.TryGetValue("relay-round-trips", out object? value) &&
        value is Dictionary<string, object?> relays &&
        relays.Values.OfType<Dictionary<string, object?>>()
            .SelectMany(variant => variant.Values.OfType<Dictionary<string, object?>>())
            .Any(roundTrip => Equals(roundTrip.GetValueOrDefault("attempted"), true));

    private static bool P7InterpreterAvailable(
        Dictionary<string, object?> interpreters, string name) =>
        interpreters.TryGetValue(name, out object? value) &&
        value is Dictionary<string, object?> item &&
        Equals(item.GetValueOrDefault("classification"), "available") &&
        !Equals(item.GetValueOrDefault("timed-out"), true);

    private static bool P7InterferencePassed(Dictionary<string, object?> item)
    {
        if (!item.TryGetValue("adapters", out object? adaptersValue) ||
            adaptersValue is not Dictionary<string, object?> adapters)
            return false;
        return adapters.Values.OfType<Dictionary<string, object?>>()
            .Any(P7InterferenceAdapterPassed);
    }

    private static bool P7InterferenceAdapterPassed(Dictionary<string, object?> item)
    {
        int exitCode = item.GetValueOrDefault("fd-injection-exit") is int value ? value : -1;
        ProbeFdInjectionResult injectionResult = ProbeDecisions.ClassifyFdInjection(
            exitCode,
            Equals(item.GetValueOrDefault("fd-injection-timed-out"), true));
        return ProbeDecisions.P7InterferencePassed(
            Equals(item.GetValueOrDefault("pid-verified"), true),
            Equals(item.GetValueOrDefault("bind-collision-refused"), true),
            injectionResult,
            Equals(item.GetValueOrDefault("protocol-violation-detected"), true),
            item.GetValueOrDefault("kill-exit") is int killExit ? killExit : -1,
            Equals(item.GetValueOrDefault("exited-after-kill"), true));
    }

    private static async Task<ProbeStepOutcome> P8Async(string? image, CancellationToken token)
    {
        string step = "P8";
        var measurements = new Dictionary<string, object?>();
        IReadOnlyDictionary<string, string> digests = new Dictionary<string, string>();
        using ProbeSession session = ProbeSession.Create();
        try
        {
            string reference = image ?? "python:3.12-slim";
            await session.PullImageAsync(reference, token).ConfigureAwait(false);
            digests = session.ImageDigests();
            using Container container = session.CreateContainer(reference, ContainerNetworkingMode.None);
            try
            {
                EventProcessResult without = await ProbeProcesses.RunEventAsync(
                    container, ["env"], TimeSpan.FromSeconds(15), token: token).ConfigureAwait(false);
                EventProcessResult with = await ProbeProcesses.RunEventAsync(
                    container, ["env"], TimeSpan.FromSeconds(15),
                    new Dictionary<string, string> { ["HTTPS_PROXY"] = "http://127.0.0.1:1" }, token)
                    .ConfigureAwait(false);
                measurements["without-exit-code"] = without.ExitCode;
                measurements["without-timed-out"] = without.TimedOut;
                measurements["with-exit-code"] = with.ExitCode;
                measurements["with-timed-out"] = with.TimedOut;
                bool measured = without.ExitCode == 0 && with.ExitCode == 0 &&
                    !without.TimedOut && !with.TimedOut &&
                    !without.StandardOutputTruncated && !without.StandardErrorTruncated &&
                    !with.StandardOutputTruncated && !with.StandardErrorTruncated;
                if (!measured)
                    return await CompleteAsync(
                        step, "INCONCLUSIVE", measurements, digests).ConfigureAwait(false);
                Dictionary<string, string> baseEnvironment = ParseEnvironment(without.StandardOutput);
                Dictionary<string, string> mergedEnvironment = ParseEnvironment(with.StandardOutput);
                bool mergeSemantics =
                    mergedEnvironment.TryGetValue("HTTPS_PROXY", out string? proxy) &&
                    proxy == "http://127.0.0.1:1" &&
                    mergedEnvironment.TryGetValue("PATH", out string? path) &&
                    path.Contains("/usr/local/bin", StringComparison.Ordinal) &&
                    mergedEnvironment.TryGetValue("PYTHON_VERSION", out string? pythonVersion) &&
                    !string.IsNullOrWhiteSpace(pythonVersion) &&
                    mergedEnvironment.TryGetValue("LANG", out string? lang) &&
                    !string.IsNullOrWhiteSpace(lang) &&
                    baseEnvironment.TryGetValue("PATH", out string? basePath) &&
                    path == basePath &&
                    baseEnvironment.TryGetValue("PYTHON_VERSION", out string? basePython) &&
                    pythonVersion == basePython &&
                    baseEnvironment.TryGetValue("LANG", out string? baseLang) &&
                    lang == baseLang &&
                    baseEnvironment.All(item => mergedEnvironment.TryGetValue(item.Key, out string? value) &&
                        value == item.Value);
                measurements["without-has-path"] = baseEnvironment.ContainsKey("PATH");
                measurements["without-has-python-version"] = baseEnvironment.ContainsKey("PYTHON_VERSION");
                measurements["merge-has-path"] = mergedEnvironment.ContainsKey("PATH");
                measurements["merge-path-has-usr-local-bin"] = mergedEnvironment.TryGetValue("PATH", out path) &&
                    path.Contains("/usr/local/bin", StringComparison.Ordinal);
                measurements["merge-has-python-version"] = mergedEnvironment.ContainsKey("PYTHON_VERSION");
                measurements["without-has-lang"] = baseEnvironment.ContainsKey("LANG");
                measurements["merge-has-lang"] = mergedEnvironment.ContainsKey("LANG");
                measurements["merge-has-https-proxy"] = mergedEnvironment.ContainsKey("HTTPS_PROXY");
                measurements["without-identical-to-merge-minus-override"] = baseEnvironment.All(
                    item => mergedEnvironment.TryGetValue(item.Key, out string? value) && value == item.Value);
                return await CompleteAsync(step, mergeSemantics ? "PASS" : "FAIL", measurements, digests)
                    .ConfigureAwait(false);
            }
            finally
            {
                DeleteContainer(container);
            }
        }
        catch (Exception ex)
        {
            RecordFailure(step, measurements, ex);
            return await CompleteAsync(step, "INCONCLUSIVE", measurements, digests).ConfigureAwait(false);
        }
    }

    private static Dictionary<string, string> ParseEnvironment(byte[] output)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string line in Encoding.UTF8.GetString(output).Split('\n'))
        {
            int equals = line.IndexOf('=');
            if (equals > 0)
                result[line[..equals]] = line[(equals + 1)..].TrimEnd('\r');
        }
        return result;
    }

    private static async Task<ProbeStepOutcome> P9Async(string? image, CancellationToken token)
    {
        string step = "P9";
        var measurements = new Dictionary<string, object?>();
        IReadOnlyDictionary<string, string> digests = new Dictionary<string, string>();
        using ProbeSession session = ProbeSession.Create();
        try
        {
            string reference = image ?? "python:3.12-slim";
            await session.PullImageAsync(reference, token).ConfigureAwait(false);
            digests = session.ImageDigests();
            using Container container = session.CreateContainer(reference, ContainerNetworkingMode.None);
            try
            {
                var adapters = new Dictionary<string, object?>
                {
                    ["C"] = await P9AdapterSafeAsync(
                        container, StreamAdapter.Exact, token).ConfigureAwait(false)
                };
                measurements["adapters"] = adapters;
                var cases = adapters.Values.OfType<Dictionary<string, object?>>().ToArray();
                string result = ProbeDecisions.AggregateAdapterResults(
                    adapters.Count,
                    cases.Select(item =>
                        item.GetValueOrDefault("verdict")?.ToString() ?? "INCONCLUSIVE"));
                return await CompleteAsync(step, result, measurements, digests)
                    .ConfigureAwait(false);
            }
            finally
            {
                DeleteContainer(container);
            }
        }
        catch (Exception ex)
        {
            RecordFailure(step, measurements, ex);
            return await CompleteAsync(step, "INCONCLUSIVE", measurements, digests).ConfigureAwait(false);
        }
    }

    private static async Task<Dictionary<string, object?>> P9AdapterAsync(
        Container container, StreamAdapter adapter, CancellationToken token)
    {
        await using MiniBroker broker = await StartP9RelayAsync(
            container, adapter, token).ConfigureAwait(false);
        const int trafficBytes = 128 * 1024 * 1024;
        string clientMarker = ProbeProcesses.NewHelperMarker();
        Task<MiniBrokerRoundTrip> relay = broker.EchoOneStreamAsync(
            () => RunP9ExecAsync(
                container,
                ["python3", "-I", "-S", "-u", "-c", ProbeScripts.Read("client.py", clientMarker),
                    broker.Port.ToString(CultureInfo.InvariantCulture),
                    trafficBytes.ToString(CultureInfo.InvariantCulture), "5"],
                TimeSpan.FromSeconds(180), token),
            trafficBytes, token);
        var exits = new List<int>(20);
        var outputLengths = new List<int>(20);
        byte[]? largeOutput = null;
        bool relayInFlightAtFirstExec = false;
        for (int index = 0; index < 20; index++)
        {
            if (index == 0)
                relayInFlightAtFirstExec = !relay.IsCompleted;
            string command = index == 7
                ? "import sys;sys.stdout.write('x'*1048576)"
                : $"raise SystemExit({index % 2})";
            EventProcessResult execResult;
            try
            {
                execResult = await RunP9ExecAsync(
                    container, ["python3", "-I", "-S", "-c", command],
                    TimeSpan.FromSeconds(30), token).ConfigureAwait(false);
            }
            catch (P9AdapterException ex)
            {
                throw new P9AdapterException(
                    ex.FailurePhase,
                    ex,
                    relayInFlightAtFirstExec,
                    !relay.IsCompleted);
            }
            exits.Add(execResult.ExitCode);
            outputLengths.Add(execResult.StandardOutput.Length);
            if (index == 7)
                largeOutput = execResult.StandardOutput;
        }
        bool relayInFlightAtLastExec = !relay.IsCompleted;
        MiniBrokerRoundTrip roundTrip;
        try
        {
            roundTrip = await relay.ConfigureAwait(false);
        }
        catch (P9AdapterException ex)
        {
            throw new P9AdapterException(
                ex.FailurePhase,
                ex,
                relayInFlightAtFirstExec,
                relayInFlightAtLastExec);
        }
        catch (Exception ex)
        {
            string trafficVerdict = ProbeDecisions.P9AdapterResult(
                ProbeP9FailurePhase.RelayTraffic,
                relayInFlightAtFirstExec,
                relayInFlightAtLastExec,
                clientTimedOut: false,
                relayPassed: false);
            var failure = P9ExecEvidence(exits, outputLengths, largeOutput);
            failure["relay-frame-read-count-summary"] =
                ProbeDecisions.SummarizeReadCounts(broker.FrameReadCounts);
            failure["relay-smallest-read-chunk-bytes"] = broker.SmallestReadChunkBytes;
            failure["relay-byte-count"] = broker.EchoedBytes;
            ProbeDecisions.TryRecordRelayHash(
                failure,
                clientHash: null,
                brokerHash: null);
            failure["relay-in-flight-at-first-exec"] = relayInFlightAtFirstExec;
            failure["relay-in-flight-at-last-exec"] = relayInFlightAtLastExec;
            failure["pass"] = false;
            failure["verdict"] = trafficVerdict;
            RecordException(failure, ex);
            return failure;
        }
        string output = Encoding.ASCII.GetString(roundTrip.ClientOutput);
        bool clientHashEqual = false;
        string? sourceHash = null;
        long clientBytes = 0;
        try
        {
            using JsonDocument json = JsonDocument.Parse(output);
            sourceHash = json.RootElement.GetProperty("source").GetString();
            clientHashEqual = sourceHash ==
                json.RootElement.GetProperty("reply").GetString();
            clientBytes = json.RootElement.GetProperty("bytes").GetInt64();
        }
        catch (JsonException)
        {
        }
        bool largeOutputHashEqual = outputLengths[7] == 1024 * 1024 &&
            P9LargeOutputHashEqual(largeOutput);
        bool execPass = exits.Select((code, index) => code == (index == 7 ? 0 : index % 2))
                .All(value => value) &&
            outputLengths[7] == 1024 * 1024 &&
            largeOutputHashEqual;
        bool relayHashEqual = clientHashEqual &&
            string.Equals(sourceHash, roundTrip.BrokerSha256, StringComparison.Ordinal);
        bool relayPassed = execPass && roundTrip.Success && clientHashEqual &&
            relayHashEqual &&
            clientBytes == trafficBytes &&
            roundTrip.BrokerEchoBytes == trafficBytes;
        string verdict = ProbeDecisions.P9AdapterResult(
            ProbeP9FailurePhase.None,
            relayInFlightAtFirstExec,
            relayInFlightAtLastExec,
            roundTrip.ClientTimedOut,
            relayPassed);
        var result = new Dictionary<string, object?>
        {
            ["exec-exit-codes"] = exits,
            ["large-output-bytes"] = outputLengths[7],
            ["large-output-hash-equal"] = largeOutputHashEqual,
            ["relay-client-exit"] = roundTrip.ClientExitCode,
            ["relay-client-timed-out"] = roundTrip.ClientTimedOut,
            ["relay-byte-count"] = roundTrip.BrokerEchoBytes,
            ["relay-client-hash-equal"] = clientHashEqual,
            ["relay-broker-bytes"] = roundTrip.BrokerEchoBytes,
            ["relay-frame-read-count-summary"] =
                ProbeDecisions.SummarizeReadCounts(broker.FrameReadCounts),
            ["relay-smallest-read-chunk-bytes"] = broker.SmallestReadChunkBytes,
            ["relay-in-flight-at-first-exec"] = relayInFlightAtFirstExec,
            ["relay-in-flight-at-last-exec"] = relayInFlightAtLastExec,
            ["pass"] = verdict == "PASS",
            ["verdict"] = verdict
        };
        ProbeDecisions.TryRecordRelayHash(
            result,
            clientHashEqual ? sourceHash : null,
            roundTrip.BrokerSha256);
        return result;
    }

    private static Dictionary<string, object?> P9ExecEvidence(
        List<int> exits,
        List<int> outputLengths,
        byte[]? largeOutput) =>
        new()
        {
            ["exec-exit-codes"] = exits.ToArray(),
            ["large-output-bytes"] = outputLengths.Count > 7 ? outputLengths[7] : 0,
            ["large-output-hash-equal"] = outputLengths.Count > 7 &&
                P9LargeOutputHashEqual(largeOutput)
        };

    private static bool P9LargeOutputHashEqual(byte[]? output)
    {
        if (output is null)
            return false;
        using IncrementalHash actual = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using IncrementalHash expected = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        actual.AppendData(output);
        byte[] block = Enumerable.Repeat((byte)'x', 1024 * 1024).ToArray();
        expected.AppendData(block);
        return actual.GetHashAndReset().AsSpan().SequenceEqual(expected.GetHashAndReset());
    }

    private static async Task<Dictionary<string, object?>> P9AdapterSafeAsync(
        Container container, StreamAdapter adapter, CancellationToken token)
    {
        try
        {
            return await P9AdapterAsync(container, adapter, token).ConfigureAwait(false);
        }
        catch (P9AdapterException ex)
        {
            return P9AdapterFailure(
                ex.FailurePhase,
                ex.InnerException ?? ex,
                ex.RelayInFlightAtFirstExec,
                ex.RelayInFlightAtLastExec);
        }
        catch (Exception ex)
        {
            return P9AdapterFailure(ProbeP9FailurePhase.RelayTraffic, ex);
        }
    }

    private static async Task<EventProcessResult> RunP9ExecAsync(
        Container container, IReadOnlyList<string> command, TimeSpan timeout, CancellationToken token)
    {
        try
        {
            return await ProbeProcesses.RunEventAsync(
                container, command, timeout, token: token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            throw new P9AdapterException(ProbeP9FailurePhase.ExecInfrastructure, ex);
        }
    }

    private static async Task<MiniBroker> StartP9RelayAsync(
        Container container, StreamAdapter adapter, CancellationToken token)
    {
        try
        {
            return await MiniBroker.StartAsync(
                container, "python", adapter, TimeSpan.FromSeconds(15), token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            throw new P9AdapterException(ProbeP9FailurePhase.RelayStartup, ex);
        }
    }

    private static Dictionary<string, object?> P9AdapterFailure(
        ProbeP9FailurePhase failurePhase,
        Exception exception,
        bool relayInFlightAtFirstExec = false,
        bool relayInFlightAtLastExec = false)
    {
        var result = new Dictionary<string, object?>
        {
            ["pass"] = false,
            ["verdict"] = ProbeDecisions.P9AdapterResult(
                failurePhase,
                relayInFlightAtFirstExec,
                relayInFlightAtLastExec,
                clientTimedOut: false,
                relayPassed: false),
            ["failure-phase"] = failurePhase.ToString(),
            ["relay-in-flight-at-first-exec"] = relayInFlightAtFirstExec,
            ["relay-in-flight-at-last-exec"] = relayInFlightAtLastExec
        };
        RecordException(result, exception);
        return result;
    }

    private sealed class P9AdapterException(
        ProbeP9FailurePhase failurePhase,
        Exception innerException,
        bool relayInFlightAtFirstExec = false,
        bool relayInFlightAtLastExec = false)
        : Exception(innerException.Message, innerException)
    {
        public ProbeP9FailurePhase FailurePhase { get; } = failurePhase;
        public bool RelayInFlightAtFirstExec { get; } = relayInFlightAtFirstExec;
        public bool RelayInFlightAtLastExec { get; } = relayInFlightAtLastExec;
    }

    private static async Task<ProbeStepOutcome> P10Async(string? image, CancellationToken token)
    {
        string step = "P10";
        var measurements = new Dictionary<string, object?>();
        IReadOnlyDictionary<string, string> digests = new Dictionary<string, string>();
        using ProbeSession session = ProbeSession.Create();
        try
        {
            string reference = image ?? "python:3.12-slim";
            await session.PullImageAsync(reference, token).ConfigureAwait(false);
            digests = session.ImageDigests();
            Container control = session.CreateContainer(
                reference, ContainerNetworkingMode.None);
            Dictionary<string, object?> positiveControl;
            try
            {
                positiveControl =
                    await PidPositiveControlAsync(control, "python", token).ConfigureAwait(false);
                measurements["pid-positive-control"] = positiveControl;
            }
            finally
            {
                DeleteContainer(control);
            }
            if (!Equals(positiveControl.GetValueOrDefault("result"), "found"))
                return await CompleteAsync(
                    step, "INCONCLUSIVE", measurements, digests).ConfigureAwait(false);
            var adapters = new Dictionary<string, object?>
            {
                ["C"] = await P10AdapterAsync(
                    session, reference, StreamAdapter.Exact, token).ConfigureAwait(false)
            };
            measurements["adapters"] = adapters;
            bool passed = adapters.Values.OfType<Dictionary<string, object?>>()
                .Any(item => Equals(item.GetValueOrDefault("pass"), true));
            return await CompleteAsync(
                step, passed ? "PASS" : "INCONCLUSIVE", measurements, digests)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            RecordFailure(step, measurements, ex);
            return await CompleteAsync(step, "INCONCLUSIVE", measurements, digests).ConfigureAwait(false);
        }
    }

    private static async Task<Dictionary<string, object?>> P10AdapterAsync(
        ProbeSession session,
        string image,
        StreamAdapter adapter,
        CancellationToken token)
    {
        string marker = ProbeProcesses.NewHelperMarker();
        Container container = session.CreateContainer(
            image, ContainerNetworkingMode.None,
            ["python3", "-I", "-S", "-u", "-c", ProbeScripts.Read("echo.py", marker)],
            standardInput: true, ProcessOutputMode.Stream);
        try
        {
            var measurements = new Dictionary<string, object?>();
            SdkProcess init = container.InitProcess;
            using var process = new ProbeProcess(init);
            measurements["streams-after-start"] = "ok";
            await using ProbePipes pipes = ProbeStreamHelpers.Open(init, adapter);
            InContainerPidResolution pid = await ProbeProcesses.ResolveInContainerPidAsync(
                container, marker, token).ConfigureAwait(false);
            AddPidResolutionEvidence(measurements, pid);
            byte[] value = "init-stream"u8.ToArray();
            await ProbeStreamHelpers.WriteAndFlushAsync(
                pipes.StandardInput, value, TimeSpan.FromSeconds(5), token).ConfigureAwait(false);
            byte[] reply = new byte[value.Length];
            int count = await ProbeStreamHelpers.ReadExactlyAsync(
                pipes.StandardOutput, reply, TimeSpan.FromSeconds(5), token).ConfigureAwait(false);
            EventProcessResult? kill = null;
            pipes.DisposeStandardInput();
            bool exited = await SettledAsync(process.Exited, TimeSpan.FromSeconds(5))
                .ConfigureAwait(false);
            if (!exited && pid.Found && pid.Pid is not null)
            {
                kill = await ProbeProcesses.RunEventAsync(
                    container, ProbeDecisions.InContainerSignalCommand(pid.Pid.Value, 9),
                    TimeSpan.FromSeconds(15), token: token).ConfigureAwait(false);
                exited = await SettledAsync(process.Exited, TimeSpan.FromSeconds(5))
                    .ConfigureAwait(false);
            }
            measurements["echo-identical"] = count == value.Length && reply.AsSpan().SequenceEqual(value);
            measurements["kill-exit"] = kill?.ExitCode;
            measurements["init-exited"] = exited;
            measurements["pass"] =
                pid.Found && count == value.Length && reply.AsSpan().SequenceEqual(value);
            return measurements;
        }
        catch (Exception ex)
        {
            var result = new Dictionary<string, object?> { ["pass"] = false };
            RecordException(result, ex);
            return result;
        }
        finally
        {
            DeleteContainer(container);
        }
    }

}

using PodWin.Core;

namespace PodWin.Compose;

public enum ComposeContainerState { Missing, Starting, Stopped, Running, CompletedSuccessfully, ExitedUnsuccessfully, Unknown }
public enum ComposeContainerHealth { NotConfigured, Starting, Healthy, Unhealthy, Unknown }
public enum ComposeExecutionAction { Run, Start }
public enum ComposeServiceOutcome
{
    Started, StartedFromStopped, SkippedAlreadyRunning, Failed, TimedOut, Cancelled, NotAttempted
}
public enum ComposeRunOutcome { Succeeded, Failed, TimedOut, Cancelled, Denied }
public enum ComposeRunCode
{
    InvalidPlan, GateFailed, GateDenied, InspectionFailed, UnknownState, ExecutionFailed,
    StepTimedOut, InspectionTimedOut, WaitTimedOut, DependencyUnhealthy, DependencyFailed,
    HealthCheckUnavailable, DelayFailed
}
public enum ComposeRunWarningCode { ConfigurationDrift }

public sealed record ComposeContainerInspection(
    ComposeContainerState State,
    ComposeContainerHealth Health,
    string? ConfigurationFingerprint);

public sealed record ComposeServiceResult(
    string Service,
    ComposeServiceOutcome Outcome,
    ComposeRunCode? Code = null,
    bool StartSucceeded = false,
    bool MutationMayHaveOccurred = false);

public sealed record ComposeRunWarning(string Service, ComposeRunWarningCode Code);

public sealed class ComposeRunReport
{
    internal ComposeRunReport(ComposeRunOutcome outcome, ComposeRunCode? code,
        IReadOnlyList<ComposeServiceResult> services, IReadOnlyList<ComposeRunWarning> warnings)
    {
        Outcome = outcome;
        Code = code;
        Services = services;
        Warnings = warnings;
    }

    public ComposeRunOutcome Outcome { get; }
    public ComposeRunCode? Code { get; }
    public IReadOnlyList<ComposeServiceResult> Services { get; }
    public IReadOnlyList<ComposeRunWarning> Warnings { get; }
}

public sealed class ComposeRunTimeouts
{
    public ComposeRunTimeouts(TimeSpan stepExecution, TimeSpan dependencyWait, TimeSpan pollInterval)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(stepExecution, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(dependencyWait, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(pollInterval, TimeSpan.Zero);
        StepExecution = stepExecution;
        DependencyWait = dependencyWait;
        PollInterval = pollInterval;
    }

    public TimeSpan StepExecution { get; }
    public TimeSpan DependencyWait { get; }
    public TimeSpan PollInterval { get; }
}

public interface IComposeExecutionGate
{
    ValueTask<bool> IsApprovedAsync(ComposePlan plan, RuntimeSession session, CancellationToken cancellationToken);
}

public interface IComposeServiceExecutor
{
    Task ExecuteAsync(RuntimeSession session, ComposePlanStep serviceStep, ComposeExecutionAction action,
        CancellationToken cancellationToken);
}

public interface IComposeServiceInspector
{
    Task<ComposeContainerInspection> InspectAsync(
        RuntimeSession session, string containerName, CancellationToken cancellationToken);
}

public interface IComposeDelay
{
    Task DelayAsync(TimeSpan delay, TimeProvider timeProvider, CancellationToken cancellationToken);
}

public sealed class SystemComposeDelay : IComposeDelay
{
    public Task DelayAsync(TimeSpan delay, TimeProvider timeProvider, CancellationToken cancellationToken) =>
        Task.Delay(delay, timeProvider, cancellationToken);
}

/// <summary>Runs a valid plan through injected ports; no runtime or UI adapter is implied.</summary>
public sealed class ComposeRunner
{
    private readonly IComposeExecutionGate gate;
    private readonly IComposeServiceExecutor executor;
    private readonly IComposeServiceInspector inspector;
    private readonly TimeProvider timeProvider;
    private readonly IComposeDelay delay;
    private readonly ComposeRunTimeouts timeouts;

    public ComposeRunner(IComposeServiceExecutor executor, IComposeServiceInspector inspector,
        ComposeRunTimeouts timeouts, IComposeExecutionGate? gate = null,
        TimeProvider? timeProvider = null, IComposeDelay? delay = null)
    {
        this.executor = executor ?? throw new ArgumentNullException(nameof(executor));
        this.inspector = inspector ?? throw new ArgumentNullException(nameof(inspector));
        this.timeouts = timeouts ?? throw new ArgumentNullException(nameof(timeouts));
        this.gate = gate ?? DenyComposeExecutionGate.Instance;
        this.timeProvider = timeProvider ?? TimeProvider.System;
        this.delay = delay ?? new SystemComposeDelay();
    }

    public async Task<ComposeRunReport> RunAsync(
        ComposePlan plan, RuntimeSession session, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(session);
        var results = plan.Services.Select(service =>
            new ComposeServiceResult(service, ComposeServiceOutcome.NotAttempted)).ToArray();
        List<ComposeRunWarning> warnings = [];
        if (!IsValidPlan(plan, session))
            return Report(ComposeRunOutcome.Failed, ComposeRunCode.InvalidPlan, results, warnings);
        if (cancellationToken.IsCancellationRequested)
            return Report(ComposeRunOutcome.Cancelled, null, results, warnings);

        var gateResult = await CheckGateAsync(plan, session, cancellationToken).ConfigureAwait(false);
        if (gateResult == GateResult.Cancelled)
            return Report(ComposeRunOutcome.Cancelled, null, results, warnings);
        if (gateResult == GateResult.Failed)
            return Report(ComposeRunOutcome.Failed, ComposeRunCode.GateFailed, results, warnings);
        if (gateResult == GateResult.Denied)
            return Report(ComposeRunOutcome.Denied, ComposeRunCode.GateDenied, results, warnings);

        bool mutationApproved = false;
        for (var index = 0; index < plan.Steps.Count; index++)
        {
            var step = plan.Steps[index];
            if (cancellationToken.IsCancellationRequested)
                return Stop(index, ComposeServiceOutcome.Cancelled, null, ComposeRunOutcome.Cancelled);

            var initial = await InvokeWithTimeout(
                token => inspector.InspectAsync(session, step.ContainerName, token),
                timeouts.StepExecution, cancellationToken).ConfigureAwait(false);
            if (initial.State != CallState.Succeeded)
            {
                var (serviceOutcome, code, overall) = MapCallFailure(initial.State, inspection: true);
                return Stop(index, serviceOutcome, code, overall);
            }
            if (!TryValidateInspection(initial.Value!, missingAllowed: true, out var inspectionCode))
                return Stop(index, ComposeServiceOutcome.Failed, inspectionCode, ComposeRunOutcome.Failed);
            var inspectionValue = initial.Value!;
            if (inspectionValue.State == ComposeContainerState.Starting)
                return Stop(index, ComposeServiceOutcome.Failed, ComposeRunCode.UnknownState, ComposeRunOutcome.Failed);

            ComposeExecutionAction? action = inspectionValue.State switch
            {
                ComposeContainerState.Missing => ComposeExecutionAction.Run,
                ComposeContainerState.Stopped or ComposeContainerState.CompletedSuccessfully or
                    ComposeContainerState.ExitedUnsuccessfully => ComposeExecutionAction.Start,
                ComposeContainerState.Running => null,
                _ => null
            };
            if (inspectionValue.State == ComposeContainerState.Running)
            {
                results[index] = new(step.Service, ComposeServiceOutcome.SkippedAlreadyRunning);
                AddDriftWarning(step, inspectionValue);
            }
            else if (action is { } startAction)
            {
                if (inspectionValue.State != ComposeContainerState.Missing)
                    AddDriftWarning(step, inspectionValue);
                if (!mutationApproved)
                {
                    gateResult = await CheckGateAsync(plan, session, cancellationToken).ConfigureAwait(false);
                    if (gateResult == GateResult.Cancelled)
                        return Report(ComposeRunOutcome.Cancelled, null, results, warnings);
                    if (gateResult == GateResult.Failed)
                        return Report(ComposeRunOutcome.Failed, ComposeRunCode.GateFailed, results, warnings);
                    if (gateResult == GateResult.Denied)
                        return Report(ComposeRunOutcome.Denied, ComposeRunCode.GateDenied, results, warnings);
                    mutationApproved = true;
                }

                var execution = await InvokeWithTimeout(async token =>
                {
                    await executor.ExecuteAsync(session, step, startAction, token).ConfigureAwait(false);
                    return true;
                }, timeouts.StepExecution, cancellationToken).ConfigureAwait(false);
                if (execution.State != CallState.Succeeded)
                {
                    var (serviceOutcome, code, overall) = MapCallFailure(execution.State, inspection: false);
                    results[index] = new(step.Service, serviceOutcome, code, MutationMayHaveOccurred: true);
                    return StopWithCurrent(index, results[index], overall, code);
                }
                results[index] = new(step.Service,
                    startAction == ComposeExecutionAction.Run
                        ? ComposeServiceOutcome.Started : ComposeServiceOutcome.StartedFromStopped,
                    StartSucceeded: true);
            }

            var waitResult = await WaitForDependentsAsync(plan, step, session, cancellationToken)
                .ConfigureAwait(false);
            if (waitResult.State != WaitState.Ready)
            {
                var serviceOutcome = waitResult.State switch
                {
                    WaitState.TimedOut => ComposeServiceOutcome.TimedOut,
                    WaitState.Cancelled => ComposeServiceOutcome.Cancelled,
                    _ => ComposeServiceOutcome.Failed
                };
                var overall = waitResult.State switch
                {
                    WaitState.TimedOut => ComposeRunOutcome.TimedOut,
                    WaitState.Cancelled => ComposeRunOutcome.Cancelled,
                    _ => ComposeRunOutcome.Failed
                };
                results[index] = results[index] with
                {
                    Outcome = serviceOutcome,
                    Code = waitResult.Code,
                    MutationMayHaveOccurred = results[index].StartSucceeded
                };
                return StopWithCurrent(index, results[index], overall, waitResult.Code);
            }
        }
        return Report(ComposeRunOutcome.Succeeded, null, results, warnings);

        void AddDriftWarning(ComposePlanStep step, ComposeContainerInspection current)
        {
            if (!string.Equals(step.ConfigurationFingerprint, current.ConfigurationFingerprint, StringComparison.Ordinal))
                warnings.Add(new(step.Service, ComposeRunWarningCode.ConfigurationDrift));
        }

        ComposeRunReport Stop(int index, ComposeServiceOutcome outcome, ComposeRunCode? code,
            ComposeRunOutcome overall)
        {
            results[index] = new(plan.Steps[index].Service, outcome, code);
            return StopWithCurrent(index, results[index], overall, code);
        }

        ComposeRunReport StopWithCurrent(int index, ComposeServiceResult current,
            ComposeRunOutcome overall, ComposeRunCode? code)
        {
            results[index] = current;
            return Report(overall, code, results, warnings);
        }
    }

    private async Task<WaitResult> WaitForDependentsAsync(
        ComposePlan plan, ComposePlanStep started, RuntimeSession session, CancellationToken cancellationToken)
    {
        var conditions = plan.Steps.SelectMany(step => step.Dependencies
                .Where(dependency => dependency.Service == started.Service)
                .Select(dependency => dependency.Condition))
            .Distinct()
            .ToArray();
        foreach (var condition in conditions)
        {
            var start = timeProvider.GetTimestamp();
            while (true)
            {
                if (cancellationToken.IsCancellationRequested)
                    return new(WaitState.Cancelled, null);
                var remaining = timeouts.DependencyWait - timeProvider.GetElapsedTime(start);
                if (remaining <= TimeSpan.Zero)
                    return new(WaitState.TimedOut, ComposeRunCode.WaitTimedOut);

                var read = await InvokeWithTimeout(
                    token => inspector.InspectAsync(session, started.ContainerName, token),
                    remaining, cancellationToken).ConfigureAwait(false);
                if (read.State == CallState.Cancelled)
                    return new(WaitState.Cancelled, null);
                if (read.State == CallState.TimedOut)
                    return new(WaitState.TimedOut, ComposeRunCode.WaitTimedOut);
                if (read.State == CallState.DelayFailed)
                    return new(WaitState.Failed, ComposeRunCode.DelayFailed);
                if (read.State == CallState.Failed)
                    return new(WaitState.Failed, ComposeRunCode.InspectionFailed);
                if (!TryValidateInspection(read.Value!, missingAllowed: false, out var inspectionCode))
                    return new(WaitState.Failed, inspectionCode);

                var inspection = read.Value!;
                var conditionResult = EvaluateCondition(condition, inspection);
                if (conditionResult == ConditionState.Satisfied)
                    break;
                if (conditionResult == ConditionState.Failed)
                    return new(WaitState.Failed, ConditionFailureCode(condition, inspection));
                remaining = timeouts.DependencyWait - timeProvider.GetElapsedTime(start);
                if (remaining <= TimeSpan.Zero)
                    return new(WaitState.TimedOut, ComposeRunCode.WaitTimedOut);
                try
                {
                    await delay.DelayAsync(remaining < timeouts.PollInterval ? remaining : timeouts.PollInterval,
                        timeProvider, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    return new(WaitState.Cancelled, null);
                }
                catch (Exception)
                {
                    return new(WaitState.Failed, ComposeRunCode.DelayFailed);
                }
            }
        }
        return new(WaitState.Ready, null);
    }

    private async Task<CallResult<T>> InvokeWithTimeout<T>(
        Func<CancellationToken, Task<T>> call, TimeSpan timeout, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
            return new(CallState.Cancelled, default);
        using var callCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Task<T> operation;
        try
        {
            operation = call(callCancellation.Token);
        }
        catch (Exception)
        {
            return new(CallState.Failed, default);
        }
        if (operation.IsCompleted)
            return await CompleteOperation(operation, callCancellation, cancellationToken).ConfigureAwait(false);

        Task timeoutTask;
        try
        {
            timeoutTask = delay.DelayAsync(timeout, timeProvider, callCancellation.Token);
        }
        catch (Exception)
        {
            callCancellation.Cancel();
            ObserveFault(operation);
            return new(CallState.DelayFailed, default);
        }

        await Task.WhenAny(operation, timeoutTask).ConfigureAwait(false);
        if (cancellationToken.IsCancellationRequested)
        {
            callCancellation.Cancel();
            ObserveFault(operation);
            return new(CallState.Cancelled, default);
        }
        if (operation.IsCompleted)
            return await CompleteOperation(operation, callCancellation, cancellationToken).ConfigureAwait(false);
        try
        {
            await timeoutTask.ConfigureAwait(false);
            callCancellation.Cancel();
            ObserveFault(operation);
            return new(CallState.TimedOut, default);
        }
        catch (OperationCanceledException) when (callCancellation.IsCancellationRequested)
        {
            callCancellation.Cancel();
            ObserveFault(operation);
            return cancellationToken.IsCancellationRequested
                ? new(CallState.Cancelled, default)
                : new(CallState.DelayFailed, default);
        }
        catch (Exception)
        {
            callCancellation.Cancel();
            ObserveFault(operation);
            return new(CallState.DelayFailed, default);
        }
    }

    private static async Task<CallResult<T>> CompleteOperation<T>(
        Task<T> operation, CancellationTokenSource callCancellation, CancellationToken cancellationToken)
    {
        callCancellation.Cancel();
        try
        {
            return new(CallState.Succeeded, await operation.ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new(CallState.Cancelled, default);
        }
        catch (Exception)
        {
            return new(CallState.Failed, default);
        }
    }

    private async Task<GateResult> CheckGateAsync(
        ComposePlan plan, RuntimeSession session, CancellationToken cancellationToken)
    {
        try
        {
            return await gate.IsApprovedAsync(plan, session, cancellationToken).ConfigureAwait(false)
                ? GateResult.Approved : GateResult.Denied;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return GateResult.Cancelled;
        }
        catch (Exception)
        {
            return GateResult.Failed;
        }
    }

    private static bool IsValidPlan(ComposePlan plan, RuntimeSession session)
    {
        if (!plan.CanPreview || plan.Steps.Count == 0 || !Equals(plan.TargetSession, session) ||
            plan.Services.Count != plan.Steps.Count ||
            !plan.Services.SequenceEqual(plan.Steps.Select(step => step.Service), StringComparer.Ordinal) ||
            plan.Services.Distinct(StringComparer.Ordinal).Count() != plan.Services.Count)
            return false;
        var index = plan.Steps.Select((step, position) => (step.Service, position))
            .ToDictionary(item => item.Service, item => item.position, StringComparer.Ordinal);
        foreach (var step in plan.Steps)
            foreach (var dependency in step.Dependencies)
                if (!Enum.IsDefined(dependency.Condition) || !index.TryGetValue(dependency.Service, out var dependencyIndex) ||
                    dependencyIndex >= index[step.Service])
                    return false;
        return true;
    }

    private static bool TryValidateInspection(
        ComposeContainerInspection inspection, bool missingAllowed, out ComposeRunCode code)
    {
        if (!Enum.IsDefined(inspection.State) || !Enum.IsDefined(inspection.Health) ||
            inspection.State == ComposeContainerState.Unknown ||
            (!missingAllowed && inspection.State == ComposeContainerState.Missing))
        {
            code = ComposeRunCode.UnknownState;
            return false;
        }
        if (inspection.State != ComposeContainerState.Missing &&
            string.IsNullOrWhiteSpace(inspection.ConfigurationFingerprint))
        {
            code = ComposeRunCode.InspectionFailed;
            return false;
        }
        code = default;
        return true;
    }

    private static ConditionState EvaluateCondition(
        ComposeDependencyCondition condition, ComposeContainerInspection inspection) => condition switch
    {
        ComposeDependencyCondition.Started when inspection.State is ComposeContainerState.Running or
            ComposeContainerState.CompletedSuccessfully => ConditionState.Satisfied,
        ComposeDependencyCondition.Started when inspection.State == ComposeContainerState.Starting =>
            ConditionState.Pending,
        ComposeDependencyCondition.Healthy when inspection.State == ComposeContainerState.Running &&
            inspection.Health == ComposeContainerHealth.Healthy => ConditionState.Satisfied,
        ComposeDependencyCondition.Healthy when inspection.Health == ComposeContainerHealth.Unhealthy =>
            ConditionState.Failed,
        ComposeDependencyCondition.Healthy when inspection.Health is ComposeContainerHealth.NotConfigured or
            ComposeContainerHealth.Unknown => ConditionState.Failed,
        ComposeDependencyCondition.CompletedSuccessfully when
            inspection.State == ComposeContainerState.CompletedSuccessfully => ConditionState.Satisfied,
        ComposeDependencyCondition.CompletedSuccessfully when inspection.State == ComposeContainerState.Running =>
            ConditionState.Pending,
        ComposeDependencyCondition.CompletedSuccessfully when inspection.State is ComposeContainerState.Stopped or
            ComposeContainerState.ExitedUnsuccessfully => ConditionState.Failed,
        ComposeDependencyCondition.Started when inspection.State is ComposeContainerState.Stopped or
            ComposeContainerState.ExitedUnsuccessfully => ConditionState.Failed,
        ComposeDependencyCondition.Healthy when inspection.State is ComposeContainerState.Stopped or
            ComposeContainerState.CompletedSuccessfully or ComposeContainerState.ExitedUnsuccessfully =>
            ConditionState.Failed,
        ComposeDependencyCondition.CompletedSuccessfully when inspection.State is ComposeContainerState.Stopped or
            ComposeContainerState.ExitedUnsuccessfully => ConditionState.Failed,
        _ => ConditionState.Pending
    };

    private static ComposeRunCode ConditionFailureCode(
        ComposeDependencyCondition condition, ComposeContainerInspection inspection)
    {
        if (condition != ComposeDependencyCondition.Healthy)
            return ComposeRunCode.DependencyFailed;
        if (inspection.State is ComposeContainerState.Stopped or ComposeContainerState.CompletedSuccessfully or
            ComposeContainerState.ExitedUnsuccessfully)
            return ComposeRunCode.DependencyFailed;
        return inspection.Health == ComposeContainerHealth.Unhealthy
            ? ComposeRunCode.DependencyUnhealthy : ComposeRunCode.HealthCheckUnavailable;
    }

    private static (ComposeServiceOutcome Service, ComposeRunCode? Code, ComposeRunOutcome Overall)
        MapCallFailure(CallState state, bool inspection) => state switch
    {
        CallState.Cancelled => (ComposeServiceOutcome.Cancelled, null, ComposeRunOutcome.Cancelled),
        CallState.TimedOut => (ComposeServiceOutcome.TimedOut,
            inspection ? ComposeRunCode.InspectionTimedOut : ComposeRunCode.StepTimedOut, ComposeRunOutcome.TimedOut),
        CallState.DelayFailed => (ComposeServiceOutcome.Failed, ComposeRunCode.DelayFailed, ComposeRunOutcome.Failed),
        _ => (ComposeServiceOutcome.Failed,
            inspection ? ComposeRunCode.InspectionFailed : ComposeRunCode.ExecutionFailed, ComposeRunOutcome.Failed)
    };

    private static ComposeRunReport Report(ComposeRunOutcome outcome, ComposeRunCode? code,
        ComposeServiceResult[] services, IReadOnlyList<ComposeRunWarning> warnings) =>
        new(outcome, code, Array.AsReadOnly(services.ToArray()), Array.AsReadOnly(warnings.ToArray()));

    private static void ObserveFault(Task task) =>
        _ = task.ContinueWith(static failed => _ = failed.Exception, CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

    private sealed class DenyComposeExecutionGate : IComposeExecutionGate
    {
        public static DenyComposeExecutionGate Instance { get; } = new();
        public ValueTask<bool> IsApprovedAsync(ComposePlan plan, RuntimeSession session, CancellationToken cancellationToken) =>
            ValueTask.FromResult(false);
    }

    private enum CallState { Succeeded, Failed, TimedOut, Cancelled, DelayFailed }
    private enum GateResult { Approved, Denied, Cancelled, Failed }
    private enum WaitState { Ready, Failed, TimedOut, Cancelled }
    private enum ConditionState { Satisfied, Pending, Failed }
    private readonly record struct CallResult<T>(CallState State, T? Value);
    private readonly record struct WaitResult(WaitState State, ComposeRunCode? Code);
}

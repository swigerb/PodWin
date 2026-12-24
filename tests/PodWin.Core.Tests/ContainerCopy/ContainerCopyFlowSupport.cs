using System.Collections.Concurrent;
using PodWin.Core;
using PodWin.Core.ContainerCopy;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

/// <summary>
/// A copier that records what it was asked and answers with the result that a test chose. It touches no disk. Like the real
/// one, it works on another thread, so its answers and its questions come from there.
/// </summary>
internal sealed class FakeFileCopier(List<string> log) : IContainerFileCopier
{
    public ContainerDownloadResult DownloadResult { get; set; } = new(
        ContainerCopyStatus.Completed, FinalPath: @"C:\Dest\report.txt", Files: 1, Bytes: 12,
        Cleanup: new ContainerCopyCleanup(true));

    public ContainerUploadResult UploadResult { get; set; } = new(ContainerCopyStatus.Completed, Files: 1, Bytes: 12);

    public ContainerUploadPlan? PlanResult { get; set; }

    public ContainerUploadRefusal? PlanRefusal { get; set; }

    /// <summary>What the drive of the chosen folder can do. The default is a drive that keeps the mark of the web.</summary>
    public ContainerCopyTarget Target { get; set; } = new(CanMarkFiles: true);

    public string? InspectedFolder { get; private set; }

    public Task<ContainerCopyTarget> InspectTargetAsync(string targetFolder, CancellationToken cancellationToken)
    {
        InspectedFolder = targetFolder;
        return Task.Run(() => Target, cancellationToken);
    }

    /// <summary>Runs inside the copy, for example to cancel it.</summary>
    public Func<IProgress<ContainerCopyProgress>?, CancellationToken, Task>? InsideCopy { get; set; }

    public ContainerDownloadRequest? LastDownload { get; private set; }

    public ContainerUploadRequest? LastUpload { get; private set; }

    public Func<ContainerCopyClash, CancellationToken, Task<ContainerCopyClashChoice>>? ResolveClash { get; private set; }

    public Task<ContainerDownloadResult> DownloadAsync(
        ContainerDownloadRequest request,
        Func<ContainerCopyClash, CancellationToken, Task<ContainerCopyClashChoice>> resolveClash,
        IProgress<ContainerCopyProgress>? progress,
        CancellationToken cancellationToken) => Task.Run(async () =>
    {
        log.Add("download");
        LastDownload = request;
        ResolveClash = resolveClash;
        if (InsideCopy is { } inside)
            await inside(progress, cancellationToken);
        return cancellationToken.IsCancellationRequested
            ? new ContainerDownloadResult(ContainerCopyStatus.Canceled, Cleanup: new ContainerCopyCleanup(true))
            : DownloadResult;
    }, CancellationToken.None);

    public Task<ContainerUploadPlan> PlanUploadAsync(string sourcePath, CancellationToken cancellationToken)
    {
        log.Add("plan");
        if (PlanRefusal is { } refusal)
            throw new ContainerUploadRefusedException(refusal);
        return Task.FromResult(PlanResult ?? throw new InvalidOperationException("The test gave no plan."));
    }

    public Task<ContainerUploadResult> UploadAsync(
        ContainerUploadRequest request, IProgress<ContainerCopyProgress>? progress, CancellationToken cancellationToken) =>
        Task.Run(async () =>
        {
            log.Add("upload");
            LastUpload = request;
            if (InsideCopy is { } inside)
                await inside(progress, cancellationToken);
            return cancellationToken.IsCancellationRequested
                ? new ContainerUploadResult(ContainerCopyStatus.Canceled, PartialCopyMayRemain: true)
                : UploadResult;
        }, CancellationToken.None);
}

/// <summary>The UI thread of a window that is closing: it took the work and never gets to it.</summary>
internal sealed class ClosingUiThread : IRunUiThread
{
    public Task<T> InvokeAsync<T>(Func<Task<T>> work) => new TaskCompletionSource<T>().Task;
}

/// <summary>One thread that runs what is posted to it, as the UI thread of PodWin does.</summary>
internal sealed class SingleThread : SynchronizationContext, IRunUiThread
{
    private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> posted = [];
    private readonly int threadId = Environment.CurrentManagedThreadId;

    private bool IsHere => Environment.CurrentManagedThreadId == threadId;

    /// <summary>What was called from another thread. WinUI throws there.</summary>
    public List<string> CalledFromElsewhere { get; } = [];

    public void Note(string call)
    {
        if (!IsHere)
            CalledFromElsewhere.Add(call);
    }

    public override void Post(SendOrPostCallback d, object? state)
    {
        try
        {
            posted.Add((d, state));
        }
        catch (InvalidOperationException)
        {
            // A last report of the progress after the end of the test.
        }
    }

    public Task<T> InvokeAsync<T>(Func<Task<T>> work)
    {
        if (IsHere)
            return work();
        var answer = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(async _ =>
        {
            try { answer.SetResult(await work()); }
            catch (Exception exception) { answer.SetException(exception); }
        }, null);
        return answer.Task;
    }

    /// <summary>Runs the work on a thread of its own until it is done, with everything that comes back to that thread.</summary>
    public static Task RunAsync(Func<SingleThread, Task> work) => Task.Factory.StartNew(() =>
    {
        var thread = new SingleThread();
        SetSynchronizationContext(thread);
        var running = work(thread);
        _ = running.ContinueWith(
            _ => thread.posted.CompleteAdding(), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        foreach (var (callback, state) in thread.posted.GetConsumingEnumerable())
            callback(state);
        return running;
    }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();
}

/// <summary>The host of a copy as the shell has it, with every answer under the control of the test.</summary>
internal sealed class FlowHarness
{
    public FlowHarness(LocalDiagnostics? diagnostics = null, IRunUiThread? ui = null)
    {
        Copier = new FakeFileCopier(Log);
        Progress = new ContainerCopyProgressViewModel(LocalizationTests.English);
        Flow = new ContainerCopyFlow(LocalizationTests.English, Copier, diagnostics);
        void Add(string call)
        {
            Log.Add(call);
            (ui as SingleThread)?.Note(call);
        }

        Host = new ContainerCopyHost
        {
            Ui = ui ?? new SameThread(),
            IsOwnerReady = () =>
            {
                Add("owner:" + OwnerReady);
                return OwnerReady;
            },
            ReadContainerAsync = (container, _) =>
            {
                Add("read");
                return Task.FromResult(Reread(container));
            },
            ConfirmAsync = (content, _) =>
            {
                Add("confirm");
                Review = content;
                AfterConfirm?.Invoke();
                return Task.FromResult(Confirms);
            },
            ResolveClashAsync = (_, _, _) =>
            {
                Add("clash");
                return Task.FromResult(ContainerCopyClashChoice.KeepBoth);
            },
            RunWithProgressAsync = (title, work, token) =>
            {
                Add("progress:" + title);
                return Progress.RunAsync(title, work, token);
            }
        };
    }

    public List<string> Log { get; } = [];

    public FakeFileCopier Copier { get; }

    public ContainerCopyProgressViewModel Progress { get; }

    public ContainerCopyFlow Flow { get; }

    public ContainerCopyHost Host { get; }

    public bool OwnerReady { get; set; } = true;

    public bool Confirms { get; set; } = true;

    /// <summary>What the container read gives back. The default is the same container.</summary>
    public Func<ContainerSummary, ContainerSummary?> Reread { get; set; } = container => container;

    public Action? AfterConfirm { get; set; }

    public ConsentContent? Review { get; private set; }

    private sealed class SameThread : IRunUiThread
    {
        public Task<T> InvokeAsync<T>(Func<Task<T>> work) => work();
    }
}

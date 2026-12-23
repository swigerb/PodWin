using PodWin.Core;
using PodWin.Core.ContainerCopy;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

/// <summary>A copier that records what it was asked and answers with the result that a test chose. It touches no disk.</summary>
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
        return Task.FromResult(Target);
    }

    /// <summary>Runs inside the copy, for example to cancel it.</summary>
    public Func<IProgress<ContainerCopyProgress>?, CancellationToken, Task>? InsideCopy { get; set; }

    public ContainerDownloadRequest? LastDownload { get; private set; }

    public ContainerUploadRequest? LastUpload { get; private set; }

    public Func<ContainerCopyClash, CancellationToken, Task<ContainerCopyClashChoice>>? ResolveClash { get; private set; }

    public async Task<ContainerDownloadResult> DownloadAsync(
        ContainerDownloadRequest request,
        Func<ContainerCopyClash, CancellationToken, Task<ContainerCopyClashChoice>> resolveClash,
        IProgress<ContainerCopyProgress>? progress,
        CancellationToken cancellationToken)
    {
        log.Add("download");
        LastDownload = request;
        ResolveClash = resolveClash;
        if (InsideCopy is { } inside)
            await inside(progress, cancellationToken);
        return cancellationToken.IsCancellationRequested
            ? new ContainerDownloadResult(ContainerCopyStatus.Canceled, Cleanup: new ContainerCopyCleanup(true))
            : DownloadResult;
    }

    public Task<ContainerUploadPlan> PlanUploadAsync(string sourcePath, CancellationToken cancellationToken)
    {
        log.Add("plan");
        if (PlanRefusal is { } refusal)
            throw new ContainerUploadRefusedException(refusal);
        return Task.FromResult(PlanResult ?? throw new InvalidOperationException("The test gave no plan."));
    }

    public async Task<ContainerUploadResult> UploadAsync(
        ContainerUploadRequest request, IProgress<ContainerCopyProgress>? progress, CancellationToken cancellationToken)
    {
        log.Add("upload");
        LastUpload = request;
        if (InsideCopy is { } inside)
            await inside(progress, cancellationToken);
        return cancellationToken.IsCancellationRequested
            ? new ContainerUploadResult(ContainerCopyStatus.Canceled, PartialCopyMayRemain: true)
            : UploadResult;
    }
}

/// <summary>The host of a copy as the shell has it, with every answer under the control of the test.</summary>
internal sealed class FlowHarness
{
    public FlowHarness(LocalDiagnostics? diagnostics = null)
    {
        Copier = new FakeFileCopier(Log);
        Progress = new ContainerCopyProgressViewModel(LocalizationTests.English);
        Flow = new ContainerCopyFlow(LocalizationTests.English, Copier, diagnostics);
        Host = new ContainerCopyHost
        {
            IsOwnerReady = () =>
            {
                Log.Add("owner:" + OwnerReady);
                return OwnerReady;
            },
            ReadContainerAsync = (container, _) =>
            {
                Log.Add("read");
                return Task.FromResult(Reread(container));
            },
            ConfirmAsync = (content, _) =>
            {
                Log.Add("confirm");
                Review = content;
                AfterConfirm?.Invoke();
                return Task.FromResult(Confirms);
            },
            ResolveClashAsync = (_, _, _) =>
            {
                Log.Add("clash");
                return Task.FromResult(ContainerCopyClashChoice.KeepBoth);
            },
            RunWithProgressAsync = (title, work, token) =>
            {
                Log.Add("progress:" + title);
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
}

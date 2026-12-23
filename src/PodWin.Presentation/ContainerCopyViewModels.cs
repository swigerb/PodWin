using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using PodWin.Core;
using PodWin.Core.ContainerCopy;

namespace PodWin.Presentation;

/// <summary>What is wrong with a Linux path that a person typed. The messages are fixed text.</summary>
public enum ContainerCopyPathIssue
{
    None,
    Empty,
    NotAbsolute,
    Root,
    Parts,
    Control,
    Invalid
}

/// <summary>The one check of a Linux path, so that the dialogs and the copy agree on what is allowed.</summary>
public static class ContainerCopyPathCheck
{
    public static ContainerCopyPathIssue Check(string? path, bool allowRoot)
    {
        if (string.IsNullOrEmpty(path))
            return ContainerCopyPathIssue.Empty;
        if (path[0] != '/')
            return ContainerCopyPathIssue.NotAbsolute;
        if (path.Any(char.IsControl))
            return ContainerCopyPathIssue.Control;
        var trimmed = path.TrimEnd('/');
        if (trimmed.Length == 0)
            return allowRoot ? ContainerCopyPathIssue.None : ContainerCopyPathIssue.Root;
        if (trimmed[1..].Split('/').Any(part => part.Length == 0 || part is "." or ".."))
            return ContainerCopyPathIssue.Parts;
        try
        {
            _ = ContainerCopyCommandBuilder.NormalizeLinuxPath(path, allowRoot);
            return ContainerCopyPathIssue.None;
        }
        catch (ArgumentException)
        {
            return ContainerCopyPathIssue.Invalid;
        }
    }

    public static string Message(IUiStrings strings, ContainerCopyPathIssue issue) => issue switch
    {
        ContainerCopyPathIssue.None => "",
        ContainerCopyPathIssue.Empty => strings.GetString("ContainerCopyIssuePathEmpty"),
        ContainerCopyPathIssue.NotAbsolute => strings.GetString("ContainerCopyIssuePathNotAbsolute"),
        ContainerCopyPathIssue.Root => strings.GetString("ContainerCopyIssuePathRoot"),
        ContainerCopyPathIssue.Parts => strings.GetString("ContainerCopyIssuePathParts"),
        ContainerCopyPathIssue.Control => strings.GetString("ContainerCopyIssuePathControl"),
        _ => strings.GetString("ContainerCopyIssuePathInvalid")
    };
}

/// <summary>The copy that runs, for the progress and the Cancel button of the page.</summary>
public sealed partial class ContainerCopyProgressViewModel(IUiStrings strings) : ObservableObject
{
    private CancellationTokenSource? canceler;

    [ObservableProperty]
    public partial bool IsRunning { get; private set; }

    [ObservableProperty]
    public partial string Title { get; private set; } = "";

    [ObservableProperty]
    public partial string Detail { get; private set; } = "";

    /// <summary>Percent of the bytes that are done, when the total is known.</summary>
    [ObservableProperty]
    public partial double Value { get; private set; }

    [ObservableProperty]
    public partial bool IsIndeterminate { get; private set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCancel))]
    public partial bool CancelRequested { get; private set; }

    public bool CanCancel => IsRunning && !CancelRequested;

    partial void OnIsRunningChanged(bool value) => OnPropertyChanged(nameof(CanCancel));

    /// <summary>
    /// Shows the progress while the work runs. The token that the work gets ends when <see cref="Cancel"/> is called or
    /// when <paramref name="cancellationToken"/> ends.
    /// </summary>
    public async Task RunAsync(
        string title, Func<IProgress<ContainerCopyProgress>, CancellationToken, Task> work, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(work);
        if (IsRunning)
            throw new InvalidOperationException("A copy is already running.");
        using var source = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        canceler = source;
        Title = title;
        Detail = ContainerCopyText.Progress(strings, null);
        Value = 0;
        IsIndeterminate = true;
        CancelRequested = false;
        IsRunning = true;
        try
        {
            await work(new Progress<ContainerCopyProgress>(Report), source.Token).ConfigureAwait(true);
        }
        finally
        {
            canceler = null;
            IsRunning = false;
        }
    }

    /// <summary>Asks the copy to stop. What it already did is part of its result.</summary>
    public void Cancel()
    {
        if (canceler is not { } source || CancelRequested)
            return;
        CancelRequested = true;
        source.Cancel();
    }

    private void Report(ContainerCopyProgress progress)
    {
        if (!IsRunning)
            return;
        IsIndeterminate = progress.TotalBytes is not > 0;
        Value = progress.TotalBytes is > 0 and var total ? Math.Clamp(progress.Bytes * 100d / total, 0, 100) : 0;
        Detail = ContainerCopyText.Progress(strings, progress);
    }
}

/// <summary>The input of a copy from a container: a path in the container, a folder on this PC and a limit.</summary>
public sealed partial class ContainerCopyFromViewModel(IUiStrings strings, ContainerSummary container) : ObservableObject
{
    public const int DefaultLimitIndex = 1;

    /// <summary>The limits that a person can choose, in bytes.</summary>
    public static IReadOnlyList<long> LimitBytes { get; } = [100L << 20, 1L << 30, 10L << 30, 100L << 30];

    public ContainerSummary Container { get; } = container;

    public string ContainerLabel => ContainerCopyText.ContainerLabel(strings, Container);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPathEntered))]
    public partial string Path { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FolderText))]
    [NotifyPropertyChangedFor(nameof(HasFolder))]
    public partial string TargetFolder { get; set; } = "";

    [ObservableProperty]
    public partial int LimitIndex { get; set; } = DefaultLimitIndex;

    /// <summary>The reason that the last check refused the input, or empty.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasIssue))]
    public partial string Issue { get; private set; } = "";

    public bool IsPathEntered => Path.Length > 0;
    public bool HasFolder => TargetFolder.Length > 0;
    public bool HasIssue => Issue.Length > 0;
    public string FolderText => HasFolder ? TargetFolder : strings.GetString("ContainerCopyFromNoFolder");
    public long SelectedLimitBytes => LimitBytes[Math.Clamp(LimitIndex, 0, LimitBytes.Count - 1)];

    /// <summary>Checks the input. On success, <paramref name="linuxPath"/> is the path that is shown, checked and sent.</summary>
    public bool TryCheck(out string linuxPath)
    {
        linuxPath = "";
        var issue = ContainerCopyPathCheck.Check(Path, allowRoot: false);
        if (issue != ContainerCopyPathIssue.None)
        {
            Issue = ContainerCopyPathCheck.Message(strings, issue);
            return false;
        }

        if (!HasFolder)
        {
            Issue = strings.GetString("ContainerCopyIssueNoFolder");
            return false;
        }

        if (!System.IO.Path.IsPathFullyQualified(TargetFolder) || !Directory.Exists(TargetFolder))
        {
            Issue = strings.GetString("ContainerCopyIssueFolderMissing");
            return false;
        }

        Issue = "";
        linuxPath = ContainerCopyCommandBuilder.NormalizeLinuxPath(Path, allowRoot: false);
        return true;
    }

    public void ClearIssue() => Issue = "";
}

/// <summary>The input of a copy into a container: a file or folder of this PC, its plan, and a folder in the container.</summary>
public sealed partial class ContainerCopyToViewModel(IUiStrings strings, ContainerSummary container) : ObservableObject
{
    public ContainerSummary Container { get; } = container;

    public string ContainerLabel => ContainerCopyText.ContainerLabel(strings, Container);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SourceText))]
    public partial string SourcePath { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPlan))]
    [NotifyPropertyChangedFor(nameof(PlanText))]
    public partial ContainerUploadPlan? Plan { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    public partial bool IsPlanning { get; private set; }

    [ObservableProperty]
    public partial string Folder { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasIssue))]
    public partial string Issue { get; private set; } = "";

    public bool IsIdle => !IsPlanning;
    public bool HasPlan => Plan is not null;
    public bool HasIssue => Issue.Length > 0;
    public string SourceText => SourcePath.Length > 0 ? SourcePath : strings.GetString("ContainerCopyToNoSource");

    public string PlanText => Plan is { } plan
        ? string.Format(CultureInfo.CurrentCulture, strings.GetString("ContainerCopyToPlanSummary"),
            plan.FileCount, plan.FolderCount, RetainedSandboxStorageText.FormatSize(strings, plan.TotalBytes))
        : IsPlanning ? strings.GetString("ContainerCopyToChecking") : "";

    /// <summary>Walks the source once and keeps its plan, or the reason that it can't be copied.</summary>
    public async Task ChooseAsync(string path, IContainerFileCopier copier, CancellationToken cancellationToken)
    {
        SourcePath = path;
        Plan = null;
        Issue = "";
        IsPlanning = true;
        OnPropertyChanged(nameof(PlanText));
        try
        {
            Plan = await copier.PlanUploadAsync(path, cancellationToken).ConfigureAwait(true);
        }
        catch (ContainerUploadRefusedException refusal)
        {
            Issue = ContainerCopyText.UploadRefusal(strings, refusal.Reason);
        }
        finally
        {
            IsPlanning = false;
            OnPropertyChanged(nameof(PlanText));
        }
    }

    public bool TryCheck(out string linuxFolder)
    {
        linuxFolder = "";
        if (Plan is null)
        {
            Issue = strings.GetString("ContainerCopyIssueNoSource");
            return false;
        }

        var issue = ContainerCopyPathCheck.Check(Folder, allowRoot: true);
        if (issue != ContainerCopyPathIssue.None)
        {
            Issue = ContainerCopyPathCheck.Message(strings, issue);
            return false;
        }

        Issue = "";
        linuxFolder = ContainerCopyCommandBuilder.NormalizeLinuxPath(Folder, allowRoot: true);
        return true;
    }

    public void ClearIssue() => Issue = "";
}

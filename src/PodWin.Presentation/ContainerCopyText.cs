using System.Collections.Immutable;
using System.Globalization;
using PodWin.Core;
using PodWin.Core.ContainerCopy;

namespace PodWin.Presentation;

/// <summary>
/// Every text of a copy: the review, the progress and the result. A result never repeats anything that the container
/// said. A name that it names is the name that the person asked for, or a fixed word.
/// </summary>
public static class ContainerCopyText
{
    public static string ContainerLabel(IUiStrings strings, ContainerSummary container) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString("ContainerCopyContainerLabel"),
            ContainersViewModel.Display(container.Name, strings), ContainersViewModel.ShortId(container.Id));

    public static string Name(ContainerSummary container) =>
        string.IsNullOrWhiteSpace(container.Name) ? ContainersViewModel.ShortId(container.Id) : container.Name;

    public static string Size(IUiStrings strings, long bytes) => RetainedSandboxStorageText.FormatSize(strings, bytes);

    /// <summary>A limit that was chosen or fixed, in whole units when it is one: 1 GB and not 1.00 GB.</summary>
    public static string LimitText(IUiStrings strings, long bytes)
    {
        foreach (var (unit, key) in new[] { (1L << 30, "RetainedSandboxSizeGigabytes"), (1L << 20, "RetainedSandboxSizeMegabytes") })
            if (bytes >= unit && bytes % unit == 0)
                return string.Format(CultureInfo.CurrentCulture, strings.GetString(key), bytes / unit);
        return Size(strings, bytes);
    }

    public static ConsentContent FromReview(
        IUiStrings strings, RuntimeSession session, ContainerSummary container, string linuxPath, string targetFolder,
        long limitBytes, bool canMarkFiles = true) => new(
        strings.GetString("ContainerCopyFromReviewTitle"),
        ImmutableArray.Create<ConsentField>(
            new(strings.GetString("ContainerCopyFieldContainer"), Name(container)),
            new(strings.GetString("ContainerCopyFieldContainerId"), container.Id, true),
            new(strings.GetString("ContainerCopyFieldSession"), session.Name),
            new(strings.GetString("ContainerCopyFieldContainerPath"), linuxPath, true),
            new(strings.GetString("ContainerCopyFieldTargetFolder"), targetFolder, true),
            new(strings.GetString("ContainerCopyFieldLimit"), LimitText(strings, limitBytes))),
        // A drive that can't keep the mark of the web is said before the person confirms, in one more sentence.
        canMarkFiles
            ? strings.GetString("ContainerCopyFromReviewExplanation")
            : Join(strings.GetString("ContainerCopyFromReviewExplanation"), strings.GetString("ContainerCopyFromReviewNoMarks")),
        strings.GetString("ContainerCopyConfirm"),
        strings.GetString("ContainerCopyCancel"));

    public static ConsentContent ToReview(
        IUiStrings strings, RuntimeSession session, ContainerSummary container, ContainerUploadPlan plan, string linuxFolder) => new(
        strings.GetString("ContainerCopyToReviewTitle"),
        ImmutableArray.Create<ConsentField>(
            new(strings.GetString("ContainerCopyFieldSource"), plan.SourcePath, true),
            new(strings.GetString("ContainerCopyFieldContents"), string.Format(
                CultureInfo.CurrentCulture, strings.GetString("ContainerCopyContentsValue"),
                plan.FileCount, plan.FolderCount, Size(strings, plan.TotalBytes))),
            new(strings.GetString("ContainerCopyFieldContainer"), Name(container)),
            new(strings.GetString("ContainerCopyFieldContainerId"), container.Id, true),
            new(strings.GetString("ContainerCopyFieldSession"), session.Name),
            new(strings.GetString("ContainerCopyFieldContainerFolder"), linuxFolder, true)),
        plan.OnlineOnlyFiles > 0
            ? Join(strings.GetString("ContainerCopyToReviewExplanation"), OnlineOnly(strings, plan.OnlineOnlyFiles))
            : strings.GetString("ContainerCopyToReviewExplanation"),
        strings.GetString("ContainerCopyConfirm"),
        strings.GetString("ContainerCopyCancel"),
        ConsentTone.Caution,
        // One short line above the fields, and the description of Copy: at 200% text the long explanation, which says it
        // in full, can be below the fold.
        strings.GetString("ContainerCopyToReviewTag"));

    /// <summary>How many files are only online, in one sentence: Windows downloads them while PodWin copies, so the copy takes as long as that.</summary>
    private static string OnlineOnly(IUiStrings strings, int files) => string.Format(
        CultureInfo.CurrentCulture, strings.GetString(files == 1 ? "ContainerCopyOnlineOnlyOne" : "ContainerCopyOnlineOnlyMany"), files);

    public static string ProgressTitle(IUiStrings strings, bool fromContainer, ContainerSummary container) =>
        string.Format(CultureInfo.CurrentCulture,
            strings.GetString(fromContainer ? "ContainerCopyProgressTitleFrom" : "ContainerCopyProgressTitleTo"), Name(container));

    public static string Progress(IUiStrings strings, ContainerCopyProgress? progress)
    {
        if (progress is null)
            return strings.GetString("ContainerCopyProgressStarting");
        // A copy into a container first packs its files into a temporary file, and then sends that file.
        return progress.TotalBytes is { } total
            ? string.Format(CultureInfo.CurrentCulture,
                strings.GetString(progress.Preparing ? "ContainerCopyProgressPreparing" : "ContainerCopyProgressOf"),
                Size(strings, progress.Bytes), Size(strings, total))
            : string.Format(CultureInfo.CurrentCulture, strings.GetString("ContainerCopyProgressSoFar"),
                progress.Files, Size(strings, progress.Bytes));
    }

    public static string ClashMessage(IUiStrings strings, ContainerCopyClash clash, string folder) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString("ContainerCopyClashMessage"), clash.Name, folder);

    public static string ClashExplanation(IUiStrings strings, ContainerCopyClash clash) =>
        strings.GetString(clash.CanReplace ? "ContainerCopyClashExplanation" : "ContainerCopyClashExplanationNoReplace");

    public static OperationReport Unavailable(IUiStrings strings) => Report(
        OperationResult.NeedsAttention, strings.GetString("ContainerCopyUnavailableTitle"),
        Join(strings.GetString("ContainerCopyUnavailableDetail"), strings.GetString("ContainerCopyTryAgain")));

    public static OperationReport ContainerGone(IUiStrings strings, ContainerSummary container) => Report(
        OperationResult.NeedsAttention, strings.GetString("ContainerCopyContainerGoneTitle"),
        Join(string.Format(CultureInfo.CurrentCulture, strings.GetString("ContainerCopyContainerGoneDetail"), Name(container)),
            strings.GetString("ContainerCopyRefreshHint")));

    public static OperationReport StoppedContainerBlocked(IUiStrings strings, ContainerSummary container) => Report(
        OperationResult.NeedsAttention, strings.GetString("ContainerCopyStoppedTitle"),
        string.Format(CultureInfo.CurrentCulture, strings.GetString("ContainerCopyStoppedDetail"), Name(container)));

    // A copy changes files in a container, which no list shows, so there is nothing for a refresh to find.
    private static OperationReport Report(OperationResult result, string title, string detail) =>
        new(result, title, detail, NothingChanged: true);

    public static OperationReport FromResult(
        IUiStrings strings, ContainerSummary container, string linuxPath, ContainerDownloadResult result, long limitBytes)
    {
        // A copy that was refused before any file was written never made a temporary folder, so it says nothing of one.
        var cleanup = result.Cleanup;
        var cleanupText = cleanup switch
        {
            null => "",
            { Succeeded: false } => string.Format(CultureInfo.CurrentCulture, strings.GetString("ContainerCopyCleanupFailed"), cleanup.Path),
            _ => strings.GetString("ContainerCopyCleanupDone")
        };
        switch (result.Status)
        {
            case ContainerCopyStatus.Completed:
                var detail = string.Format(CultureInfo.CurrentCulture, strings.GetString("ContainerCopyFromDoneDetail"),
                    ContainerCopyCommandBuilder.TopLevelName(linuxPath), Name(container), result.FinalPath,
                    result.Files, result.Folders, Size(strings, result.Bytes));
                return Report(
                    cleanup is { Succeeded: false } ? OperationResult.NeedsAttention : OperationResult.Succeeded,
                    strings.GetString("ContainerCopyFromDoneTitle"),
                    Join(detail,
                        result.KeptBoth ? strings.GetString("ContainerCopyKeptBoth") : "",
                        result.Replaced ? strings.GetString("ContainerCopyReplaced") : "",
                        result.MarksMissing > 0
                            ? string.Format(CultureInfo.CurrentCulture, strings.GetString("ContainerCopyMarksMissing"), result.MarksMissing)
                            : "",
                        result.AccessNotRestored ? strings.GetString("ContainerCopyAccessNotRestored") : "",
                        cleanupText));
            case ContainerCopyStatus.Canceled:
                return Report(OperationResult.Canceled, strings.GetString("ContainerCopyFromCanceledTitle"),
                    cleanup switch
                    {
                        null => strings.GetString("ContainerCopyRefusedUnchanged"),
                        { Succeeded: false } => string.Format(
                            CultureInfo.CurrentCulture, strings.GetString("ContainerCopyFromCanceledLeft"), cleanup.Path),
                        _ => strings.GetString("ContainerCopyFromCanceledDetail")
                    });
            case ContainerCopyStatus.Refused:
                return Report(OperationResult.NeedsAttention, strings.GetString(RefusedTitleKey(result)),
                    Join(DownloadRefusal(strings, result.Refusal, limitBytes),
                        strings.GetString("ContainerCopyRefusedUnchanged"), cleanupText));
            case ContainerCopyStatus.PathNotFound:
                return Report(OperationResult.NeedsAttention, strings.GetString("ContainerCopyFromNotFoundTitle"),
                    string.Format(CultureInfo.CurrentCulture, strings.GetString("ContainerCopyFromNotFoundDetail"), linuxPath));
            case ContainerCopyStatus.ContainerNotFound:
                return ContainerGone(strings, container);
            default:
                return Report(OperationResult.Failed, strings.GetString("ContainerCopyFromFailedTitle"),
                    Join(strings.GetString("ContainerCopyFromFailedDetail"), cleanupText, strings.GetString("ContainerCopyTryAgain")));
        }
    }

    private static string Join(params string[] sentences) => string.Join(' ', sentences.Where(sentence => sentence.Length > 0));

    // The container sent nothing before WSLc started, so a refusal then is about the folder or the name that was chosen,
    // and one about the disk or the folders that changed while WSLc ran says that PodWin stopped. Only what came out of
    // the container is "what the container sent".
    private static string RefusedTitleKey(ContainerDownloadResult result) =>
        !result.Started ? "ContainerCopyFromNotStartedTitle" :
        result.Refusal is ContainerCopyRefusal.FolderChanged or ContainerCopyRefusal.MarkNotSaved or
            ContainerCopyRefusal.NotEnoughSpace or ContainerCopyRefusal.TargetMissing or
            ContainerCopyRefusal.TargetInPodWinStorage
            ? "ContainerCopyPodWinStoppedTitle"
            : "ContainerCopyFromRefusedTitle";

    public static OperationReport ToResult(
        IUiStrings strings, ContainerSummary container, string linuxFolder, ContainerUploadPlan plan, ContainerUploadResult result)
    {
        // What may be in the container, and the file among it that may be cut off. Only a copy that started has either.
        var partial = Join(
            string.Format(CultureInfo.CurrentCulture, strings.GetString("ContainerCopyToPartial"), linuxFolder),
            result.IncompleteEntry is { } incomplete
                ? string.Format(
                    CultureInfo.CurrentCulture, strings.GetString("ContainerCopyToIncomplete"), linuxFolder.TrimEnd('/') + "/" + incomplete)
                : "");
        switch (result.Status)
        {
            case ContainerCopyStatus.Completed:
                return Report(OperationResult.Succeeded, strings.GetString("ContainerCopyToDoneTitle"),
                    string.Format(CultureInfo.CurrentCulture, strings.GetString("ContainerCopyToDoneDetail"),
                        plan.TopLevelName, linuxFolder, Name(container), result.Files, result.Folders,
                        Size(strings, result.Bytes)));
            case ContainerCopyStatus.Canceled:
                return Report(OperationResult.Canceled, strings.GetString("ContainerCopyToCanceledTitle"),
                    result.PartialCopyMayRemain ? partial : strings.GetString("ContainerCopyToRefusedUnchanged"));
            case ContainerCopyStatus.Refused:
                // Before anything was sent, PodWin didn't copy this. Once something was sent, PodWin stopped the copy.
                return Report(OperationResult.NeedsAttention,
                    strings.GetString(result.PartialCopyMayRemain ? "ContainerCopyPodWinStoppedTitle" : "ContainerCopyToRefusedTitle"),
                    UploadRefusal(strings, result.Refusal ?? ContainerUploadRefusal.SourceChanged) + " " +
                    (result.PartialCopyMayRemain ? partial : strings.GetString("ContainerCopyToRefusedUnchanged")));
            case ContainerCopyStatus.PathNotFound:
                return Report(OperationResult.NeedsAttention, strings.GetString("ContainerCopyToNotFoundTitle"),
                    string.Format(CultureInfo.CurrentCulture, strings.GetString("ContainerCopyToNotFoundDetail"), linuxFolder));
            case ContainerCopyStatus.ContainerNotFound:
                return ContainerGone(strings, container);
            default:
                return Report(OperationResult.Failed, strings.GetString("ContainerCopyToFailedTitle"),
                    Join(strings.GetString("ContainerCopyToFailedDetail"),
                        result.PartialCopyMayRemain ? partial : strings.GetString("ContainerCopyToRefusedUnchanged"),
                        strings.GetString("ContainerCopyTryAgain")));
        }
    }

    /// <summary>The reason for a refusal of what a container sent, in a few fixed texts. It never names anything from the container.</summary>
    public static string DownloadRefusal(IUiStrings strings, ContainerCopyRefusal? refusal, long limitBytes) => refusal switch
    {
        ContainerCopyRefusal.Symlink or ContainerCopyRefusal.Hardlink => strings.GetString("ContainerCopyReasonLink"),
        ContainerCopyRefusal.Device or ContainerCopyRefusal.SpecialFile => strings.GetString("ContainerCopyReasonDevice"),
        ContainerCopyRefusal.AbsoluteName or ContainerCopyRefusal.ParentFolder or ContainerCopyRefusal.InvalidName =>
            strings.GetString("ContainerCopyReasonNameEscapes"),
        ContainerCopyRefusal.UnexpectedTopLevel => strings.GetString("ContainerCopyReasonOtherName"),
        ContainerCopyRefusal.ReservedName or ContainerCopyRefusal.UnstorableName or ContainerCopyRefusal.NameNotUtf8 or
            ContainerCopyRefusal.NameTooLong or ContainerCopyRefusal.PathTooLong => strings.GetString("ContainerCopyReasonWindowsName"),
        ContainerCopyRefusal.CaseCollision or ContainerCopyRefusal.DuplicateName or ContainerCopyRefusal.NameConflict =>
            strings.GetString("ContainerCopyReasonSameName"),
        ContainerCopyRefusal.TooManyEntries => string.Format(CultureInfo.CurrentCulture,
            strings.GetString("ContainerCopyReasonTooManyEntries"), ContainerCopyLimits.DefaultMaxEntries),
        ContainerCopyRefusal.TooManyBytes => string.Format(CultureInfo.CurrentCulture,
            strings.GetString("ContainerCopyReasonTooManyBytes"), LimitText(strings, limitBytes)),
        ContainerCopyRefusal.NotEnoughSpace => string.Format(CultureInfo.CurrentCulture,
            strings.GetString("ContainerCopyReasonNoSpace"), LimitText(strings, ContainerCopyLimits.DefaultMinFreeBytes)),
        ContainerCopyRefusal.TargetMissing => strings.GetString("ContainerCopyReasonTargetMissing"),
        ContainerCopyRefusal.TargetInPodWinStorage => strings.GetString("ContainerCopyReasonTargetStorage"),
        ContainerCopyRefusal.FolderChanged => strings.GetString("ContainerCopyReasonFolderChanged"),
        ContainerCopyRefusal.MarkNotSaved => strings.GetString("ContainerCopyReasonMarkFailed"),
        ContainerCopyRefusal.DriveChangedSinceReview => strings.GetString("ContainerCopyReasonDriveChanged"),
        _ => strings.GetString("ContainerCopyReasonNotAnArchive")
    };

    public static string UploadRefusal(IUiStrings strings, ContainerUploadRefusal refusal) => refusal switch
    {
        ContainerUploadRefusal.SourceMissing => strings.GetString("ContainerCopyUploadReasonMissing"),
        ContainerUploadRefusal.SourceUnreadable => strings.GetString("ContainerCopyUploadReasonUnreadable"),
        ContainerUploadRefusal.SourceIsLink => strings.GetString("ContainerCopyUploadReasonLink"),
        ContainerUploadRefusal.SourceSpecialFile => strings.GetString("ContainerCopyUploadReasonSpecial"),
        ContainerUploadRefusal.SourceNotOnThisPc => strings.GetString("ContainerCopyUploadReasonOtherPc"),
        ContainerUploadRefusal.DriveRoot => strings.GetString("ContainerCopyUploadReasonDrive"),
        ContainerUploadRefusal.PodWinStorage => strings.GetString("ContainerCopyUploadReasonStorage"),
        ContainerUploadRefusal.TooManyEntries => string.Format(CultureInfo.CurrentCulture,
            strings.GetString("ContainerCopyUploadReasonTooMany"), ContainerCopyLimits.DefaultMaxEntries),
        ContainerUploadRefusal.FileTooLarge => string.Format(CultureInfo.CurrentCulture,
            strings.GetString("ContainerCopyUploadReasonTooLarge"), Size(strings, ContainerUploadLimits.DefaultMaxFileBytes)),
        ContainerUploadRefusal.NameNotRepresentable => strings.GetString("ContainerCopyUploadReasonName"),
        ContainerUploadRefusal.NamesTooLong => string.Format(CultureInfo.CurrentCulture,
            strings.GetString("ContainerCopyUploadReasonNamesTooLong"), LimitText(strings, ContainerUploadLimits.DefaultMaxTotalNameBytes)),
        ContainerUploadRefusal.NotEnoughSpace => string.Format(CultureInfo.CurrentCulture,
            strings.GetString("ContainerCopyUploadReasonNoSpace"), LimitText(strings, ContainerCopyLimits.DefaultMinFreeBytes)),
        ContainerUploadRefusal.TemporaryFileFailed => strings.GetString("ContainerCopyUploadReasonTemporaryFile"),
        _ => strings.GetString("ContainerCopyUploadReasonChanged")
    };
}

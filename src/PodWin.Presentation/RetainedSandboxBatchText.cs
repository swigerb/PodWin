using System.Globalization;
using PodWin.Core;

namespace PodWin.Presentation;

/// <summary>
/// The words of selecting several retained sandboxes and removing them after one review. The review keeps every sentence
/// of the review of one sandbox, and a result line is the line that one removal would show.
/// </summary>
public static class RetainedSandboxBatchText
{
    /// <summary>How many are selected and, after Select all, how many were left out. Empty when there is nothing to say.</summary>
    public static string Selection(IUiStrings strings, int selected, int leftOut)
    {
        if (selected == 0 && leftOut == 0)
            return "";
        var first = selected == 0
            ? strings.GetString("RetainedSandboxSelectedNone")
            : CountText.Format(selected, "RetainedSandboxSelectedOne", "RetainedSandboxSelectedMany", strings);
        return leftOut == 0
            ? first
            : first + " " + CountText.Format(leftOut, "RetainedSandboxLeftOutOne", "RetainedSandboxLeftOutMany", strings);
    }

    /// <summary>The one review of the whole removal: every ID, folder, file, size and last use, and the total.</summary>
    public static ConsentContent Review(IUiStrings strings, PodWinChannelCapabilities channel,
        IReadOnlyList<RetainedSandboxStorageEntry> entries, TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var provider = clock ?? TimeProvider.System;
        List<ConsentField> fields = [];
        long total = 0;
        foreach (var entry in entries)
        {
            var bytes = entry.AllocatedBytes ?? 0;
            total += bytes;
            var lastUsed = entry.LastUsed is { } value
                ? TimeZoneInfo.ConvertTime(value, provider.LocalTimeZone).ToString("g", CultureInfo.CurrentCulture)
                : strings.GetString("RetainedSandboxValueNotRecorded");
            var detail = Format(strings, "RetainedSandboxBatchItemDetail", Size(strings, bytes), lastUsed);
            fields.Add(new(
                Format(strings, "RetainedSandboxBatchFieldSandbox", AgentSandboxItemViewModel.ShortId(entry.SandboxId)),
                string.Join(Environment.NewLine,
                    entry.SandboxId.ToString("D"),
                    RetainedSandboxStorageText.Folder(channel.Channel, entry.SandboxId),
                    string.Join(", ", RetainedSandboxStorageText.ListedFiles(entry)),
                    detail),
                true));
        }
        fields.Add(new(strings.GetString("RetainedSandboxBatchFieldTotal"), Size(strings, total)));
        return new(
            CountText.Format(entries.Count, "RetainedSandboxBatchTitleOne", "RetainedSandboxBatchTitleMany", strings),
            [.. fields],
            strings.GetString("RetainedSandboxBatchExplanation"), strings.GetString("RetainedSandboxRemovePrimary"),
            strings.GetString("AgentSandboxConsentCancel"), ConsentTone.Caution,
            strings.GetString("RetainedSandboxRemoveTag"));
    }

    public static string Progress(IUiStrings strings, int position, int count) =>
        Format(strings, "RetainedSandboxBatchProgress", position, count);

    public static string Skipped(IUiStrings strings, Guid id) =>
        Format(strings, "RetainedSandboxBatchResultSkipped", AgentSandboxItemViewModel.ShortId(id));

    /// <summary>
    /// What the whole removal did. <paramref name="requested"/> is how many the person selected, and
    /// <paramref name="results"/> holds the sandboxes whose removal started. The size is what PodWin verified as removed.
    /// </summary>
    public static (string Text, RetainedStorageNoticeKind Kind) Summary(
        IUiStrings strings, int requested, IReadOnlyList<RetainedSandboxRemovalResult> results)
    {
        var removed = results.Count(result => result.Outcome == RetainedSandboxRemovalOutcome.Removed);
        var verified = results.Sum(result => result.BytesRemoved);
        var size = RetainedSandboxStorageText.FormatSize(strings, verified);
        if (removed == requested && requested > 0)
            return (removed == 1
                ? Format(strings, "RetainedSandboxBatchRemovedAllOne", size)
                : Format(strings, "RetainedSandboxBatchRemovedAllMany", removed, size),
                RetainedStorageNoticeKind.Success);
        if (removed > 0)
            return (Format(strings, "RetainedSandboxBatchRemovedSome", removed, requested, size),
                RetainedStorageNoticeKind.Warning);
        return verified > 0
            ? (Format(strings, "RetainedSandboxBatchRemovedPartialOnly", size), RetainedStorageNoticeKind.Warning)
            : (strings.GetString("RetainedSandboxBatchRemovedNothing"), RetainedStorageNoticeKind.Warning);
    }

    private static string Size(IUiStrings strings, long bytes) =>
        Format(strings, "RetainedSandboxValueSize", RetainedSandboxStorageText.FormatSize(strings, bytes), bytes);

    private static string Format(IUiStrings strings, string key, params object[] values) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString(key), values);
}

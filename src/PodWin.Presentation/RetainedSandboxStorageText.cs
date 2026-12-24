using System.Globalization;
using PodWin.Core;

namespace PodWin.Presentation;

public static class RetainedSandboxStorageText
{
    private static readonly string[] fileNames = ["owner-v2.json", @"storage\storage.vhdx", @"storage\swap.vhdx"];

    public static string DisplayRoot(RuntimeChannel channel) => channel switch
    {
        RuntimeChannel.Direct => @"%LOCALAPPDATA%\PodWin.Sandboxes.Direct",
        RuntimeChannel.Store => @"%USERPROFILE%\.podwin\PodWin.Sandboxes.Store",
        _ => throw new ArgumentOutOfRangeException(nameof(channel), channel, null)
    };
    public static string Folder(RuntimeChannel channel, Guid id) => DisplayRoot(channel) + @"\" + id.ToString("N");

    public static string FormatSize(IUiStrings strings, long bytes)
    {
        if (bytes < 1024) return string.Format(CultureInfo.CurrentCulture, strings.GetString("RetainedSandboxSizeBytes"), bytes);
        var unit = 0; var value = (decimal)bytes;
        while (value >= 1024 && unit < 4) { value /= 1024; unit++; }
        var decimals = value < 10 ? 2 : value < 100 ? 1 : 0;
        var scale = (decimal)Math.Pow(10, decimals);
        var text = (decimal.Truncate(value * scale) / scale).ToString(
            decimals == 2 ? "0.00" : decimals == 1 ? "0.0" : "N0", CultureInfo.CurrentCulture);
        var key = unit == 1 ? "RetainedSandboxSizeKilobytes" : unit == 2 ? "RetainedSandboxSizeMegabytes" :
            unit == 3 ? "RetainedSandboxSizeGigabytes" : "RetainedSandboxSizeTerabytes";
        return string.Format(CultureInfo.CurrentCulture, strings.GetString(key), text);
    }

    // The files that a removal deletes, in the order of the review, when the folder holds them.
    internal static IEnumerable<string> ListedFiles(RetainedSandboxStorageEntry entry) =>
        fileNames.Where(path => entry.Objects.Any(item => !item.IsDirectory &&
            item.RelativePath.Equals(path, StringComparison.Ordinal)));

    public static ConsentContent Consent(IUiStrings strings, PodWinChannelCapabilities channel,
        RetainedSandboxStorageEntry entry, TimeProvider? clock = null)
    {
        var provider = clock ?? TimeProvider.System;
        var files = ListedFiles(entry);
        var bytes = entry.AllocatedBytes ?? 0;
        var lastUsed = entry.LastUsed is { } value
            ? TimeZoneInfo.ConvertTime(value, provider.LocalTimeZone).ToString("g", CultureInfo.CurrentCulture)
            : strings.GetString("RetainedSandboxValueNotRecorded");
        return new(string.Format(CultureInfo.CurrentCulture, strings.GetString("RetainedSandboxRemoveTitle"),
            AgentSandboxItemViewModel.ShortId(entry.SandboxId)),
            [
                new(strings.GetString("AgentSandboxFieldId"), entry.SandboxId.ToString("D"), true),
                new(strings.GetString("RetainedSandboxFieldFolder"), Folder(channel.Channel, entry.SandboxId), true),
                new(strings.GetString("RetainedSandboxFieldFiles"), string.Join(Environment.NewLine, files), true),
                new(strings.GetString("RetainedSandboxFieldSize"),
                    string.Format(CultureInfo.CurrentCulture, strings.GetString("RetainedSandboxValueSize"),
                        FormatSize(strings, bytes), bytes)),
                new(strings.GetString("RetainedSandboxFieldLastUsed"), lastUsed)
            ],
            strings.GetString("RetainedSandboxRemoveExplanation"), strings.GetString("RetainedSandboxRemovePrimary"),
            strings.GetString("AgentSandboxConsentCancel"), ConsentTone.Caution,
            strings.GetString("RetainedSandboxRemoveTag"));
    }

    public static string Status(IUiStrings strings, RetainedSandboxStorageState state) => strings.GetString(state switch
    {
        RetainedSandboxStorageState.Removable => "RetainedSandboxStatusRemovable",
        RetainedSandboxStorageState.PartiallyRemoved => "RetainedSandboxStatusPartiallyRemoved",
        RetainedSandboxStorageState.InUse => "RetainedSandboxStatusInUse",
        RetainedSandboxStorageState.Unverifiable => "RetainedSandboxStatusUnverifiable",
        _ => "RetainedSandboxStatusUnreadable"
    });

    public static string Detail(IUiStrings strings, RetainedSandboxStorageEntry entry)
    {
        if (entry.State == RetainedSandboxStorageState.Removable) return "";
        var key = entry.State switch
        {
            RetainedSandboxStorageState.PartiallyRemoved => "RetainedSandboxDetailPartiallyRemoved",
            RetainedSandboxStorageState.InUse => "RetainedSandboxDetailInUse",
            RetainedSandboxStorageState.Unreadable => "RetainedSandboxDetailUnreadable",
            _ => entry.Issue switch
            {
                RetainedSandboxStorageIssue.Link => "RetainedSandboxDetailLink",
                RetainedSandboxStorageIssue.Permissions => "RetainedSandboxDetailPermissions",
                RetainedSandboxStorageIssue.UnexpectedContent => "RetainedSandboxDetailUnexpectedContent",
                RetainedSandboxStorageIssue.DiskIdentity => "RetainedSandboxDetailDiskIdentity",
                _ => "RetainedSandboxDetailOwnershipRecord"
            }
        };
        var detail = entry.State == RetainedSandboxStorageState.Unreadable
            ? string.Format(CultureInfo.CurrentCulture, strings.GetString(key), entry.ErrorCode ?? 0)
            : strings.GetString(key);
        return entry.State is RetainedSandboxStorageState.Unverifiable or RetainedSandboxStorageState.Unreadable
            ? detail + " " + strings.GetString("RetainedSandboxDetailManual") : detail;
    }

    public static string Caption(IUiStrings strings, RetainedSandboxStorageEntry entry, TimeZoneInfo zone)
    {
        if (entry.State is not (RetainedSandboxStorageState.Removable or RetainedSandboxStorageState.PartiallyRemoved) ||
            entry.AllocatedBytes is not { } bytes)
            return strings.GetString("RetainedSandboxCaptionSizeUnknown");
        var parts = new List<string>(2) { string.Format(CultureInfo.CurrentCulture,
            strings.GetString("RetainedSandboxCaptionSize"), FormatSize(strings, bytes)) };
        if (entry.LastUsed is { } lastUsed) parts.Add(string.Format(CultureInfo.CurrentCulture,
            strings.GetString("RetainedSandboxCaptionLastUsed"),
            TimeZoneInfo.ConvertTime(lastUsed, zone).ToString("g", CultureInfo.CurrentCulture)));
        return string.Join(strings.GetString("AgentSandboxCaptionSeparator"), parts);
    }

    public static (string Text, RetainedStorageNoticeKind Kind) Notice(
        IUiStrings strings, RetainedSandboxRemovalResult result)
    {
        var id = result.SandboxId.ToString("N")[..AgentSandboxItemViewModel.ShortIdLength];
        return result.Outcome switch
        {
            RetainedSandboxRemovalOutcome.Removed => (Format(strings, "RetainedSandboxResultRemoved",
                id, FormatSize(strings, result.BytesRemoved)), RetainedStorageNoticeKind.Success),
            RetainedSandboxRemovalOutcome.Incomplete when result.BytesRemaining.HasValue => (Format(strings,
                "RetainedSandboxResultIncomplete", id, FormatSize(strings, result.BytesRemoved),
                FormatSize(strings, result.BytesRemaining.Value), result.ErrorCode ?? 0),
                RetainedStorageNoticeKind.Warning),
            RetainedSandboxRemovalOutcome.Incomplete => (Format(strings, "RetainedSandboxResultIncompleteUnmeasured",
                id, FormatSize(strings, result.BytesRemoved), result.ErrorCode ?? 0), RetainedStorageNoticeKind.Warning),
            RetainedSandboxRemovalOutcome.Canceled => (strings.GetString("RetainedSandboxResultCanceled"),
                RetainedStorageNoticeKind.Informational),
            RetainedSandboxRemovalOutcome.Refused => Refusal(strings, result.SandboxId, result.Refusal, result.ErrorCode),
            _ => (Format(strings, "RetainedSandboxResultFailed", id, result.ErrorCode ?? 0),
                RetainedStorageNoticeKind.Error)
        };
    }

    public static (string Text, RetainedStorageNoticeKind Kind) Refusal(IUiStrings strings, Guid id,
        RetainedSandboxRemovalRefusal refusal, int? errorCode)
    {
        var shortId = id.ToString("N")[..AgentSandboxItemViewModel.ShortIdLength];
        return refusal == RetainedSandboxRemovalRefusal.Unreadable
            ? (Format(strings, "RetainedSandboxCheckFailed", shortId, errorCode ?? 0), RetainedStorageNoticeKind.Error)
            : (Format(strings, "RetainedSandboxRefused" + refusal, shortId), RetainedStorageNoticeKind.Informational);
    }
    private static string Format(IUiStrings strings, string key, params object[] values) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString(key), values);
}

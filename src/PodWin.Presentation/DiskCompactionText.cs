using System.Globalization;
using PodWin.Core;

namespace PodWin.Presentation;

/// <summary>
/// The words of compacting a disk: why it is off, the one review, what it is doing, why PodWin refused, and what it did. A
/// result that knows how the compaction ended says the sizes on disk before and after, and says so when nothing could be
/// freed. A result of a compaction whose end PodWin couldn't tell says that, and claims no size.
/// </summary>
public static class DiskCompactionText
{
    public static string Off(IUiStrings strings, DiskCompactionUnavailableReason reason) => strings.GetString(reason switch
    {
        DiskCompactionUnavailableReason.NotTheStoreApp => "StorageCompactOffNotStore",
        DiskCompactionUnavailableReason.PcTypeNotQualified => "StorageCompactOffPcType",
        DiskCompactionUnavailableReason.WindowsBuildNotQualified => "StorageCompactOffWindowsBuild",
        DiskCompactionUnavailableReason.NotYetProvenWithThisSdk => "StorageCompactOffSdk",
        _ => "StorageCompactOffNotProven"
    });

    /// <summary>The session or the sandbox, as a phrase that fits after "the disk of".</summary>
    public static string TargetName(IUiStrings strings, DiskCompactionTarget target) =>
        target.Kind == DiskCompactionTargetKind.Session
            ? strings.GetString("StorageCompactTargetSession")
            : Format(strings, "StorageCompactTargetSandbox", AgentSandboxItemViewModel.ShortId(target.SandboxId ?? Guid.Empty));

    public static string Name(IUiStrings strings, DiskCompactionTarget target) =>
        Format(strings, "StorageCompactName", TargetName(strings, target));

    public static string Checking(IUiStrings strings, DiskCompactionTarget target) =>
        Format(strings, "StorageCompactChecking", TargetName(strings, target));

    public static string Running(IUiStrings strings, DiskCompactionTarget target, int? percent) => percent is { } value
        ? Format(strings, "StorageCompactRunningPercent", TargetName(strings, target), value)
        : Format(strings, "StorageCompactRunning", TargetName(strings, target));

    public static string Canceling(IUiStrings strings) => strings.GetString("StorageCompactCanceling");

    /// <summary>
    /// The file that the review names, the way the review of removing retained data names its folder: with the folder of the
    /// channel and never the user name.
    /// </summary>
    public static string DisplayPath(RuntimeChannel channel, DiskCompactionTarget target) =>
        (target.Kind == DiskCompactionTargetKind.Session
            ? SessionRoot(channel)
            : RetainedSandboxStorageText.Folder(channel, target.SandboxId ?? Guid.Empty)) + @"\storage\storage.vhdx";

    private static string SessionRoot(RuntimeChannel channel) => channel switch
    {
        RuntimeChannel.Direct => @"%LOCALAPPDATA%\PodWin.Sessions.Direct",
        RuntimeChannel.Store => @"%USERPROFILE%\.podwin\PodWin.Sessions.Store",
        _ => throw new ArgumentOutOfRangeException(nameof(channel), channel, null)
    };

    /// <summary>The one review. Cancel is the default, and nothing here says that something is deleted, because nothing is.</summary>
    public static ConsentContent Review(
        IUiStrings strings, PodWinChannelCapabilities channel, DiskCompactionDisk disk, TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(disk);
        var provider = clock ?? TimeProvider.System;
        var lastUsed = disk.LastUsed is { } value
            ? TimeZoneInfo.ConvertTime(value, provider.LocalTimeZone).ToString("g", CultureInfo.CurrentCulture)
            : strings.GetString("RetainedSandboxValueNotRecorded");
        return new(
            Format(strings, "StorageCompactTitle", TargetName(strings, disk.Target)),
            [
                new(strings.GetString("StorageCompactFieldDisk"), DisplayPath(channel.Channel, disk.Target), true),
                new(strings.GetString("StorageCompactFieldSize"), Format(strings, "RetainedSandboxValueSize",
                    RetainedSandboxStorageText.FormatSize(strings, disk.AllocatedBytes), disk.AllocatedBytes)),
                new(strings.GetString("RetainedSandboxFieldLastUsed"), lastUsed)
            ],
            strings.GetString("StorageCompactExplanation"), strings.GetString("StorageCompactPrimary"),
            strings.GetString("AgentSandboxConsentCancel"), ConsentTone.Informational);
    }

    /// <summary>The person looked at the review and chose Cancel. Nothing was opened.</summary>
    public static OperationReport Declined(IUiStrings strings) =>
        new(OperationResult.NotStarted, strings.GetString("StorageCompactCanceledTitle"),
            strings.GetString("StorageCompactDeclinedDetail"), NothingChanged: true);

    public static OperationReport Refused(
        IUiStrings strings, DiskCompactionTarget target, DiskCompactionRefusal refusal, int? errorCode) =>
        new(OperationResult.NeedsAttention, strings.GetString("StorageCompactRefusedTitle"),
            Refusal(strings, target, refusal, errorCode), NothingChanged: true);

    /// <summary>What a compaction did. None of it deletes anything, so none of it needs the list to be read again.</summary>
    public static OperationReport Report(IUiStrings strings, DiskCompactionTarget target, DiskCompactionResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var name = TargetName(strings, target);
        string Size(long bytes) => RetainedSandboxStorageText.FormatSize(strings, bytes);
        return result.Outcome switch
        {
            DiskCompactionOutcome.Freed => new(OperationResult.Succeeded, strings.GetString("StorageCompactFreedTitle"),
                Format(strings, "StorageCompactFreedDetail", name, Size(result.BytesBefore), Size(result.BytesAfter),
                    Size(result.BytesFreed)), NothingChanged: true),
            DiskCompactionOutcome.NothingFreed => new(OperationResult.NeedsAttention,
                strings.GetString("StorageCompactNothingTitle"),
                Format(strings, "StorageCompactNothingDetail", name, Size(result.BytesAfter)), NothingChanged: true),
            DiskCompactionOutcome.Canceled => new(OperationResult.Canceled, strings.GetString("StorageCompactCanceledTitle"),
                result.BytesBefore == result.BytesAfter
                    ? Format(strings, "StorageCompactCanceledUnchanged", name, Size(result.BytesAfter))
                    : Format(strings, "StorageCompactCanceledDetail", name, Size(result.BytesBefore), Size(result.BytesAfter)),
                NothingChanged: true),
            DiskCompactionOutcome.Refused => Refused(strings, target, result.Refusal, result.ErrorCode),
            // PodWin lost track of Windows' progress. It says so and claims no size, because it doesn't know the end.
            DiskCompactionOutcome.Unknown => new(OperationResult.Unknown, strings.GetString("StorageCompactUnknownTitle"),
                strings.GetString("StorageCompactUnknownDetail"), NothingChanged: true),
            _ => new(OperationResult.Failed, strings.GetString("StorageCompactFailedTitle"),
                Format(strings, "StorageCompactFailedDetail", name, result.ErrorCode ?? 0, Size(result.BytesBefore),
                    Size(result.BytesAfter)), NothingChanged: true)
        };
    }

    /// <summary>Why PodWin did not compact a disk. Every reason ends with what is true: nothing was changed.</summary>
    public static string Refusal(
        IUiStrings strings, DiskCompactionTarget target, DiskCompactionRefusal refusal, int? errorCode) =>
        Format(strings, refusal switch
        {
            DiskCompactionRefusal.SessionHeld => "StorageCompactRefusedSessionHeld",
            DiskCompactionRefusal.Live => "StorageCompactRefusedLive",
            DiskCompactionRefusal.InUse => "StorageCompactRefusedInUse",
            DiskCompactionRefusal.Registered => "StorageCompactRefusedRegistered",
            DiskCompactionRefusal.RegistrationUnknown => "StorageCompactRefusedRegistrationUnknown",
            DiskCompactionRefusal.NotFound => "StorageCompactRefusedNotFound",
            DiskCompactionRefusal.NoDisk => "StorageCompactRefusedNoDisk",
            DiskCompactionRefusal.Unverifiable => "StorageCompactRefusedUnverifiable",
            DiskCompactionRefusal.StorageUnavailable => "StorageCompactRefusedStorageUnavailable",
            DiskCompactionRefusal.Changed => "StorageCompactRefusedChanged",
            DiskCompactionRefusal.NotQualified => "StorageCompactOffNotProven",
            _ => "StorageCompactRefusedUnreadable"
        }, TargetName(strings, target), errorCode ?? 0);

    private static string Format(IUiStrings strings, string key, params object[] values) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString(key), values);
}

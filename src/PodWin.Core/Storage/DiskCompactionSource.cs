using System.ComponentModel;
using System.Runtime.Versioning;

namespace PodWin.Core;

/// <summary>
/// Finds the disks that a compaction could work on. The PodWin session is the one that the session storage proves is
/// PodWin's (a retained, validated owner), and a retained sandbox is one that passed the checks of its removal. This class only
/// reads: every file is opened for its attributes, so it never conflicts with another program that shares the disk, and it
/// opens no virtual disk.
/// </summary>
/// <param name="sessionStorage">The session storage, which says whether a retained session is PodWin's and what it is called.</param>
/// <param name="sessionDirectory">The session's folder. Empty when the storage is unavailable on this launch.</param>
/// <param name="sandboxDirectory">The folder that holds one folder for each sandbox. Empty when it is unavailable.</param>
[SupportedOSPlatform("windows")]
public sealed class DiskCompactionSource(
    ISessionStorage sessionStorage, string sessionDirectory, string sandboxDirectory) : IDiskCompactionSource
{
    private const string storageName = "storage", diskName = "storage.vhdx";

    public DiskCompactionDiskLookup FindSessionDisk(CancellationToken token)
    {
        if (string.IsNullOrEmpty(sessionDirectory))
            return Refusal(DiskCompactionRefusal.StorageUnavailable);
        try
        {
            var request = sessionStorage.ReadRetainedSessionRequest();
            if (request is null)
                return Refusal(DiskCompactionRefusal.NotFound);
            switch (sessionStorage.ProbeRetainedSession(request))
            {
                case RetainedSessionProbeResult.Reusable:
                    break;
                case RetainedSessionProbeResult.None:
                    return Refusal(DiskCompactionRefusal.NotFound);
                case RetainedSessionProbeResult.EmptyPrivateRoot:
                    return Refusal(DiskCompactionRefusal.NoDisk);
                case RetainedSessionProbeResult.Unusable:
                    return Refusal(DiskCompactionRefusal.Unverifiable);
                default:
                    // PodWin could not open the storage right now, because something has it.
                    return Refusal(DiskCompactionRefusal.InUse);
            }
            token.ThrowIfCancellationRequested();
            return Describe(Path.Combine(sessionDirectory, storageName, diskName),
                DiskCompactionTarget.ForSession, request.Name);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is Win32Exception or UnauthorizedAccessException)
        {
            return Refusal(DiskCompactionRefusal.Unreadable, DiskFileProbe.HResult(ex));
        }
        catch (IOException)
        {
            // The ownership record or the folder is not the valid one of a retained session.
            return Refusal(DiskCompactionRefusal.Unverifiable);
        }
    }

    public string? SandboxDiskPath(Guid sandboxId) =>
        string.IsNullOrEmpty(sandboxDirectory)
            ? null
            : Path.Combine(sandboxDirectory, sandboxId.ToString("N"), storageName, diskName);

    private static DiskCompactionDiskLookup Describe(string path, DiskCompactionTarget target, string registeredName)
    {
        using var handle = DiskFileProbe.Open(
            path, DiskFileProbe.ReadAttributes, FileShare.ReadWrite | FileShare.Delete, out var error);
        if (handle is null)
            return error switch
            {
                2 or 3 => Refusal(DiskCompactionRefusal.NoDisk),
                32 or 33 => Refusal(DiskCompactionRefusal.InUse),
                _ => Refusal(DiskCompactionRefusal.Unreadable, DiskFileProbe.HResult((uint)error))
            };
        var state = DiskFileProbe.Describe(handle);
        if (state.DeletePending)
            return Refusal(DiskCompactionRefusal.NoDisk);
        if (state.IsDirectory || state.IsLink)
            return Refusal(DiskCompactionRefusal.Unverifiable);
        return new(DiskCompactionRefusal.None,
            new(target, path, state.VolumeSerial, state.FileIndex, state.AllocatedBytes, state.LastWrite, registeredName),
            null);
    }

    private static DiskCompactionDiskLookup Refusal(DiskCompactionRefusal refusal, int? errorCode = null) =>
        new(refusal, null, errorCode);
}

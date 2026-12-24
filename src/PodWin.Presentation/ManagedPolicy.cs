using System.Collections.Immutable;
using PodWin.Core.Policy;

namespace PodWin.Presentation;

/// <summary>What WSLc itself said about WSL containers the last time PodWin asked it.</summary>
public enum WslcContainersAnswer
{
    /// <summary>WSLc has not answered since PodWin asked it, or PodWin has not asked it.</summary>
    None,

    /// <summary>WSLc did something that needs WSL containers to be allowed.</summary>
    Accepted,

    /// <summary>WSLc refused, because the organization turned off WSL containers (0x8004060C).</summary>
    Refused
}

/// <summary>
/// The WSL policy of the person's organization, as PodWin last read it. PodWin reads it only when someone asks: when the
/// Environment page opens, when the person chooses Refresh, and when PodWin checks for sessions. It has no timer and no
/// watcher. A read touches only a registry key: it starts no VM, uses no network and changes nothing.
/// </summary>
/// <remarks>
/// WSLc's answer wins. PodWin's own reading only explains early, before WSLc has answered, so no reading replaces an
/// answer: it counts until WSLc is asked again. Use it on the UI thread only.
/// </remarks>
public sealed class ManagedPolicy(Func<WslPolicySnapshot> read)
{
    /// <summary>A reading in which no policy is set. A caller that has no registry to read uses it.</summary>
    public static WslPolicySnapshot NothingSet() => new(
        new(WslPolicyState.NotConfigured), new(WslPolicyState.NotConfigured), RegistryAllowlist.NotConfigured);

    /// <summary>The latest reading, or null until the first one.</summary>
    public WslPolicySnapshot? Snapshot { get; private set; }

    public WslcContainersAnswer Answer { get; private set; }

    /// <summary>How many times the policy was read. A test or a status line can tell that a read happened.</summary>
    public int Reads { get; private set; }

    public event EventHandler? Changed;

    /// <summary>
    /// Reads the policy now. A read that fails is never shown as a policy that is not set: every policy is then
    /// <see cref="WslPolicyState.CouldNotRead"/>. The answer of WSLc stays as it is.
    /// </summary>
    public void Refresh()
    {
        Snapshot = ReadOrUnreadable();
        Reads++;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Records what WSLc answered. It counts until WSLc is asked again.</summary>
    public void NoteAnswer(WslcContainersAnswer answer)
    {
        if (answer == Answer)
            return;
        Answer = answer;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>WSLc is about to be asked again, so what it said before no longer counts.</summary>
    public void ForgetAnswer() => NoteAnswer(WslcContainersAnswer.None);

    private WslPolicySnapshot ReadOrUnreadable()
    {
        try
        {
            return read();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            var failed = new WslPolicyValue(WslPolicyState.CouldNotRead, WslPolicyReadFailure.Failed);
            return new(failed, failed, new RegistryAllowlist(
                RegistryAllowlistState.CouldNotRead, ImmutableArray<RegistryAllowlistEntry>.Empty, WslPolicyReadFailure.Failed));
        }
    }
}

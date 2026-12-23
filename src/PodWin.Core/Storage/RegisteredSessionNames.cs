using System.Collections.Immutable;

namespace PodWin.Core;

/// <summary>
/// What WSLc lists right now, or why that isn't known. One read answers the question for any number of names, so a check of
/// several sandboxes asks WSLc once. The removal of retained data and the compaction of a disk ask it in the same way.
/// </summary>
internal readonly record struct RegisteredSessionNames(
    ImmutableArray<string?> Names, RetainedSandboxRemovalRefusal Failure, int? FailureCode)
{
    public RetainedSandboxRemovalCheck Check(Guid id) => Check(id.ToString("N"));

    public RetainedSandboxRemovalCheck Check(string name)
    {
        if (Failure != RetainedSandboxRemovalRefusal.None)
            return new(null, Failure, FailureCode);
        var count = Names.Count(item => string.Equals(item, name, StringComparison.OrdinalIgnoreCase));
        return new(null, count switch
        {
            0 => RetainedSandboxRemovalRefusal.None,
            1 => RetainedSandboxRemovalRefusal.Registered,
            _ => RetainedSandboxRemovalRefusal.RegistrationUnknown
        }, null);
    }

    public static async Task<RegisteredSessionNames> ReadAsync(
        IRuntimePrerequisites prerequisites, WslcClient discovery, CancellationToken token)
    {
        try
        {
            var prerequisite = await prerequisites.CheckAsync(RuntimeOperation.Discover, token).ConfigureAwait(false);
            if (!prerequisite.IsReady)
                return new([], RetainedSandboxRemovalRefusal.RegistrationUnknown,
                    prerequisite.Issues.FirstOrDefault(issue => issue.HResult.HasValue)?.HResult);
            var environment = await discovery.DiscoverAsync(token).ConfigureAwait(false);
            if (!RuntimeCapabilities.IsReviewedSandboxClientVersion(environment.ClientVersion))
                return new([], RetainedSandboxRemovalRefusal.RegistrationUnknown, null);
            return new([.. environment.Sessions.Select(item => item.Name)], RetainedSandboxRemovalRefusal.None, null);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex) { return new([], RetainedSandboxRemovalRefusal.RegistrationUnknown, ex.HResult); }
    }
}

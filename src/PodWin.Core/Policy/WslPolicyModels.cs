using System.Collections.Immutable;

namespace PodWin.Core.Policy;

/// <summary>
/// What one Windows policy says. The four states are never merged: a policy that is not set is not the same as a policy that
/// is set to allow, and neither is the same as a policy that could not be read.
/// </summary>
public enum WslPolicyState
{
    NotConfigured,
    Allowed,
    Blocked,
    CouldNotRead
}

public enum WslPolicyReadFailure
{
    None,
    AccessDenied,
    /// <summary>The value is not a DWORD.</summary>
    WrongType,
    /// <summary>The value is a DWORD other than 0 or 1.</summary>
    InvalidValue,
    Failed
}

public sealed record WslPolicyValue(WslPolicyState State, WslPolicyReadFailure Failure = WslPolicyReadFailure.None);

public enum RegistryAllowlistState
{
    NotConfigured,
    Configured,
    CouldNotRead
}

/// <summary>One value of the registry allowlist. <see cref="NeedsExpansion"/> marks text that WSL expands with the environment of its service.</summary>
public sealed record RegistryAllowlistEntry(string Value, bool NeedsExpansion);

/// <summary>
/// The allowlist of container registries. The record never prints the registry names, so a diagnostic cannot leak them.
/// </summary>
public sealed record RegistryAllowlist(
    RegistryAllowlistState State,
    ImmutableArray<RegistryAllowlistEntry> Entries,
    WslPolicyReadFailure Failure = WslPolicyReadFailure.None)
{
    public static RegistryAllowlist NotConfigured { get; } = new(RegistryAllowlistState.NotConfigured, []);

    public static RegistryAllowlist CouldNotRead(WslPolicyReadFailure failure) =>
        new(RegistryAllowlistState.CouldNotRead, [], failure);

    private bool PrintMembers(System.Text.StringBuilder builder)
    {
        builder.Append("State = ").Append(State).Append(", Failure = ").Append(Failure);
        return true;
    }
}

public enum RegistryAccess
{
    Allowed,
    Blocked,
    /// <summary>The policy cannot be read or needs the environment of WSL, so WSLc decides.</summary>
    Unknown
}

public sealed record WslPolicySnapshot(WslPolicyValue Containers, WslPolicyValue PrivilegedContainers, RegistryAllowlist Registries)
{
    /// <summary>
    /// Whether the allowlist lets WSLc pull from a registry server, as WSL decides it: with no allowlist every server is
    /// allowed; with one, a server is allowed only when it equals an entry, ignoring letter case and including the port.
    /// An entry is never rewritten, so <c>index.docker.io</c> and <c>registry-1.docker.io</c> are servers of their own; use
    /// <see cref="RegistryServer.FromReference"/> to find the server of a reference.
    /// </summary>
    public RegistryAccess EvaluateRegistry(string server)
    {
        ArgumentException.ThrowIfNullOrEmpty(server);
        switch (Registries.State)
        {
            case RegistryAllowlistState.CouldNotRead:
                return RegistryAccess.Unknown;
            case RegistryAllowlistState.NotConfigured:
                return RegistryAccess.Allowed;
        }
        if (Registries.Entries.Any(entry => !entry.NeedsExpansion && string.Equals(entry.Value, server, StringComparison.OrdinalIgnoreCase)))
            return RegistryAccess.Allowed;
        // PodWin cannot expand an entry as the WSL service would, and one might equal the server.
        return Registries.Entries.Any(entry => entry.NeedsExpansion) ? RegistryAccess.Unknown : RegistryAccess.Blocked;
    }
}

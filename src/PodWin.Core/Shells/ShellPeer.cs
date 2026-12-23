namespace PodWin.Core.Shells;

public enum ShellElevation
{
    Standard,
    Elevated,
    /// <summary>The token could not be read. A process of the same user that is elevated looks like this to one that is not.</summary>
    Unknown
}

/// <summary>What Windows says about the process at the other end of a pipe.</summary>
public sealed record ShellPeerIdentity(
    int ProcessId,
    string? UserSid,
    ShellElevation Elevation,
    string? PackageFamilyName,
    string? ImagePath,
    DateTimeOffset? StartedAt,
    bool IsRunning);

/// <summary>What the process at the other end has to be: same user, same elevation, same package, and this program.</summary>
public sealed record ShellPeerExpectation(
    string UserSid, ShellElevation Elevation, string? PackageFamilyName, string ImagePath);

public enum ShellPeerMismatch
{
    None,
    NotRunning,
    /// <summary>The process started after the connection, so its ID was reused and it is not the process that connected.</summary>
    StartedAfterConnect,
    Unverifiable,
    User,
    Elevation,
    Package,
    Image
}

/// <summary>The comparison behind both identity checks. It is pure, so tests cover every mismatch without a second process.</summary>
public static class ShellPeerPolicy
{
    public static ShellPeerMismatch Check(
        ShellPeerExpectation expected, ShellPeerIdentity actual, DateTimeOffset connectedAt)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(actual);
        if (!actual.IsRunning)
            return ShellPeerMismatch.NotRunning;
        if (actual.StartedAt is not { } started)
            return ShellPeerMismatch.Unverifiable;
        if (started > connectedAt)
            return ShellPeerMismatch.StartedAfterConnect;
        if (actual.Elevation == ShellElevation.Unknown)
            return ShellPeerMismatch.Elevation;
        if (actual.UserSid is null || !string.Equals(expected.UserSid, actual.UserSid, StringComparison.Ordinal))
            return ShellPeerMismatch.User;
        if (actual.Elevation != expected.Elevation)
            return ShellPeerMismatch.Elevation;
        if (!string.Equals(expected.PackageFamilyName, actual.PackageFamilyName, StringComparison.OrdinalIgnoreCase))
            return ShellPeerMismatch.Package;
        return SamePath(expected.ImagePath, actual.ImagePath) ? ShellPeerMismatch.None : ShellPeerMismatch.Image;
    }

    private static bool SamePath(string? expected, string? actual)
    {
        if (expected is null || actual is null || !Path.IsPathFullyQualified(expected) || !Path.IsPathFullyQualified(actual))
            return false;
        try
        {
            return string.Equals(Path.GetFullPath(expected), Path.GetFullPath(actual), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }
}

public sealed class ShellPeerException(string message, Exception? innerException = null)
    : Exception(message, innerException);

/// <summary>A peer process. It keeps its handle open from the identity check until the shell request is sent.</summary>
public interface IShellPeer : IDisposable
{
    ShellPeerIdentity Identity { get; }

    bool IsStillRunning();
}

public interface IShellPeerInspector
{
    ShellPeerIdentity InspectSelf();

    /// <exception cref="ShellPeerException">The process could not be opened or read.</exception>
    IShellPeer Open(int processId);
}

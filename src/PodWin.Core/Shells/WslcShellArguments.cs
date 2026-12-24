namespace PodWin.Core.Shells;

/// <summary>
/// The one place that builds the <c>wslc</c> arguments of a shell. The broker passes them to
/// <c>ProcessStartInfo.ArgumentList</c>, so no value is ever parsed by a shell.
/// </summary>
public static class WslcShellArguments
{
    /// <summary>
    /// <c>--session &lt;name&gt; container exec --interactive --tty &lt;full id&gt; &lt;shell&gt;</c>. The user is never set:
    /// the shell runs as the container's configured user.
    /// </summary>
    public static IReadOnlyList<string> Build(string sessionName, string containerId, string shellPath)
    {
        if (!ShellInput.IsValidSessionName(sessionName))
            throw new ArgumentException("Select an exact existing session.", nameof(sessionName));
        if (!ShellInput.IsValidContainerId(containerId))
            throw new ArgumentException("Select a full container ID.", nameof(containerId));
        if (!ShellInput.IsValidShellPath(shellPath))
            throw new ArgumentException("A shell path starts with / and has no control characters.", nameof(shellPath));
        return Array.AsReadOnly(
            ["--session", sessionName, "container", "exec", "--interactive", "--tty", containerId, shellPath]);
    }
}

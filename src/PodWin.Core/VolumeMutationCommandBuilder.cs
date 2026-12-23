namespace PodWin.Core;

/// <summary>
/// Builds the reviewed exact-session volume removal argv with --session first; it never includes force.
/// Grammar is pinned to microsoft/WSL 42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0:
/// <see href="https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/wslc/commands/VolumeCommand.h#L49-L53">VolumeCommand.h</see>
/// defines remove (aliases delete/rm);
/// <see href="https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/wslc/commands/VolumeRemoveCommand.cpp#L25-L32">VolumeRemoveCommand.cpp</see>
/// requires one or more volume names and declares optional force;
/// <see href="https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/wslc/arguments/ArgumentDefinitions.h#L130">ArgumentDefinitions.h</see>
/// defines the session argument, and its
/// <see href="https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/wslc/arguments/ArgumentDefinitions.h#L154">volume-name argument</see>
/// is positional.
/// Prune is intentionally not invoked: its pinned contract exposes all/filter/force,
/// not a confirmed exact-name set
/// (<see href="https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/wslc/commands/VolumePruneCommand.cpp#L27-L33">VolumePruneCommand.cpp</see>).
/// <see href="https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/wslc/services/VolumeService.cpp#L60-L63">VolumeService.cpp</see>
/// forwards removal to the runtime; its failures propagate through
/// <see href="https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/wslc/tasks/VolumeTasks.cpp#L144-L160">DeleteVolumes</see>.
/// </summary>
public static class VolumeMutationCommandBuilder
{
    public static IReadOnlyList<string> BuildRemove(
        RuntimeSession session, string exactVolumeName, RuntimeCapabilityContext capabilities)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(capabilities);
        ValidateVolumeName(exactVolumeName);
        if (session.Id < 0 || string.IsNullOrWhiteSpace(session.Name) || session.Name.StartsWith('-') ||
            session.Name.Any(char.IsControl))
            throw new ArgumentException("Select an exact existing session.", nameof(session));

        var capability = RuntimeCapabilities.Evaluate(capabilities, RuntimeOperation.VolumeRemove);
        if (!capability.IsAvailable)
            throw new NotSupportedException(string.Join(" ", capability.UnavailableReasons));

        return Array.AsReadOnly(new[] { "--session", session.Name, "volume", "remove", exactVolumeName });
    }

    /// <summary>
    /// Builds the one reviewed create argv: <c>--session</c> first, the driver, the size only for a VHD volume, then
    /// the exact name. It never includes force or prune. Option names come from microsoft/WSL 3.1.0:
    /// <see href="https://github.com/microsoft/WSL/blob/3.1.0/src/windows/wslc/commands/VolumeCreateCommand.cpp#L27-L35">VolumeCreateCommand.cpp</see>
    /// declares the name, <c>--driver</c> and <c>--opt</c>, and
    /// <see href="https://github.com/microsoft/WSL/blob/3.1.0/src/windows/wslcsession/WSLCVolumes.cpp#L118-L142">WSLCVolumes.cpp</see>
    /// accepts the drivers <c>guest</c> and <c>vhd</c> only.
    /// </summary>
    public static IReadOnlyList<string> BuildCreate(
        RuntimeSession session, VolumeCreateRequest request, RuntimeCapabilityContext capabilities)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(capabilities);
        if (VolumeCreateValidator.Validate(request).Count != 0)
            throw new ArgumentException("Select one valid volume to create.", nameof(request));
        if (session.Id < 0 || string.IsNullOrWhiteSpace(session.Name) || session.Name.StartsWith('-') ||
            session.Name.Any(char.IsControl))
            throw new ArgumentException("Select an exact existing session.", nameof(session));

        var capability = ResourceCreationCapability.Evaluate(capabilities);
        if (!capability.IsAvailable)
            throw new NotSupportedException(string.Join(" ", capability.UnavailableReasons));

        List<string> arguments = ["--session", session.Name, "volume", "create", "--driver", request.Driver];
        if (request.Type == VolumeType.Vhd)
            arguments.AddRange(["--opt", "SizeBytes=" + ResourceCreateOutcome.ToArgument(request.SizeBytes)]);
        arguments.Add(request.Name);
        return arguments.AsReadOnly();
    }

    internal static void ValidateVolumeName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (name.StartsWith('-') || name.Any(char.IsControl))
            throw new ArgumentException("Select an exact volume name.", nameof(name));
    }
}

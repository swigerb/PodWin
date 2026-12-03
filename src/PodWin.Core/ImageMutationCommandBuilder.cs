namespace PodWin.Core;

/// <summary>
/// Builds a reviewed exact-session image removal command from one exact full image ID.
/// The grammar is pinned to microsoft/WSL 42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0:
/// remove accepts one or more image positional arguments and optional force
/// (<see href="https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/wslc/commands/ImageRemoveCommand.cpp#L27-L33">ImageRemoveCommand.cpp</see>).
/// Runtime prune is never invoked because its arguments select by dangling/all/filter rather than
/// by an exact confirmed set
/// (<see href="https://github.com/microsoft/WSL/blob/42efa52b4cb21c10c9fb05b9e26d53d72e80c2d0/src/windows/wslc/commands/ImagePruneCommand.cpp#L27-L31">ImagePruneCommand.cpp</see>).
/// A prune preview is therefore executed as exact per-ID removals.
/// Force is included only for a plan whose user explicitly opted in to force.
/// Every removal disables parent pruning so that only the confirmed full ID can be affected.
/// </summary>
public static class ImageMutationCommandBuilder
{
    public static IReadOnlyList<string> BuildRemove(
        RuntimeSession session,
        string exactFullImageId,
        bool force,
        RuntimeCapabilityContext capabilities)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(capabilities);
        ValidateImageId(exactFullImageId);
        ValidateSession(session);
        var capability = RuntimeCapabilities.Evaluate(capabilities, RuntimeOperation.ImageRemove);
        if (!capability.IsAvailable)
            throw new NotSupportedException(string.Join(" ", capability.UnavailableReasons));

        List<string> arguments =
            ["--session", session.Name, "image", "remove", exactFullImageId, "--no-prune"];
        if (force)
            arguments.Add("--force");
        return arguments.AsReadOnly();
    }

    internal static void ValidateImageId(string imageId)
    {
        if (!ImageIdentity.IsFullDigest(imageId))
            throw new ArgumentException("Select one exact full image ID.", nameof(imageId));
    }

    internal static void ValidateSession(RuntimeSession session)
    {
        if (session.Id < 0 || string.IsNullOrWhiteSpace(session.Name) ||
            session.Name.StartsWith('-') || session.Name.Any(char.IsControl))
            throw new ArgumentException("Select an exact existing session.", nameof(session));
    }
}

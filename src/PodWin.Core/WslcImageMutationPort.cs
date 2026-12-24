namespace PodWin.Core;

/// <summary>
/// Binds image mutation to the exact reviewed session and capability snapshot used to create the UI plan.
/// </summary>
public sealed class WslcImageMutationPort : IImageMutationPort
{
    private readonly ICommandRunner runner;
    private readonly RuntimeSession session;
    private readonly RuntimeCapabilityContext capabilities;
    private readonly IImageTagOwner? tagOwner;

    /// <param name="tagOwner">
    /// The one way to send a tag to this session, through the SDK. Whoever makes the port gives it only for the PodWin session of
    /// a PC with a row in <see cref="ImageTagQualification"/>; for any other connection there is none, and a tag is not sent.
    /// </param>
    public WslcImageMutationPort(
        ICommandRunner runner,
        RuntimeSession session,
        RuntimeCapabilityContext capabilities,
        IImageTagOwner? tagOwner = null)
    {
        ArgumentNullException.ThrowIfNull(runner);
        this.runner = runner;
        this.session = session;
        this.capabilities = capabilities;
        this.tagOwner = tagOwner;
    }

    public Task<Inventory> ReadInventoryAsync(CancellationToken cancellationToken)
    {
        RequireCapability();
        return new WslcClient(runner).ReadInventoryAsync(session, cancellationToken);
    }

    public async Task<ImageMutationPortResult> RemoveImageAsync(
        string exactImageId,
        bool force,
        CancellationToken cancellationToken)
    {
        var arguments = ImageMutationCommandBuilder.BuildRemove(
            session, exactImageId, force, capabilities);
        var result = await runner.RunAsync(arguments, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            if (!force && IsInUse(result.StandardError))
                throw new ImageMutationInUseException();
            if (IsSessionNotFound(result.StandardError, session.Name))
                return new(ImageMutationItemStatus.Failed, ImageMutationErrorCodes.SessionNotFound);
            if (ContainsIgnoreCase(result.StandardError, "referenced in multiple repositories"))
                return new(ImageMutationItemStatus.Failed, ImageMutationErrorCodes.MultipleReferences);
            if (ContainsIgnoreCase(result.StandardError, "not found") ||
                ContainsIgnoreCase(result.StandardError, "no such image"))
                return new(ImageMutationItemStatus.Failed, ImageMutationErrorCodes.ImageNotFound);
            if (ContainsIgnoreCase(result.StandardError, "conflict"))
                return new(ImageMutationItemStatus.Failed, ImageMutationErrorCodes.ImageRemovalConflict);
            return new(ImageMutationItemStatus.Unknown, ImageMutationErrorCodes.UnknownRuntimeOutcome);
        }

        if (!string.IsNullOrWhiteSpace(result.StandardError))
            return new(ImageMutationItemStatus.Unknown, ImageMutationErrorCodes.UnknownRuntimeOutcome);
        var confirmed = result.StandardOutput.Split(
                ['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(line => line.EndsWith($": {exactImageId}", StringComparison.Ordinal));
        return confirmed
            ? new(ImageMutationItemStatus.Succeeded)
            : new(ImageMutationItemStatus.Unknown, ImageMutationErrorCodes.UnknownRuntimeOutcome);
    }

    /// <summary>
    /// Sends one tag through the owner of the SDK route. <see cref="ImageMutationItemStatus.Failed"/> means that nothing was
    /// sent, and its code says why. What the owner did after it handed the call to WSLc is never judged here: the list decides.
    /// </summary>
    public async Task<ImageMutationPortResult> TagImageAsync(
        string exactImageId,
        string targetReference,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateTagReferences(exactImageId, targetReference);
        if (tagOwner is null)
            return NotSent(ImageTagNotSentReasons.NoOwner);
        if (tagOwner.Target != session)
            return NotSent(ImageTagNotSentReasons.OwnerSessionMismatch);

        try
        {
            return await tagOwner.TagImageAsync(exactImageId, targetReference, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (ImageTagNotSentException error)
        {
            return NotSent(error.Reason);
        }
    }

    private static ImageMutationPortResult NotSent(string reason) => new(ImageMutationItemStatus.Failed, reason);

    private void RequireCapability()
    {
        var capability = RuntimeCapabilities.Evaluate(capabilities, RuntimeOperation.ImageRemove);
        if (!capability.IsAvailable)
            throw new NotSupportedException(string.Join(" ", capability.UnavailableReasons));
    }

    private static bool IsInUse(string error) =>
        ContainsIgnoreCase(error, "being used") ||
        ContainsIgnoreCase(error, "in use") ||
        ContainsIgnoreCase(error, "sharing violation");

    private static bool IsSessionNotFound(string error, string sessionName)
    {
        if (ContainsIgnoreCase(error, "no such session"))
            return true;
        return ContainsIgnoreCase(error, $"session {sessionName} not found") ||
            ContainsIgnoreCase(error, $"session '{sessionName}' not found") ||
            ContainsIgnoreCase(error, $"session \"{sessionName}\" not found");
    }

    private static bool ContainsIgnoreCase(string value, string text) =>
        value.Contains(text, StringComparison.OrdinalIgnoreCase);

    private static void ValidateTagReferences(string exactImageId, string targetReference)
    {
        if (!ImageIdentity.IsFullDigest(exactImageId))
            throw new ArgumentException("Select one exact full image identity.", nameof(exactImageId));
        if (!ImageReferenceValidator.IsValid(targetReference) ||
            ImageIdentity.IsFullDigest(targetReference) ||
            targetReference.Contains('@') ||
            targetReference.LastIndexOf(':') <= targetReference.LastIndexOf('/'))
        {
            throw new ArgumentException("Enter a valid image reference with an explicit tag.",
                nameof(targetReference));
        }
    }
}

/// <summary>
/// The way to send a tag to one session through the SDK. The owner of the PodWin session has it, and no other connection does.
/// </summary>
public interface IImageTagOwner
{
    /// <summary>The session that this owner sends to. A port refuses an owner of another session before it sends.</summary>
    RuntimeSession Target { get; }

    /// <summary>
    /// Hands the tag to WSLc once. A normal return means that the SDK call came back, which is not proof that the tag exists: the
    /// list read that follows decides. <see cref="ImageTagNotSentException"/> means that nothing was handed over. Any other
    /// exception means that the call may have gone out, so the outcome is unknown until the list says.
    /// </summary>
    Task<ImageMutationPortResult> TagImageAsync(
        string exactImageId,
        string targetReference,
        CancellationToken cancellationToken);
}

/// <summary>
/// An owner of a session that can tag an image through the SDK. The owner service wraps what it gives in a check of the session
/// at the moment of sending (<see cref="OwnedSessionService.ImageTagOwnerFor"/>).
/// </summary>
public interface IImageTagRoute
{
    /// <summary>The owner of the SDK route for <paramref name="target"/>, or null when this PC has no row to tag through it.</summary>
    IImageTagOwner? CreateImageTagOwner(RuntimeSession target);
}

/// <summary>
/// Why a tag was not sent. Each of these means that nothing went to WSLc, so none of them is an unknown outcome, and none of them
/// is followed by a read of the list.
/// </summary>
public static class ImageTagNotSentReasons
{
    /// <summary>The connection has no owner of the SDK route: it is not the PodWin session, or the PC has no row to tag.</summary>
    public const string NoOwner = "ImageTagNoOwner";

    /// <summary>The owner is the owner of another session than the one that was reviewed.</summary>
    public const string OwnerSessionMismatch = "ImageTagOwnerSessionMismatch";

    /// <summary>The session of the owner is gone, stopped or replaced at the moment of sending.</summary>
    public const string SessionGone = "ImageTagSessionGone";

    /// <summary>Another operation holds the owner at the moment of sending.</summary>
    public const string OwnerBusy = "ImageTagOwnerBusy";

    /// <summary>The owner stopped before it handed the call over, for a reason that has no name of its own.</summary>
    public const string NotSent = "ImageTagNotSent";
}

/// <summary>An owner throws it when it knows that it has handed nothing to WSLc. Nothing else says that.</summary>
public sealed class ImageTagNotSentException : InvalidOperationException
{
    public ImageTagNotSentException(string reason)
        : base("The tag was not sent: " + reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        Reason = reason;
    }

    /// <summary>One of <see cref="ImageTagNotSentReasons"/>.</summary>
    public string Reason { get; }
}

public static class ImageTagOwnerDispatch
{
    public static Task<ImageMutationPortResult> RunAsync(
        Func<ImageMutationPortResult> operation,
        CancellationToken cancellationToken) =>
        RunAsync(operation, beforeInnerCancellationCheck: null, cancellationToken);

    internal static Task<ImageMutationPortResult> RunAsync(
        Func<ImageMutationPortResult> operation,
        Action? beforeInnerCancellationCheck,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        return Task.Run(
            () =>
            {
                beforeInnerCancellationCheck?.Invoke();
                cancellationToken.ThrowIfCancellationRequested();
                return operation();
            },
            cancellationToken);
    }
}

namespace PodWin.Core;

/// <summary>
/// Binds image mutation to the exact reviewed session and capability snapshot used to create the UI plan.
/// </summary>
public sealed class WslcImageMutationPort : IImageMutationPort
{
    private readonly ICommandRunner runner;
    private readonly RuntimeSession session;
    private readonly RuntimeCapabilityContext capabilities;
    private readonly IImageTagOwner? sdkTagOwner;
    private readonly bool sdkTagQualified;

    public WslcImageMutationPort(
        ICommandRunner runner,
        RuntimeSession session,
        RuntimeCapabilityContext capabilities)
        : this(
            runner,
            session,
            capabilities,
            sdkTagOwner: null,
            WslcImageTagQualification.IsQualified)
    {
    }

    internal WslcImageMutationPort(
        ICommandRunner runner,
        RuntimeSession session,
        RuntimeCapabilityContext capabilities,
        IImageTagOwner? sdkTagOwner,
        bool sdkTagQualified)
    {
        ArgumentNullException.ThrowIfNull(runner);
        this.runner = runner;
        this.session = session;
        this.capabilities = capabilities;
        this.sdkTagOwner = sdkTagOwner;
        this.sdkTagQualified = sdkTagQualified;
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

    public async Task<ImageMutationPortResult> TagImageAsync(
        string exactImageId,
        string targetReference,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateTagReferences(exactImageId, targetReference);
        if (!sdkTagQualified || sdkTagOwner is null)
        {
            return new ImageMutationPortResult(
                ImageMutationItemStatus.Unknown, "ImageTagCliNotQualified");
        }
        if (sdkTagOwner.Target != session)
        {
            return new ImageMutationPortResult(
                ImageMutationItemStatus.Unknown, "ImageTagOwnerSessionMismatch");
        }

        return await sdkTagOwner.TagImageAsync(
                exactImageId, targetReference, cancellationToken)
            .ConfigureAwait(false);
    }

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

public interface IImageTagOwner
{
    RuntimeSession Target { get; }

    Task<ImageMutationPortResult> TagImageAsync(
        string exactImageId,
        string targetReference,
        CancellationToken cancellationToken);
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

internal static class WslcImageTagQualification
{
    public const bool IsQualified = false;
}

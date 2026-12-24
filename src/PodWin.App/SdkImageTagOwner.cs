using Microsoft.WSL.Containers;
using PodWin.Core;

namespace PodWin.App;

/// <summary>
/// The SDK route for a tag, for one session. It hands the call to the SDK once. A normal return is no proof that the tag exists,
/// and an exception from the SDK call is no proof that it does not: the list read that follows decides, so the owner judges
/// neither. The session that it sends to is looked at by the owner service (<see cref="OwnedSessionService.ImageTagOwnerFor"/>),
/// which wraps this owner.
/// </summary>
internal sealed class SdkImageTagOwner : IImageTagOwner
{
    private readonly Action<string, string, string> tagImage;

    public SdkImageTagOwner(
        RuntimeSession target,
        Session session)
        : this(
            target,
            CreateTagOperation(session))
    {
    }

    internal SdkImageTagOwner(
        RuntimeSession target,
        Action<string, string, string> tagImage)
    {
        Target = target;
        this.tagImage = tagImage
            ?? throw new ArgumentNullException(nameof(tagImage));
    }

    public RuntimeSession Target { get; }

    public Task<ImageMutationPortResult> TagImageAsync(
        string exactImageId,
        string targetReference,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!ImageUsage.IsFullDigest(exactImageId))
            throw new ArgumentException(
                "Select one exact full image identity.", nameof(exactImageId));
        int separator = targetReference?.LastIndexOf(':') ?? -1;
        if (targetReference is null ||
            !ImageReferenceValidator.IsValid(targetReference) ||
            ImageUsage.IsFullDigest(targetReference) ||
            targetReference.Contains('@') ||
            separator <= targetReference.LastIndexOf('/'))
        {
            throw new ArgumentException(
                "Enter a valid image reference with an explicit tag.",
                nameof(targetReference));
        }

        string repository = targetReference[..separator];
        string tag = targetReference[(separator + 1)..];
        return ImageTagOwnerDispatch.RunAsync(
            () =>
            {
                tagImage(exactImageId, repository, tag);
                return new ImageMutationPortResult(ImageMutationItemStatus.Succeeded);
            },
            cancellationToken);
    }

    private static Action<string, string, string> CreateTagOperation(Session session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return (exactImageId, repository, tag) =>
            session.TagImage(new TagImageOptions(exactImageId, repository, tag));
    }
}

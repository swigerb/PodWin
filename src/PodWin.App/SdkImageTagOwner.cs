using Microsoft.WSL.Containers;
using PodWin.Core;

namespace PodWin.App;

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

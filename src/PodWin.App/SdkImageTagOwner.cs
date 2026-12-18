using Microsoft.WSL.Containers;
using PodWin.Core;

namespace PodWin.App;

internal sealed class SdkImageTagOwner(
    RuntimeSession target,
    Session session) : IImageTagOwner
{
    private readonly Session session = session
        ?? throw new ArgumentNullException(nameof(session));
    public RuntimeSession Target { get; } = target;

    public Task<ImageMutationPortResult> TagImageAsync(
        string exactImageId,
        string targetReference,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!ImageUsage.IsFullDigest(exactImageId))
            throw new ArgumentException(
                "Select one exact full image identity.", nameof(exactImageId));
        int separator = targetReference.LastIndexOf(':');
        if (!ImageReferenceValidator.IsValid(targetReference) ||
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
                session.TagImage(new TagImageOptions(exactImageId, repository, tag));
                return new ImageMutationPortResult(ImageMutationItemStatus.Succeeded);
            },
            cancellationToken);
    }
}

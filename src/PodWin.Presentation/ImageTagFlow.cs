using PodWin.Core;

namespace PodWin.Presentation;

/// <summary>
/// The order of one reviewed tag. The list is read right before the change, a name that another image has is refused from that
/// list with the image's ID, the change is planned from that list, and the service reads it once more before it sends the tag.
/// The review was the person's consent for this image, this name and this session, so nothing here asks again, and nothing is
/// resolved or changed: a name that is not exactly the reviewed one never reaches the runtime.
/// </summary>
public static class ImageTagFlow
{
    public static async Task<ImageTagRun> RunAsync(
        IImageMutationPort port, string exactImageId, string reference, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(port);
        Inventory fresh;
        try
        {
            fresh = await port.ReadInventoryAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            // Nothing was sent, and the person is told so.
            return Stopped(ImageTagOutcomeFactory.NotStarted(exactImageId));
        }
        if (ImageTagHolder.Of(fresh, exactImageId, reference) is { } holder)
        {
            return new(ImageTagOutcomeFactory.HeldByAnotherImage(exactImageId), InventoryRefresh.NotRun,
                new(holder.Id, ImageTagHolder.OtherNameOf(fresh, holder, reference)));
        }

        ImageMutationPlan plan;
        try
        {
            plan = ImageMutationPlanner.CreateTagPlan(fresh, exactImageId, reference);
        }
        catch (ArgumentException)
        {
            // The image is no longer in the list, so what was reviewed is not what is there.
            return Stopped(ImageTagOutcomeFactory.PlanStale(exactImageId));
        }
        // The plan carries the name the way WSLc lists it. The review was about this exact text, so a plan with another text is
        // not the one that was reviewed, and nothing is sent.
        if (!string.Equals(plan.TargetReference, reference, StringComparison.Ordinal))
            return Stopped(ImageTagOutcomeFactory.NotStarted(exactImageId));

        var service = new ImageMutationService(port);
        try
        {
            return Stopped(await service.ExecuteAsync(plan, service.Confirm(plan), cancellationToken).ConfigureAwait(false));
        }
        catch (ImageMutationPlanStaleException)
        {
            return Stopped(ImageTagOutcomeFactory.PlanStale(exactImageId));
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            // The service reads before it sends, so a failure that reaches here is a failed read and nothing was sent.
            return Stopped(ImageTagOutcomeFactory.NotStarted(exactImageId));
        }
    }

    private static ImageTagRun Stopped(ImageMutationExecutionResult result) => new(result, InventoryRefresh.NotRun);

    /// <summary>
    /// One list read follows a tag that can have gone out, and its failure belongs to the result and not to the tag. A change
    /// that stopped before WSLc was asked, or found that the image already had the name, leaves the list as it is, and nothing
    /// reads it again.
    /// </summary>
    public static async Task<ImageTagRun> ReadAfterAsync(
        ImageTagRun run, Func<CancellationToken, Task<InventoryRefresh>> read, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(read);
        return run.MayHaveChanged
            ? run with { Refresh = await read(cancellationToken).ConfigureAwait(false) }
            : run;
    }
}

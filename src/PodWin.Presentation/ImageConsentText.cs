using System.Globalization;
using PodWin.Core;

namespace PodWin.Presentation;

public static class ImageConsentText
{
    public static ConsentContent WithRemoveForce(
        IUiStrings strings,
        ConsentContent content,
        bool force,
        int targetCount)
    {
        ArgumentNullException.ThrowIfNull(strings);
        ArgumentNullException.ThrowIfNull(content);
        if (content.Fields.Length != 4)
            throw new ArgumentException("Image Remove consent must contain four fields.", nameof(content));

        var forceField = content.Fields[3] with
        {
            Value = strings.GetString(force
                ? "ImagesRemoveForceEnabled"
                : "ImagesRemoveForceDisabled")
        };
        return content with
        {
            Fields = content.Fields.SetItem(3, forceField),
            Explanation = strings.GetString(RemoveExplanationKey(force, targetCount)),
            PrimaryButton = strings.GetString(force
                ? "ImagesRemoveForceConfirm"
                : RemoveConfirmKey(targetCount))
        };
    }

    public static string RemoveForceOption(IUiStrings strings, int targetCount)
    {
        ArgumentNullException.ThrowIfNull(strings);
        return strings.GetString(targetCount == 1
            ? "ImagesRemoveForceOptionOne"
            : "ImagesRemoveForceOption");
    }

    private static string RemoveExplanationKey(bool force, int targetCount) =>
        force
            ? targetCount == 1 ? "ImagesRemoveForceExplanationOne" : "ImagesRemoveForceExplanation"
            : targetCount == 1 ? "ImagesRemoveExplanationOne" : "ImagesRemoveExplanation";

    private static string RemoveConfirmKey(int targetCount) =>
        targetCount == 1 ? "ImagesRemoveConfirmOne" : "ImagesRemoveConfirm";

    public static ConsentContent Mutation(
        IUiStrings strings,
        RuntimeSession session,
        Inventory inventory,
        ImageMutationPlan plan)
    {
        var targets = plan.Targets.Select(target =>
        {
            var references = inventory.Images
                .Where(image => image.Id == target.ImageId)
                .Select(image => $"{image.Repository}:{image.Tag}")
                .Distinct(StringComparer.Ordinal);
            return string.Join(", ", references.Select(reference =>
                $"{reference} ({ImageIdText.Shorten(target.ImageId)})"));
        });
        var force = plan.Force
            ? strings.GetString("ImagesRemoveForceEnabled")
            : strings.GetString("ImagesRemoveForceDisabled");
        var title = plan.Kind == ImageMutationKind.Prune
            ? strings.GetString("ImagesPruneTitle")
            : string.Format(CultureInfo.CurrentCulture, strings.GetString("ImagesRemoveTitle"),
                string.Join(", ", targets));
        // A plan that is forced before anybody chose it is for an image with several tags that no container uses.
        var explanationKey = plan.Kind == ImageMutationKind.Prune
            ? "ImagesPruneExplanation"
            : plan.Force && plan.Targets.All(target => target is { IsInUse: false, IsUsageUnknown: false })
                ? "ImagesRemoveSeveralTagsExplanation"
                : RemoveExplanationKey(plan.Force, plan.Targets.Count);
        return new(
            title,
            [
                new(strings.GetString(plan.Targets.Count == 1
                    ? "ImagesMutationFieldTarget" : "ImagesMutationFieldTargets"),
                    string.Join(Environment.NewLine, targets), Monospace: true),
                new(strings.GetString("ConsentFieldSession"), session.Name),
                new(strings.GetString("ImagesMutationFieldContainers"), string.Join(Environment.NewLine,
                    plan.Targets.Select(target =>
                        $"{ImageIdText.Shorten(target.ImageId)}: " +
                        ImageUsageText.Format(target.ReferencingContainerCount, strings)))),
                new(strings.GetString("ImagesMutationFieldForce"), force)
            ],
            strings.GetString(explanationKey),
            strings.GetString(plan.Kind == ImageMutationKind.Prune
                ? "ImagesPruneConfirm"
                : plan.Force ? "ImagesRemoveForceConfirm" : RemoveConfirmKey(plan.Targets.Count)),
            strings.GetString("ShellDialogCancel"),
            ConsentTone.Caution);
    }
}

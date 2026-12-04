using System.Globalization;
using PodWin.Core;

namespace PodWin.Presentation;

public static class ImageConsentText
{
    public static ConsentContent WithRemoveForce(
        IUiStrings strings,
        ConsentContent content,
        bool force)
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
            Explanation = strings.GetString(force
                ? "ImagesRemoveForceExplanation"
                : "ImagesRemoveExplanation"),
            PrimaryButton = strings.GetString(force
                ? "ImagesRemoveForceConfirm"
                : "ImagesRemoveConfirm")
        };
    }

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
                $"{ImageIdText.Shorten(target.ImageId)} {reference}"));
        });
        var force = plan.Force
            ? strings.GetString("ImagesRemoveForceEnabled")
            : strings.GetString("ImagesRemoveForceDisabled");
        var title = plan.Kind == ImageMutationKind.Prune
            ? strings.GetString("ImagesPruneTitle")
            : string.Format(CultureInfo.CurrentCulture, strings.GetString("ImagesRemoveTitle"),
                string.Join(", ", targets));
        var explanationKey = plan.Kind == ImageMutationKind.Prune
            ? "ImagesPruneExplanation"
            : plan.Force ? "ImagesRemoveForceExplanation" : "ImagesRemoveExplanation";
        return new(
            title,
            [
                new(strings.GetString("ImagesMutationFieldTargets"), string.Join(Environment.NewLine, targets)),
                new(strings.GetString("ConsentFieldSession"), session.Name),
                new(strings.GetString("ImagesMutationFieldContainers"), string.Join(Environment.NewLine,
                    plan.Targets.Select(target =>
                        $"{ImageIdText.Shorten(target.ImageId)}: " +
                        (target.ReferencingContainerCount?.ToString(CultureInfo.CurrentCulture)
                            ?? strings.GetString("ImagesUsageUnknown"))))),
                new(strings.GetString("ImagesMutationFieldForce"), force)
            ],
            strings.GetString(explanationKey),
            strings.GetString(plan.Kind == ImageMutationKind.Prune
                ? "ImagesPruneConfirm" : plan.Force ? "ImagesRemoveForceConfirm" : "ImagesRemoveConfirm"),
            strings.GetString("ShellDialogCancel"),
            ConsentTone.Caution);
    }
}

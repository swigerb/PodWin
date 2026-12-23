using System.Globalization;
using PodWin.Core;

namespace PodWin.Presentation;

public static class VolumeConsentText
{
    public static ConsentContent Remove(
        IUiStrings strings, VolumeSummary volume, VolumeMutationPlan plan) => new(
        string.Format(CultureInfo.CurrentCulture,
            strings.GetString("VolumesDeleteTitle"), volume.Name),
        [
            new(strings.GetString("VolumesDeleteFieldVolume"), volume.Name),
            new(strings.GetString("VolumesDeleteFieldDriver"), volume.Driver),
            new(strings.GetString("ConsentFieldSession"), plan.Session.Name),
            new(strings.GetString("VolumesDeleteFieldContainers"),
                (plan.Preview[0].ReferencingContainerCount ?? 0).ToString(CultureInfo.CurrentCulture))
        ],
        strings.GetString("VolumesDeleteExplanation"),
        strings.GetString("VolumesDeleteConfirm"),
        strings.GetString("ShellDialogCancel"),
        ConsentTone.Caution);

    /// <summary>
    /// The review of one volume to create: the session, the exact name and every option that is sent. A VHD volume
    /// can grow to its maximum size on this PC's disk, and the review says so when the free space is smaller.
    /// </summary>
    public static ConsentContent Create(IUiStrings strings, VolumeCreatePlan plan, long? freeBytes)
    {
        var request = plan.Request;
        var isVhd = request.Type == VolumeType.Vhd;
        List<ConsentField> fields =
        [
            new(strings.GetString("ConsentFieldSession"), plan.Session.Name),
            new(strings.GetString("VolumesCreateFieldVolume"), request.Name),
            new(strings.GetString("VolumesCreateFieldType"),
                strings.GetString(isVhd ? "VolumesCreateTypeVhd" : "VolumesCreateTypeGuest"))
        ];
        var largerThanFree = false;
        if (isVhd)
        {
            fields.Add(new(strings.GetString("VolumesCreateFieldSize"),
                string.Format(CultureInfo.CurrentCulture, strings.GetString("VolumesCreateSizeFormat"),
                    request.SizeGigabytes, request.SizeBytes)));
            fields.Add(new(strings.GetString("VolumesCreateFieldFree"),
                freeBytes is { } free
                    ? BinarySizeFormatter.Format(free, CultureInfo.CurrentCulture)
                    : strings.GetString("VolumesCreateFreeUnknown")));
            largerThanFree = freeBytes is { } available && request.SizeBytes > available;
        }

        var explanation = !isVhd
            ? strings.GetString("VolumesCreateExplanationGuest")
            : strings.GetString("VolumesCreateExplanationVhd") +
                (largerThanFree ? " " + strings.GetString("VolumesCreateExplanationVhdLarge") : "");
        return new(
            string.Format(CultureInfo.CurrentCulture, strings.GetString("VolumesCreateConsentTitle"), request.Name),
            [.. fields],
            explanation,
            strings.GetString("VolumesCreateConfirm"),
            strings.GetString("ShellDialogCancel"),
            largerThanFree ? ConsentTone.Caution : ConsentTone.Informational);
    }
}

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
        string.Format(CultureInfo.CurrentCulture,
            strings.GetString("VolumesDeleteExplanation"), volume.Name),
        strings.GetString("VolumesDeleteConfirm"),
        strings.GetString("ShellDialogCancel"),
        ConsentTone.Caution);
}

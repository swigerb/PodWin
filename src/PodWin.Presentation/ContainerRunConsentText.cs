using System.Globalization;
using PodWin.Core;

namespace PodWin.Presentation;

public static class ContainerRunConsentText
{
    public static ConsentContent Review(
        IUiStrings strings,
        OrdinaryContainerRunPlan plan)
    {
        ArgumentNullException.ThrowIfNull(strings);
        ArgumentNullException.ThrowIfNull(plan);

        var command = plan.Command.Length == 0
            ? strings.GetString("ContainerRunCommandImageDefault")
            : string.Join(Environment.NewLine, plan.Command);
        var port = plan.Port is { } published
            ? string.Format(
                CultureInfo.CurrentCulture,
                strings.GetString("ContainerRunPortExplicit"),
                published.HostPort,
                published.ContainerPort)
            : strings.GetString("ContainerRunPortNone");

        return new(
            string.Format(
                CultureInfo.CurrentCulture,
                strings.GetString("ContainerRunConsentTitle"),
                plan.Name),
            [
                new(strings.GetString("ConsentFieldSession"), plan.Target.Name),
                new(strings.GetString("ContainerRunFieldImage"), plan.ImageReference),
                new(strings.GetString("ContainerRunFieldImageId"), ImageIdText.Shorten(plan.ImageId), true),
                new(strings.GetString("ContainerRunFieldName"), plan.Name),
                new(strings.GetString("ContainerRunFieldCommand"), command, true),
                new(strings.GetString("ContainerRunFieldNetwork"), strings.GetString("ContainerRunNetworkBridged")),
                new(strings.GetString("ContainerRunFieldPort"), port)
            ],
            strings.GetString("ContainerRunConsentExplanation"),
            strings.GetString("ContainerRunConsentPrimary"),
            strings.GetString("ShellDialogCancel"),
            ConsentTone.Caution);
    }

    public static ConsentContent Build(
        IUiStrings strings,
        OrdinaryContainerRunPlan plan) =>
        Review(strings, plan);
}

using System.Globalization;
using PodWin.Core;

namespace PodWin.Presentation;

public enum ContainerMutationAction { Start, Stop, Restart, Delete }

public readonly record struct ContainerMutationOptions(bool Force, bool RemoveVolumes);

public sealed record ContainerMutationPrompt(
    ConsentContent Content,
    bool ShowForce,
    bool ShowRemoveVolumes);

public static class ContainerMutationConsentText
{
    public static ContainerMutationPrompt Start(
        IUiStrings strings, RuntimeSession session, ContainerSummary container) =>
        Lifecycle(strings, session, container, ContainerMutationAction.Start);

    public static ContainerMutationPrompt Stop(
        IUiStrings strings, RuntimeSession session, ContainerSummary container, ShellCounts shells = default) =>
        Lifecycle(strings, session, container, ContainerMutationAction.Stop, shells);

    public static ContainerMutationPrompt Restart(
        IUiStrings strings, RuntimeSession session, ContainerSummary container, ShellCounts shells = default) =>
        Lifecycle(strings, session, container, ContainerMutationAction.Restart, shells);

    /// <param name="shells">The shells that are open or opening in this container. The confirmation says that they end.</param>
    public static ContainerMutationPrompt Remove(
        IUiStrings strings, RuntimeSession session, ContainerSummary container, ShellCounts shells = default)
    {
        var running = IsRunning(container);
        var name = DisplayName(container, strings);
        return new(
            new(
                string.Format(CultureInfo.CurrentCulture,
                    strings.GetString("ContainersDeleteTitle"), name),
                [
                    new(strings.GetString("ContainersActionFieldContainer"), name),
                    new(strings.GetString("ContainersActionFieldId"), ContainersViewModel.ShortId(container.Id), true),
                    new(strings.GetString("ConsentFieldSession"), session.Name),
                    new(strings.GetString("ContainersDeleteFieldRunning"),
                        strings.GetString(running ? "ContainersDeleteStateRunning" : "ContainersDeleteStateNotRunning"))
                ],
                OpenShellText.Append(
                    string.Format(CultureInfo.CurrentCulture,
                        strings.GetString("ContainersDeleteExplanation"), name,
                        ContainersViewModel.ShortId(container.Id)),
                    OpenShellText.Container(strings, shells)),
                strings.GetString("ContainersDeleteConfirm"),
                strings.GetString("ShellDialogCancel"),
                ConsentTone.Caution),
            ShowForce: running,
            ShowRemoveVolumes: true);
    }

    private static ContainerMutationPrompt Lifecycle(
        IUiStrings strings, RuntimeSession session, ContainerSummary container,
        ContainerMutationAction action, ShellCounts shells = default)
    {
        var verb = action switch
        {
            ContainerMutationAction.Start => "Start",
            ContainerMutationAction.Stop => "Stop",
            ContainerMutationAction.Restart => "Restart",
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        };
        var name = DisplayName(container, strings);
        return new(
            new(
                string.Format(CultureInfo.CurrentCulture,
                    strings.GetString($"Containers{verb}Title"), name),
                [
                    new(strings.GetString("ContainersActionFieldContainer"), name),
                    new(strings.GetString("ContainersActionFieldId"), ContainersViewModel.ShortId(container.Id), true),
                    new(strings.GetString("ConsentFieldSession"), session.Name)
                ],
                OpenShellText.Append(
                    string.Format(CultureInfo.CurrentCulture,
                        strings.GetString($"Containers{verb}Explanation"), name,
                        ContainersViewModel.ShortId(container.Id)),
                    action == ContainerMutationAction.Start ? "" : OpenShellText.Container(strings, shells)),
                strings.GetString($"Containers{verb}Confirm"),
                strings.GetString("ShellDialogCancel"),
                ConsentTone.Caution),
            ShowForce: false,
            ShowRemoveVolumes: false);
    }

    private static string DisplayName(ContainerSummary container, IUiStrings strings) =>
        ContainersViewModel.Display(container.Name, strings);

    public static bool IsRunning(ContainerSummary container) =>
        string.Equals(container.State, "running", StringComparison.OrdinalIgnoreCase);

    public static bool IsStopped(ContainerSummary container) =>
        string.Equals(container.State, "exited", StringComparison.OrdinalIgnoreCase);
}

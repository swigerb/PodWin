using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.App;

// Static x:Bind functions in the container row template cannot reach the page, so the page hands this
// helper its injected strings before it assigns the list's ItemsSource.
public static class ContainerRowText
{
    private static IUiStrings? strings;

    private static IUiStrings Strings =>
        strings ?? throw new InvalidOperationException("Container row text has not been initialized.");

    internal static void Use(IUiStrings value) => strings = value;

    public static string Display(string? value) => ContainersViewModel.Display(value, Strings);

    public static string ActionName(string? name, string? id) =>
        ContainersViewModel.RowActionName(name, id, Strings);

    public static string DetailsName(string? name, string? id) =>
        ContainersViewModel.RowDetailsName(name, id, Strings);

    public static string Summary(string? state, string? status) =>
        ContainersViewModel.RowSummary(state, status, Strings);

    public static string StateLabel(string? state) => ContainersViewModel.StateLabel(state, Strings);

    public static string StateStatus(string? state, string? status) =>
        ContainersViewModel.Display(ContainerHealthText.WithoutHealthWord(state, status), Strings);

    // The engine's health word in the status text is shown as a localized word with an icon instead.
    internal static ContainerHealthState? Health(string? state, string? status) =>
        ContainerHealth.FromListStatus(state, status);

    public static string HealthLabel(string? state, string? status) =>
        Health(state, status) is { } health ? ContainerHealthText.Word(health, Strings) : "";

    public static string HealthName(string? state, string? status) =>
        Health(state, status) is { } health ? ContainerHealthText.Name(health, Strings) : "";

    public static string Facts(string? image, string? ports) =>
        ContainersViewModel.RowFacts(image, ports, Strings);

    public static string Ports(string? ports) => ContainersViewModel.RowPorts(ports, Strings);

    // Per-item AutomationIds: prefix_ + the full container ID (hex fallbacks documented on
    // ContainersViewModel.AutomationSuffix). Visible text keeps the 12-character short ID.
    public static string DetailsId(string? id) => ContainersViewModel.RowDetailsAutomationId(id);

    internal static string ItemId(string? id) =>
        ContainersViewModel.RowItemAutomationId(id);

    public static string ActionsId(string? id) => ContainersViewModel.RowActionsAutomationId(id);

    public static string NameCellId(string? id) => ContainersViewModel.RowNameCellAutomationId(id);

    public static string StateCellId(string? id) => ContainersViewModel.RowStateCellAutomationId(id);

    public static string HealthCellId(string? id) => ContainersViewModel.RowHealthCellAutomationId(id);

    public static string PortsCellId(string? id) => ContainersViewModel.RowPortsCellAutomationId(id);

    public static string ActionsCellId(string? id) => ContainersViewModel.RowActionsCellAutomationId(id);

    public static string CopyIdActionId(string? id) => ContainersViewModel.RowCopyIdAutomationId(id);

    public static string LogsActionId(string? id) => ContainersViewModel.RowLogsAutomationId(id);
    public static string CopyFromActionId(string? id) => ContainersViewModel.RowCopyFromAutomationId(id);
    public static string CopyToActionId(string? id) => ContainersViewModel.RowCopyToAutomationId(id);
    public static string StartActionId(string? id) => ContainersViewModel.RowStartAutomationId(id);
    public static string StopActionId(string? id) => ContainersViewModel.RowStopAutomationId(id);
    public static string RestartActionId(string? id) => ContainersViewModel.RowRestartAutomationId(id);
    public static string DeleteActionId(string? id) => ContainersViewModel.RowDeleteAutomationId(id);
    public static string ActionReasonId(string? id) => ContainersViewModel.RowActionReasonAutomationId(id);
    public static string ShellActionId(string? id) => ContainersViewModel.RowShellAutomationId(id);
    public static string ShellReasonId(string? id) => ContainersViewModel.RowShellReasonAutomationId(id);

    public static bool IsRunningTone(string? state) =>
        ContainersViewModel.StateTone(state) == ContainerStateTone.Running;

    public static bool IsAttentionTone(string? state) =>
        ContainersViewModel.StateTone(state) == ContainerStateTone.Attention;

    public static bool IsNeutralTone(string? state) =>
        ContainersViewModel.StateTone(state) == ContainerStateTone.Neutral;
}
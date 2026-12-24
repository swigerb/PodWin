using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using PodWin.Core;

namespace PodWin.Presentation;

// A read the user explicitly started for one row. It is only honored while the same row is still the
// sole selection and the inventory/session snapshot it was taken under has not changed.
public readonly record struct ContainerInspectTicket(long Epoch, ContainerSummary Row);

// Selection inspector. Snapshot fields come from the row already in memory, so changing the selection
// never reads the runtime. Command and mounts appear only after an explicit inspect read for the same row
// and only as display strings; the inspect payload itself is never retained here.
public sealed partial class ContainersViewModel
{
    public const int ShortIdLength = 12;
    private const int fullIdLength = 64;
    private const int maxCommandLength = 400;
    private const int maxMountLines = 6;
    private long inspectorEpoch;

    [ObservableProperty]
    public partial bool HasInspectorDetails { get; private set; }

    [ObservableProperty]
    public partial string InspectorCommand { get; private set; } = "";

    [ObservableProperty]
    public partial string InspectorMounts { get; private set; } = "";

    public bool IsMultiSelection => SelectedContainers.Count > 1;
    public bool IsInspectorLoadHintVisible => HasSingleSelection && !HasInspectorDetails;
    public string InspectorLoadHint => strings.GetString("ContainersInspectorLoadHint");
    public string InspectorName => SelectedContainer is { } row ? Display(row.Name, strings) : "";
    public string InspectorId => SelectedContainer is { } row ? Display(ShortId(row.Id), strings) : "";
    public string InspectorFullId => SelectedContainer is { } row ? Display(row.Id, strings) : "";
    public string InspectorImage => SelectedContainer is { } row ? Display(row.Image, strings) : "";
    public string InspectorState => SelectedContainer is { } row ? RowSummary(row.State, row.Status, strings) : "";
    public string InspectorStateLabel => SelectedContainer is { } row ? StateLabel(row.State, strings) : "";
    public bool IsInspectorStateRunning => SelectedContainer is { } row && StateTone(row.State) == ContainerStateTone.Running;
    public bool IsInspectorStateAttention => SelectedContainer is { } row && StateTone(row.State) == ContainerStateTone.Attention;
    public bool IsInspectorStateNeutral => SelectedContainer is { } row && StateTone(row.State) == ContainerStateTone.Neutral;
    public string InspectorPorts => SelectedContainer is { } row ? Display(row.Ports, strings) : "";

    // The first 12 characters of an ID, or the whole ID when it is shorter.
    public static string ShortId(string? id) =>
        id is null ? "" : id.Length <= ShortIdLength ? id : id[..ShortIdLength];

    // A full runtime ID: exactly 64 ASCII hex digits.
    internal static bool IsFullRuntimeId(string? id) =>
        id is { Length: fullIdLength } && id.All(char.IsAsciiHexDigit);

    // Machine suffix for per-row AutomationIds. Short IDs are display-only and collide on shared prefixes, so the
    // suffix is the FULL ID whenever it is a valid container ID: 1-64 ASCII hex digits (runtime IDs are 64 hex
    // characters; --no-trunc inventory supplies them). Exceptions, all deterministic and collision-free against
    // valid IDs (they contain non-hex characters):
    //   - null or empty ID  -> "none"
    //   - anything else (non-hex characters, or longer than 64) -> "id-" + first 16 lowercase hex characters of
    //     the SHA-256 of the UTF-8 ID, so distinct odd IDs stay distinct and the value is bounded and safe.
    private static string AutomationSuffix(string? id)
    {
        if (string.IsNullOrEmpty(id))
            return "none";
        if (id.Length <= fullIdLength && id.All(char.IsAsciiHexDigit))
            return id;
        return "id-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(id)))[..16];
    }

    private static string RowAutomationId(string prefix, string? id) => prefix + "_" + AutomationSuffix(id);

    // Per-item AutomationIds are prefix-stable: the prefix never changes, the suffix is the full ID (see
    // AutomationSuffix for the fallback). Visible text still uses ShortId.
    internal static string RowItemAutomationId(string? id) => RowAutomationId("ContainerRow", id);
    public static string RowDetailsAutomationId(string? id) => RowAutomationId("ContainerDetails", id);
    public static string RowActionsAutomationId(string? id) => RowAutomationId("ContainerActions", id);
    public static string RowNameCellAutomationId(string? id) => RowAutomationId("ContainerNameCell", id);
    public static string RowStateCellAutomationId(string? id) => RowAutomationId("ContainerStateCell", id);
    public static string RowHealthCellAutomationId(string? id) => RowAutomationId("ContainerHealthCell", id);
    public static string RowPortsCellAutomationId(string? id) => RowAutomationId("ContainerPortsCell", id);
    public static string RowActionsCellAutomationId(string? id) => RowAutomationId("ContainerActionsCell", id);
    public static string RowCopyIdAutomationId(string? id) => RowAutomationId("ContainerCopyIdAction", id);
    public static string RowLogsAutomationId(string? id) => RowAutomationId("ContainerLogsAction", id);
    public static string RowStartAutomationId(string? id) => RowAutomationId("ContainerStartAction", id);
    public static string RowStopAutomationId(string? id) => RowAutomationId("ContainerStopAction", id);
    public static string RowRestartAutomationId(string? id) => RowAutomationId("ContainerRestartAction", id);
    public static string RowDeleteAutomationId(string? id) => RowAutomationId("ContainerDeleteAction", id);
    public static string RowActionReasonAutomationId(string? id) => RowAutomationId("ContainerActionReason", id);
    public static string RowShellAutomationId(string? id) => RowAutomationId("ContainerShellAction", id);
    public static string RowShellReasonAutomationId(string? id) => RowAutomationId("ContainerShellReason", id);
    public static ContainerMutationAction? RowMutationAction(string? automationId)
    {
        if (automationId?.StartsWith("ContainerStartAction_", StringComparison.Ordinal) == true)
            return ContainerMutationAction.Start;
        if (automationId?.StartsWith("ContainerStopAction_", StringComparison.Ordinal) == true)
            return ContainerMutationAction.Stop;
        if (automationId?.StartsWith("ContainerRestartAction_", StringComparison.Ordinal) == true)
            return ContainerMutationAction.Restart;
        if (automationId?.StartsWith("ContainerDeleteAction_", StringComparison.Ordinal) == true)
            return ContainerMutationAction.Delete;
        return null;
    }
    public static bool IsRowActionReason(string? automationId) =>
        automationId?.StartsWith("ContainerActionReason_", StringComparison.Ordinal) == true;
    public static bool IsRowShell(string? automationId) =>
        automationId?.StartsWith("ContainerShellAction_", StringComparison.Ordinal) == true;
    public static bool IsRowShellReason(string? automationId) =>
        automationId?.StartsWith("ContainerShellReason_", StringComparison.Ordinal) == true;
    public static string ImageUsedByAutomationId(string? id) => RowAutomationId("ImageUsedByView", id);

    public static string RowPorts(string? ports, IUiStrings strings) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString("ContainersRowPorts"), Display(ports, strings));

    // Snapshot the current epoch for a read about to start; hand the ticket to ApplyInspect with the result.
    public ContainerInspectTicket BeginInspect(ContainerSummary row) => new(inspectorEpoch, row);

    public Action<ContainerInspect> CreateInspectReporter(ContainerSummary row)
    {
        var ticket = BeginInspect(row);
        return inspect => ApplyInspect(ticket, inspect);
    }

    public bool ApplyInspect(ContainerInspectTicket ticket, ContainerInspect inspect)
    {
        ArgumentNullException.ThrowIfNull(inspect);
        if (ticket.Epoch != inspectorEpoch || !ReferenceEquals(SelectedContainer, ticket.Row) ||
            !string.Equals(inspect.Id, ticket.Row.Id, StringComparison.Ordinal))
            return false;
        InspectorCommand = FormatCommand(inspect.Config);
        InspectorMounts = FormatMounts(inspect.Mounts);
        HasInspectorDetails = true;
        OnPropertyChanged(nameof(IsInspectorLoadHintVisible));
        return true;
    }

    partial void OnSelectedContainersChanged(IReadOnlyList<ContainerSummary> value)
    {
        ClearInspectorDetails();
        OnPropertyChanged(nameof(IsMultiSelection));
        OnPropertyChanged(nameof(InspectorName));
        OnPropertyChanged(nameof(InspectorId));
        OnPropertyChanged(nameof(InspectorFullId));
        OnPropertyChanged(nameof(InspectorImage));
        OnPropertyChanged(nameof(InspectorState));
        OnPropertyChanged(nameof(InspectorStateLabel));
        OnPropertyChanged(nameof(IsInspectorStateRunning));
        OnPropertyChanged(nameof(IsInspectorStateAttention));
        OnPropertyChanged(nameof(IsInspectorStateNeutral));
        OnPropertyChanged(nameof(InspectorPorts));
    }

    // Selection change, snapshot refresh, and session change all end here, so a result read under
    // an older epoch can never be shown.
    private void ClearInspectorDetails()
    {
        inspectorEpoch++;
        InspectorCommand = "";
        InspectorMounts = "";
        HasInspectorDetails = false;
        OnPropertyChanged(nameof(IsInspectorLoadHintVisible));
    }

    private string FormatCommand(ContainerInspectConfig config)
    {
        var command = Clean(string.Join(' ', (config.Entrypoint ?? []).Concat(config.Cmd ?? [])));
        if (command.Length == 0)
            return strings.GetString("ContainersNotReported");
        return command.Length <= maxCommandLength ? command : command[..maxCommandLength] + "…";
    }

    private string FormatMounts(ContainerInspectMount[]? mounts)
    {
        if (mounts is null || mounts.Length == 0)
            return strings.GetString("ContainersInspectorMountsNone");
        var lines = mounts.Take(maxMountLines).Select(mount => Format("ContainersInspectorMountLine",
            Display(Clean(string.IsNullOrWhiteSpace(mount.Source) ? mount.Name : mount.Source), strings),
            Display(Clean(mount.Destination), strings), Display(Clean(mount.Type), strings),
            strings.GetString(mount.ReadWrite ? "ContainersInspectorMountReadWrite" : "ContainersInspectorMountReadOnly")))
            .ToList();
        if (mounts.Length > maxMountLines)
            lines.Add(Format("ContainersInspectorMountsMore", mounts.Length - maxMountLines));
        return string.Join('\n', lines);
    }

    // Runtime text is untrusted: keep it on one logical line and free of control and format characters
    // (bidi overrides such as U+202E, zero-width characters).
    private static string Clean(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return "";
        var builder = new StringBuilder(value.Length);
        foreach (var character in value)
            builder.Append(char.IsControl(character) || char.GetUnicodeCategory(character) == UnicodeCategory.Format
                ? ' ' : character);
        return builder.ToString().Trim();
    }
}

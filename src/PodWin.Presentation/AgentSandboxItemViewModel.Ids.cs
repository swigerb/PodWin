namespace PodWin.Presentation;

// Stable per-item AutomationIds: prefix_ + the full 32-hex compact sandbox ID. The App binds them
// through x:Bind functions so the DataTemplate carries no literal AutomationId.
public sealed partial class AgentSandboxItemViewModel
{
    public static string ShortId(Guid id) => id.ToString("N")[..ShortIdLength];

    // Machine IDs use the full compact GUID so no two rows can collide; ShortId stays for visible text only.
    public static string KillAutomationId(Guid id) => "AgentSandboxKill_" + id.ToString("N");

    public static string KillTagAutomationId(Guid id) => "AgentSandboxKillTag_" + id.ToString("N");

    public static string CopyIdAutomationId(Guid id) => "AgentSandboxCopyId_" + id.ToString("N");

    public static string CopyContainerIdAutomationId(Guid id) => "AgentSandboxCopyContainerId_" + id.ToString("N");

    public static string NetworkAutomationId(Guid id) => "AgentSandboxNetwork_" + id.ToString("N");

    public static string DestinationsAutomationId(Guid id) => "AgentSandboxDestinations_" + id.ToString("N");
}

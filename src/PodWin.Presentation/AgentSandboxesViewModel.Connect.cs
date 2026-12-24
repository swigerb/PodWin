using System.Collections.Immutable;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using PodWin.Core;

namespace PodWin.Presentation;

// Connecting an AI client: what each copy action puts on the clipboard, the preview of it, how long it works, and
// what each stop or erase action does. Nothing here changes MCP or saves anything: a copy is a read of this launch.
public sealed partial class AgentSandboxesViewModel
{
    private string launchCommand = "";
    private ImmutableArray<string> launchArguments = [];
    private bool launchReady;
    private bool servedInThisLaunch;
    private bool wasServing;
    private bool launchNoticeChecked;
    private bool copiedInThisLaunch;
    private string earlierConfigurationsKey = "McpEarlierConfigurationsOff";

    // Where COPILOT_HOME comes from. COPILOT_HOME moves the file that GitHub Copilot and Visual Studio Code read, so the
    // messages name the path that applies on this PC. Tests replace the function. The path is only shown: nothing here
    // opens it, checks that it exists or writes to it.
    internal Func<string, string?> EnvironmentVariable { get; init; } =
        static name => Environment.GetEnvironmentVariable(name);

    [ObservableProperty]
    public partial McpClientFormat PreviewFormat { get; private set; } = McpClientFormat.Json;
    [ObservableProperty]
    public partial string McpPreviewCaption { get; private set; } = "";
    [ObservableProperty]
    public partial bool CanCopyClientConfiguration { get; private set; }
    // The InfoBar closes itself, so the setter is public.
    [ObservableProperty]
    public partial bool IsEarlierConfigurationsVisible { get; set; }

    /// <summary>
    /// The notice about earlier configurations was already open and now says something else, because MCP turned on while the
    /// notice from the start of the launch was showing. People who listen must hear it. Opening the notice is announced by its
    /// bar itself, and the result line never repeats what the notice says.
    /// </summary>
    public event EventHandler? OpenEarlierConfigurationsChanged;

    // The copy actions are offered wherever MCP can run; while it is off they stay visible and say why they are off.
    public bool IsClientCopyVisible => RuntimeAvailability != RuntimeAvailability.UnavailableOnThisPc &&
        channelCapabilities.SupportsMcp;

    public string ClientCopyNote => strings.GetString(CanCopyClientConfiguration ? "McpCopyNoteOn" :
        McpState == AgentMcpState.Unavailable ? "McpCopyNoteUnavailable" : "McpCopyNoteOff");
    public string ClientAccessNote => strings.GetString("McpCopyAccessNote");
    public string CopyJsonHelp => Join(strings.GetString("McpCopyHelpJson"), ClientCopyNote);
    public string CopyRawHelp => Join(strings.GetString("McpCopyHelpRaw"), ClientCopyNote);
    public string CopyForHelp => Join(strings.GetString("McpCopyHelpFor"), ClientCopyNote);
    public static string GitHubCopilotName => McpClientConfigurations.DisplayName(McpClientFormat.GitHubCopilot);
    public static string VisualStudioCodeName => McpClientConfigurations.DisplayName(McpClientFormat.VisualStudioCode);
    public static string ClaudeDesktopName => McpClientConfigurations.DisplayName(McpClientFormat.ClaudeDesktop);
    public string CopyForGitHubCopilotName => PresetName(McpClientFormat.GitHubCopilot);
    public string CopyForVisualStudioCodeName => PresetName(McpClientFormat.VisualStudioCode);
    public string CopyForClaudeDesktopName => PresetName(McpClientFormat.ClaudeDesktop);
    public string CopyForGitHubCopilotHelp => PresetHelp(McpClientFormat.GitHubCopilot);
    public string CopyForVisualStudioCodeHelp => PresetHelp(McpClientFormat.VisualStudioCode);
    public string CopyForClaudeDesktopHelp => PresetHelp(McpClientFormat.ClaudeDesktop);

    public string EarlierConfigurationsTitle => strings.GetString("McpEarlierConfigurationsTitle");
    public string EarlierConfigurationsMessage => strings.GetString(earlierConfigurationsKey);
    // What a screen reader says when the notice has focus. The format ends the title with a period, so that the reader
    // pauses before the message. The notice is not a live region.
    public string EarlierConfigurationsName =>
        FormatText("McpEarlierConfigurationsName", EarlierConfigurationsTitle, EarlierConfigurationsMessage);

    // Each line is built from the action's tag, so that the page, the dialogs and the guide say the same.
    public string ScopeKillLine => FormatText("AgentSandboxesScopeKillLine", strings.GetString("AgentSandboxKillTag"));
    public string ScopeDestroyLine =>
        FormatText("AgentSandboxesScopeDestroyLine", strings.GetString("AgentSandboxDestroyTag"));
    public string ScopeRemoveLine =>
        FormatText("AgentSandboxesScopeRemoveLine", strings.GetString("RetainedSandboxRemoveTag"));

    /// <summary>
    /// Puts one format on the clipboard and returns the sentence to show. The preview follows the chosen format. A copy
    /// changes nothing about MCP: it is possible only while MCP is on, and it never turns MCP on.
    /// </summary>
    public string CopyClientConfiguration(McpClientFormat format, IClipboardTextWriter clipboard)
    {
        ArgumentNullException.ThrowIfNull(clipboard);
        PreviewFormat = format;
        UpdateClientConfigurationPreview();
        if (!CanCopyClientConfiguration)
            return ClientCopyNote;
        if (!TryBuildClientText(format, out var text, out var raw))
            return strings.GetString("McpCopyRawRefused");
        if (!ClipboardCopy.TryCopy(clipboard, () => text, ClipboardWriteOptions.Private))
            return strings.GetString("AgentSandboxesCopyConfigFailed");
        // A configuration copied now is the current one, so the notice about earlier ones has done its job.
        copiedInThisLaunch = true;
        IsEarlierConfigurationsVisible = false;
        return CopiedMessage(format, raw);
    }

    private string CopiedMessage(McpClientFormat format, McpRawCommand? raw)
    {
        var lifetime = strings.GetString("McpCopyLifetime");
        return format switch
        {
            McpClientFormat.Json => Join(strings.GetString("McpCopiedJson"), lifetime),
            McpClientFormat.RawCommand => Join(strings.GetString("McpCopiedRaw"), lifetime, RawShellNote(raw)),
            _ => Join(FormatText("McpCopiedPreset", McpClientConfigurations.DisplayName(format)), lifetime,
                FormatText("McpCopiedPresetFile", ConfigurationFile(format)))
        };
    }

    private string RawShellNote(McpRawCommand? raw) => raw switch
    {
        null or { Shell: McpCommandShell.Both } => "",
        { Shell: McpCommandShell.PowerShell } => strings.GetString("McpRawShellPowerShellOnly"),
        { PowerShellNeedsCallOperator: true } => strings.GetString("McpRawShellCmdWithCallOperator"),
        _ => strings.GetString("McpRawShellCmdOnly")
    };

    private void UpdateClientConfigurationPreview()
    {
        launchReady = false;
        if (HasClientConfiguration &&
            McpClientConfigurations.TryParseLaunch(ClientConfiguration, out var command, out var arguments))
        {
            launchCommand = command;
            launchArguments = arguments;
            launchReady = true;
        }
        CanCopyClientConfiguration = launchReady;
        var built = TryBuildClientText(PreviewFormat, out var text, out var raw);
        McpEndpointPreview = built ? text : "";
        HasMcpEndpointPreview = built;
        McpPreviewCaption = built ? PreviewCaption(PreviewFormat, raw) : "";
        foreach (var name in new[]
        {
            nameof(IsClientCopyVisible), nameof(ClientCopyNote), nameof(CopyJsonHelp), nameof(CopyRawHelp),
            nameof(CopyForHelp), nameof(CopyForGitHubCopilotHelp), nameof(CopyForVisualStudioCodeHelp),
            nameof(CopyForClaudeDesktopHelp)
        })
            OnPropertyChanged(name);
    }

    private bool TryBuildClientText(McpClientFormat format, out string text, out McpRawCommand? raw)
    {
        text = "";
        raw = null;
        if (!launchReady)
            return false;
        try
        {
            if (format == McpClientFormat.RawCommand)
            {
                raw = McpClientConfigurations.BuildRawCommand(launchCommand, launchArguments);
                text = raw.Text;
            }
            else
                text = McpClientConfigurations.Build(format, launchCommand, launchArguments);
            return true;
        }
        catch (ArgumentException)
        {
            // A command line can't hold an empty argument or a control character; the JSON forms still work.
            return false;
        }
    }

    private string PreviewCaption(McpClientFormat format, McpRawCommand? raw) => format switch
    {
        McpClientFormat.Json => strings.GetString("McpPreviewJson"),
        McpClientFormat.RawCommand => Join(strings.GetString("McpPreviewRaw"), RawShellNote(raw)),
        _ => FormatText("McpPreviewPreset", McpClientConfigurations.DisplayName(format), ConfigurationFile(format))
    };

    private string PresetName(McpClientFormat format) =>
        FormatText("McpCopyForName", McpClientConfigurations.DisplayName(format));

    private string PresetHelp(McpClientFormat format) => Join(
        FormatText("McpCopyHelpPreset", McpClientConfigurations.DisplayName(format), ConfigurationFile(format)),
        ClientCopyNote);

    private string ConfigurationFile(McpClientFormat format) =>
        McpClientConfigurations.ConfigurationFile(format, EnvironmentVariable("COPILOT_HOME"));

    // The notice about earlier configurations has two causes. MCP was on when PodWin last closed, and is off now. Or MCP has
    // just turned on: each start issues a new connection, so a configuration from before can't work, and if nothing was
    // copied in this launch, it is from an earlier launch. The second cause needs no saved value, because it is said when
    // MCP turns on and not at the start of the next launch, which can't know, because Disable MCP saves that MCP is off.
    // The notice is the one voice for its sentence: its bar says it when it opens, and through OpenEarlierConfigurationsChanged
    // when it stays open and says something else.
    private void TrackEarlierConfigurations()
    {
        // The result of the request that turns MCP on opens first, and the notice opens after it, from the UpdateHost that
        // ends the request. Both bars say that they opened under the same id, and a screen reader keeps only the newest, so
        // the notice has to come last or the result would replace it before it is read.
        if (enablePending)
            return;
        var wasOpen = IsEarlierConfigurationsVisible;
        var previousKey = earlierConfigurationsKey;
        var serving = McpState == AgentMcpState.Serving;
        if (serving && !wasServing)
        {
            earlierConfigurationsKey = copiedInThisLaunch ? "McpEarlierConfigurationsOn" : "McpEarlierConfigurationsLaunch";
            IsEarlierConfigurationsVisible = true;
            servedInThisLaunch = true;
        }
        else if (!serving && wasServing)
            IsEarlierConfigurationsVisible = false;
        wasServing = serving;
        if (!launchNoticeChecked && settings.IsLoaded)
        {
            launchNoticeChecked = true;
            if (!serving && !servedInThisLaunch && settings.CurrentAgentSandboxes.Enabled)
            {
                earlierConfigurationsKey = "McpEarlierConfigurationsOff";
                IsEarlierConfigurationsVisible = true;
            }
        }
        OnPropertyChanged(nameof(EarlierConfigurationsMessage));
        OnPropertyChanged(nameof(EarlierConfigurationsName));
        if (wasOpen && IsEarlierConfigurationsVisible &&
            !string.Equals(previousKey, earlierConfigurationsKey, StringComparison.Ordinal))
            OpenEarlierConfigurationsChanged?.Invoke(this, EventArgs.Empty);
    }

    private string FormatText(string key, params object[] values) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString(key), values);

    private static string Join(params string[] sentences) =>
        string.Join(' ', sentences.Where(sentence => sentence.Length > 0));
}

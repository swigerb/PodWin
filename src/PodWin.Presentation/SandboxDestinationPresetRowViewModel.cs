using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PodWin.Core;

namespace PodWin.Presentation;

/// <summary>
/// One line of the preset list in Settings: a name, what it allows and, unless it is the current choice, one button.
/// The line for Custom Approved Hosts has no button, because that choice is made by adding hosts one by one.
/// </summary>
public sealed partial class SandboxDestinationPresetRowViewModel : ObservableObject
{
    private readonly SandboxDestinationsViewModel parent;
    private readonly SandboxDestinationPreset? preset;
    private readonly bool isChanged;

    internal SandboxDestinationPresetRowViewModel(
        SandboxDestinationsViewModel parent, SandboxDestinationPreset? preset, bool isCurrent, bool isChanged)
    {
        this.parent = parent;
        this.preset = preset;
        this.isChanged = isChanged;
        IsCurrent = isCurrent;
    }

    public string Key => preset?.Name ?? SandboxDestinationText.CustomKey;
    public string Name => SandboxDestinationText.PresetName(parent.Strings, Key);
    public string Description => SandboxDestinationText.PresetDescription(parent.Strings, preset);
    public bool IsCurrent { get; }

    // The state is words, not a color: "Current" for the choice in force, and a changed list says so.
    public string StateText => IsCurrent
        ? parent.Strings.GetString(isChanged ? "SandboxPresetStateChanged" : "SandboxPresetStateCurrent")
        : "";
    public bool HasState => IsCurrent;
    public bool HasAction => preset is not null && !IsCurrent;
    public string ActionText => parent.Strings.GetString(
        preset is { Hosts.IsEmpty: true } ? "SandboxPresetActionDenyAll" : "SandboxPresetActionReview");
    public string ActionName => SandboxDestinationText.Format(
        parent.Strings, preset is { Hosts.IsEmpty: true } ? "SandboxPresetActionDenyAllName" : "SandboxPresetActionReviewName",
        Name);

    private bool CanChoose() => HasAction && !parent.IsBusy;

    [RelayCommand(CanExecute = nameof(CanChoose))]
    private Task ChooseAsync(CancellationToken token) =>
        preset is null ? Task.CompletedTask : parent.ChoosePresetAsync(preset, token);

    internal void NotifyCanExecute() => ChooseCommand.NotifyCanExecuteChanged();

    public static string RowAutomationId(string key) => "SettingsSandboxPreset_" + key;
    public static string StateAutomationId(string key) => "SettingsSandboxPresetState_" + key;
    public static string ActionAutomationId(string key) => "SettingsSandboxPresetChoose_" + key;
}

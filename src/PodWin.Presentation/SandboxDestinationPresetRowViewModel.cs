using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PodWin.Core;

namespace PodWin.Presentation;

/// <summary>
/// One line of the preset list in Settings: a name, what it allows and, unless it is the current choice, one button.
/// The line for Custom Approved Hosts has a button only when the person has a typed list that is saved but not in force: the
/// button reviews that list and asks before it comes back into force. Otherwise that choice is made by adding hosts one by one.
/// </summary>
public sealed partial class SandboxDestinationPresetRowViewModel : ObservableObject
{
    private readonly SandboxDestinationsViewModel parent;
    private readonly SandboxDestinationPreset? preset;
    private bool isChanged;
    private int keptCount;

    internal SandboxDestinationPresetRowViewModel(
        SandboxDestinationsViewModel parent, SandboxDestinationPreset? preset, bool isCurrent, bool isChanged,
        int keptCount = 0)
    {
        this.parent = parent;
        this.preset = preset;
        this.isChanged = isChanged;
        this.keptCount = preset is null ? keptCount : 0;
        IsCurrent = isCurrent;
    }

    public string Key => preset?.Name ?? SandboxDestinationText.CustomKey;
    public string Name => SandboxDestinationText.PresetName(parent.Strings, Key);
    public string Description => SandboxDestinationText.PresetDescription(parent.Strings, preset, keptCount);
    public bool IsCurrent { get; private set; }

    // The state is words, not a color: "Current" for the choice in force, and a changed list says so.
    public string StateText => IsCurrent
        ? parent.Strings.GetString(isChanged ? "SandboxPresetStateChanged" : "SandboxPresetStateCurrent")
        : "";
    public bool HasState => IsCurrent;
    public bool HasAction => !IsCurrent && (preset is not null || keptCount > 0);
    public string ActionText => parent.Strings.GetString(
        preset is { Hosts.IsEmpty: true } ? "SandboxPresetActionDenyAll" : "SandboxPresetActionReview");
    public string ActionName => SandboxDestinationText.Format(
        parent.Strings, preset is { Hosts.IsEmpty: true } ? "SandboxPresetActionDenyAllName" : "SandboxPresetActionReviewName",
        Name);

    // The row is updated where it stands: it is one object for as long as the list is shown, so that the button that has the
    // keyboard focus is not destroyed with it.
    internal void Update(bool isCurrent, bool isChanged, int keptCount)
    {
        this.isChanged = isChanged;
        this.keptCount = preset is null ? keptCount : 0;
        IsCurrent = isCurrent;
        OnPropertyChanged(nameof(IsCurrent));
        OnPropertyChanged(nameof(StateText));
        OnPropertyChanged(nameof(HasState));
        OnPropertyChanged(nameof(HasAction));
        OnPropertyChanged(nameof(Description));
        ChooseCommand.NotifyCanExecuteChanged();
    }

    private bool CanChoose() => HasAction && !parent.IsBusy;

    [RelayCommand(CanExecute = nameof(CanChoose))]
    private Task ChooseAsync(CancellationToken token) =>
        preset is null ? parent.ReviewKeptListAsync(token) : parent.ChoosePresetAsync(preset, token);

    internal void NotifyCanExecute() => ChooseCommand.NotifyCanExecuteChanged();

    public static string RowAutomationId(string key) => "SettingsSandboxPreset_" + key;
    public static string StateAutomationId(string key) => "SettingsSandboxPresetState_" + key;
    public static string ActionAutomationId(string key) => "SettingsSandboxPresetChoose_" + key;
}

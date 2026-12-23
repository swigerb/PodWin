using System.Collections.ObjectModel;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PodWin.Core;
using PodWin.Core.Contracts;

namespace PodWin.Presentation;

public sealed partial class SandboxDestinationsViewModel(
    SettingsViewModel settings, IUiStrings strings, ISandboxNetworkReporter? reporter = null)
    : ObservableObject
{
    private static readonly string[] presets =
    [
        "registry.npmjs.org", "pypi.org", "files.pythonhosted.org", "api.nuget.org",
        "crates.io", "index.crates.io", "static.crates.io", "proxy.golang.org",
        "sum.golang.org", "github.com", "codeload.github.com",
        "objects.githubusercontent.com", "raw.githubusercontent.com",
    ];
    private IDestinationConfirmation? confirmation;

    internal IUiStrings Strings => strings;
    public ObservableCollection<SandboxDestinationItemViewModel> Items { get; } = [];
    public ObservableCollection<SandboxDestinationPresetRowViewModel> Presets { get; } = [];
    public ObservableCollection<string> Suggestions { get; } = [];
    [ObservableProperty] public partial string Input { get; set; } = "";
    [ObservableProperty] public partial string InputError { get; private set; } = "";
    [ObservableProperty] public partial string Status { get; private set; } = "";
    [ObservableProperty] public partial bool HasPresetUpdate { get; private set; }
    [ObservableProperty] public partial string PresetUpdateTitle { get; private set; } = "";
    [ObservableProperty] public partial string PresetUpdateMessage { get; private set; } = "";
    [ObservableProperty] public partial string PresetUpdateActionName { get; private set; } = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    public partial bool IsBusy { get; private set; }
    partial void OnIsBusyChanged(bool value)
    {
        AddCommand.NotifyCanExecuteChanged();
        ReviewUpdateCommand.NotifyCanExecuteChanged();
        foreach (var item in Items) item.NotifyCanExecute();
        foreach (var row in Presets) row.NotifyCanExecute();
    }
    public bool CanEdit => !IsBusy;
    public bool HasInputError => InputError.Length > 0;
    public bool HasStatus => Status.Length > 0;
    public bool IsEmpty => Items.Count == 0;
    public bool HasItems => !IsEmpty;
    public string CountText => SandboxDestinationText.Format(strings,
        "SandboxDestinationCount", Items.Count, NetworkPolicy.MaxAllowedHosts);

    public void AttachConfirmation(IDestinationConfirmation? value) => confirmation = value;
    public void Refresh()
    {
        Items.Clear();
        foreach (var entry in settings.CurrentAgentSandboxes.NetworkPolicy.AllowedHosts)
            Items.Add(new SandboxDestinationItemViewModel(this, entry));
        OnPropertyChanged(nameof(IsEmpty)); OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(CountText)); UpdateSuggestions();
        RefreshPresets();
    }

    // The choice is read from the saved hosts and the saved preset, never kept as a second copy.
    private SandboxDestinationChoice CurrentChoice()
    {
        var current = settings.CurrentAgentSandboxes;
        var choice = SandboxDestinationChoice.Evaluate(current.DestinationPreset, current.NetworkPolicy.AllowedHosts);
        // A preset that PodWin no longer lists keeps its hosts in force and reads as Custom.
        return choice.Preset is { } preset && !SandboxDestinationPresets.Listed.Contains(preset)
            ? new(SandboxDestinationChoiceKind.Custom, null, [], [])
            : choice;
    }

    private void RefreshPresets()
    {
        var choice = CurrentChoice();
        var changed = choice.Kind == SandboxDestinationChoiceKind.PresetChanged;
        Presets.Clear();
        foreach (var preset in SandboxDestinationPresets.Listed)
            Presets.Add(new(this, preset,
                isCurrent: choice.Kind == SandboxDestinationChoiceKind.DenyAll
                    ? preset.Hosts.IsEmpty
                    : choice.Preset?.Name == preset.Name,
                isChanged: changed && choice.Preset?.Name == preset.Name));
        Presets.Add(new(this, null, isCurrent: choice.Kind == SandboxDestinationChoiceKind.Custom, isChanged: false));

        HasPresetUpdate = changed;
        if (changed && choice.Preset is { } updated)
        {
            var name = SandboxDestinationText.PresetName(strings, updated.Name);
            PresetUpdateTitle = SandboxDestinationText.Format(strings, "SandboxPresetUpdateNoticeTitle", name);
            PresetUpdateMessage = SandboxDestinationText.Format(strings, "SandboxPresetUpdateNoticeMessage",
                updated.Hosts.Length, settings.CurrentAgentSandboxes.NetworkPolicy.AllowedHosts.Length);
            PresetUpdateActionName = SandboxDestinationText.Format(strings, "SandboxPresetUpdateReviewName", name);
        }
        else
        {
            PresetUpdateTitle = PresetUpdateMessage = PresetUpdateActionName = "";
        }
        ReviewUpdateCommand.NotifyCanExecuteChanged();
    }

    private bool CanReviewUpdate() => HasPresetUpdate && !IsBusy;

    [RelayCommand(CanExecute = nameof(CanReviewUpdate))]
    private async Task ReviewUpdateAsync(CancellationToken token)
    {
        if (CurrentChoice() is { Kind: SandboxDestinationChoiceKind.PresetChanged, Preset: { } preset })
            await ChoosePresetAsync(preset, token);
    }

    // Choosing a preset replaces the list, so it shows the whole new list and asks once. Deny All only narrows, so it asks
    // for nothing. What is saved is the exact preset object that the dialog showed.
    internal async Task ChoosePresetAsync(SandboxDestinationPreset preset, CancellationToken token)
    {
        if (IsBusy || !SandboxDestinationPresets.Listed.Contains(preset)) return;
        Status = ""; InputError = "";
        OnPropertyChanged(nameof(HasStatus)); OnPropertyChanged(nameof(HasInputError));
        if (!settings.CanEditAppearance)
        {
            Status = SandboxDestinationText.Format(strings, "SandboxDestinationErrorBusy");
            OnPropertyChanged(nameof(HasStatus)); return;
        }
        var before = settings.CurrentAgentSandboxes;
        var choice = CurrentChoice();
        var name = SandboxDestinationText.PresetName(strings, preset.Name);
        IsBusy = true;
        try
        {
            if (!preset.Hosts.IsEmpty)
            {
                if (confirmation is null ||
                    !await confirmation.ConfirmAsync(
                        SandboxDestinationText.PresetConsent(
                            strings, preset, choice, before.NetworkPolicy.AllowedHosts), token))
                {
                    Status = strings.GetString("SandboxPresetCanceled"); return;
                }
                var now = settings.CurrentAgentSandboxes;
                if (now.DestinationPreset != before.DestinationPreset ||
                    !now.NetworkPolicy.AllowedHosts.SequenceEqual(before.NetworkPolicy.AllowedHosts, StringComparer.Ordinal))
                {
                    Status = strings.GetString("SandboxPresetChangedMeanwhile");
                    Refresh(); return;
                }
            }
            var committed = await settings.SetAgentSandboxNetworkPolicyAsync(
                preset.Policy, preset.Hosts.IsEmpty ? null : new SandboxDestinationSelection(preset.Name, preset.Version), token);
            Status = committed
                ? preset.Hosts.IsEmpty
                    ? strings.GetString("SandboxPresetDenyAllDone")
                    : SandboxDestinationText.Format(strings, "SandboxPresetAllowed", name)
                : settings.Notice ?? strings.GetString("SandboxDestinationNotSaved");
            Refresh();
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(HasStatus));
        }
    }
    public void UpdateSuggestions()
    {
        Suggestions.Clear();
        var current = settings.CurrentAgentSandboxes.NetworkPolicy;
        foreach (var suggestion in presets.Where(value =>
                     value.Contains(Input ?? "", StringComparison.OrdinalIgnoreCase) &&
                     !current.Covers(value)).Take(8))
            Suggestions.Add(suggestion);
    }
    public void ChooseSuggestion(string suggestion) => Input = suggestion;

    [RelayCommand(CanExecute = nameof(CanEdit))]
    public async Task AddAsync(CancellationToken token)
    {
        Status = "";
        InputError = Classify(Input.Trim());
        OnPropertyChanged(nameof(HasStatus));
        OnPropertyChanged(nameof(HasInputError));
        if (InputError.Length > 0) return;
        NetworkPolicy.TryNormalizeEntry(Input.Trim(), out var entry);
        var proposal = new DestinationProposal(entry!, SandboxDestinationText.AddConsent(strings, entry!));
        if (confirmation is null)
        {
            Status = strings.GetString("SandboxDestinationAddCanceled");
            OnPropertyChanged(nameof(HasStatus)); return;
        }
        IsBusy = true;
        try
        {
            if (!await confirmation.ConfirmAsync(proposal.Content, token))
            {
                Status = strings.GetString("SandboxDestinationAddCanceled"); return;
            }
            await SaveConfirmedAsync(proposal, proposal, token);
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(HasStatus));
        }
    }

    internal async Task SaveConfirmedAsync(
        DestinationProposal proposal, DestinationProposal confirmedProposal, CancellationToken token)
    {
        if (!ReferenceEquals(proposal, confirmedProposal))
            throw new InvalidOperationException("Confirm this exact destination proposal before saving.");
        var current = settings.CurrentAgentSandboxes.NetworkPolicy;
        if (current.Covers(proposal.Entry))
        {
            Status = SandboxDestinationText.Format(strings, "SandboxDestinationErrorDuplicate",
                proposal.Entry);
            return;
        }
        if (current.AllowedHosts.Length >= NetworkPolicy.MaxAllowedHosts)
        {
            Status = SandboxDestinationText.Format(strings, "SandboxDestinationErrorFull",
                NetworkPolicy.MaxAllowedHosts);
            return;
        }
        var committed = await settings.SetAgentSandboxNetworkPolicyAsync(
            new NetworkPolicy([.. current.AllowedHosts, proposal.Entry]), token);
        if (!committed)
        {
            Status = settings.Notice ?? strings.GetString("SandboxDestinationNotSaved"); return;
        }
        reporter?.Report(SandboxNetworkEvent.DestinationAdded, null);
        Status = SandboxDestinationText.Format(strings, "SandboxDestinationAdded", proposal.Entry);
        Input = ""; Refresh(); OnPropertyChanged(nameof(HasInputError));
    }

    internal async Task RemoveAsync(string entry, CancellationToken token)
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            var current = settings.CurrentAgentSandboxes.NetworkPolicy;
            var remaining = current.AllowedHosts.Where(value =>
                !string.Equals(value, entry, StringComparison.Ordinal)).ToArray();
            var committed = await settings.SetAgentSandboxNetworkPolicyAsync(
                new NetworkPolicy(remaining), token);
            if (committed)
                Status = SandboxDestinationText.Format(strings, "SandboxDestinationRemoved", entry);
            else
                Status = settings.Notice ?? strings.GetString("SandboxDestinationNotSaved");
            Refresh();
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(HasStatus));
        }
    }

    private string Classify(string value)
    {
        string Error(string key, params object[] values) =>
            SandboxDestinationText.Format(strings, key, values);
        if (value.Length == 0) return Error("SandboxDestinationErrorEmpty");
        if (value.Contains("://", StringComparison.Ordinal) ||
            value.Contains('/') || value.Contains('?') || value.Contains('#') || value.Contains('@'))
            return Error("SandboxDestinationErrorUrl");
        if (IPAddress.TryParse(value, out _)) return Error("SandboxDestinationErrorIpAddress");
        if (value.Contains(':')) return Error("SandboxDestinationErrorPort");
        if (value.Any(character => character > 0x7f)) return Error("SandboxDestinationErrorNonAscii");
        if ((value.Contains('*') &&
             (!value.StartsWith("*.", StringComparison.Ordinal) ||
              value[NetworkPolicy.WildcardPrefix.Length..].Contains('*'))) ||
            (value.StartsWith("*.", StringComparison.Ordinal) &&
             value[NetworkPolicy.WildcardPrefix.Length..].Split('.').Length < 2))
            return Error("SandboxDestinationErrorWildcard");
        if (!NetworkPolicy.TryNormalizeEntry(value, out var entry)) return Error("SandboxDestinationErrorInvalid");
        var policy = settings.CurrentAgentSandboxes.NetworkPolicy;
        if (policy.Covers(entry) || policy.AllowedHosts.Contains(entry, StringComparer.Ordinal))
            return Error("SandboxDestinationErrorDuplicate", entry);
        if (policy.AllowedHosts.Length >= NetworkPolicy.MaxAllowedHosts)
            return Error("SandboxDestinationErrorFull", NetworkPolicy.MaxAllowedHosts);
        if (!settings.CanEditAppearance) return Error("SandboxDestinationErrorBusy");
        return "";
    }
}

internal sealed record DestinationProposal(string Entry, ConsentContent Content);

using System.Collections.Immutable;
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
        "crates.io", "index.crates.io", "static.crates.io", "github.com", "codeload.github.com",
        "objects.githubusercontent.com", "raw.githubusercontent.com",
    ];
    private IDestinationConfirmation? confirmation;

    internal IUiStrings Strings => strings;

    /// <summary>
    /// A change that the person asked for has ended: the question about a host that was typed is over, a host was removed, or the
    /// question about a preset (or Deny All, or the saved list) is over, whatever the answer was. The page shows where a saved
    /// change landed and looks after the keyboard focus.
    /// </summary>
    public event EventHandler<SandboxDestinationChange>? ChangeEnded;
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
        SyncItems(ReadState().InForce);
        OnPropertyChanged(nameof(IsEmpty)); OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(CountText)); UpdateSuggestions();
        RefreshPresets();
    }

    // The rows keep their objects for as long as their host is in force, and they change where they stand: a row that was
    // replaced would take its Remove button with it, and WinUI leaves the keyboard focus nowhere when the button that has it is
    // destroyed. A host that is gone loses its row, a new host gets one at its place in the list, and a row that is out of
    // order moves.
    private void SyncItems(ImmutableArray<string> inForce)
    {
        for (var index = Items.Count - 1; index >= 0; index--)
            if (!inForce.Contains(Items[index].Entry, StringComparer.Ordinal))
                Items.RemoveAt(index);
        for (var index = 0; index < inForce.Length; index++)
        {
            if (index < Items.Count && string.Equals(Items[index].Entry, inForce[index], StringComparison.Ordinal))
                continue;
            var existing = -1;
            for (var other = index + 1; other < Items.Count && existing < 0; other++)
                if (string.Equals(Items[other].Entry, inForce[index], StringComparison.Ordinal))
                    existing = other;
            if (existing >= 0)
                Items.Move(existing, index);
            else
                Items.Insert(index, new SandboxDestinationItemViewModel(this, inForce[index]));
        }
    }

    // What the saved settings mean is read each time from the saved hosts, the saved choice and the saved typed list, and
    // never kept as a second copy.
    private SandboxDestinationState ReadState() => settings.CurrentAgentSandboxes.DestinationState;

    private void RefreshPresets()
    {
        var state = ReadState();
        var choice = state.Choice;
        var changed = choice.Kind == SandboxDestinationChoiceKind.PresetChanged;
        // A saved typed list can be reviewed from the Custom row only while Custom Approved Hosts is not in force.
        var kept = choice.Kind == SandboxDestinationChoiceKind.Custom ? 0 : state.Kept.Length;
        var listed = SandboxDestinationPresets.Listed;
        bool IsCurrent(SandboxDestinationPreset preset) => choice.Kind == SandboxDestinationChoiceKind.DenyAll
            ? preset.Hosts.IsEmpty
            : choice.Preset?.Name == preset.Name;
        bool IsChanged(SandboxDestinationPreset preset) => changed && choice.Preset?.Name == preset.Name;
        var isCustom = choice.Kind == SandboxDestinationChoiceKind.Custom;

        // The rows keep their objects and are updated where they stand. A row that was replaced would take its button with it,
        // and WinUI leaves the keyboard focus nowhere when the button that has it is destroyed.
        if (Presets.Count == listed.Length + 1 && Presets[^1].Key == SandboxDestinationText.CustomKey &&
            listed.Select((preset, index) => Presets[index].Key == preset.Name).All(same => same))
        {
            for (var index = 0; index < listed.Length; index++)
                Presets[index].Update(IsCurrent(listed[index]), IsChanged(listed[index]), 0);
            Presets[^1].Update(isCustom, false, kept);
        }
        else
        {
            Presets.Clear();
            foreach (var preset in listed)
                Presets.Add(new(this, preset, IsCurrent(preset), IsChanged(preset)));
            Presets.Add(new(this, null, isCurrent: isCustom, isChanged: false, keptCount: kept));
        }

        HasPresetUpdate = changed;
        if (changed && choice.Preset is { } updated)
        {
            var name = SandboxDestinationText.PresetName(strings, updated.Name);
            PresetUpdateTitle = SandboxDestinationText.Format(strings, "SandboxPresetUpdateNoticeTitle", name);
            PresetUpdateMessage = SandboxDestinationText.Format(strings, "SandboxPresetUpdateNoticeMessage",
                updated.Hosts.Length, state.InForce.Length);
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
        if (ReadState().Choice is { Kind: SandboxDestinationChoiceKind.PresetChanged, Preset: { } preset })
            await ChoosePresetAsync(preset, token, SandboxDestinationChangeKind.UpdateReviewed);
    }

    private void ClearMessages()
    {
        Status = ""; InputError = "";
        OnPropertyChanged(nameof(HasStatus)); OnPropertyChanged(nameof(HasInputError));
    }

    // True when the saved hosts, the saved choice or the saved typed list are not what they were when the person was asked.
    private bool ChangedSince(AgentSandboxSettings before)
    {
        var now = settings.CurrentAgentSandboxes;
        return now.DestinationPreset != before.DestinationPreset ||
            !now.NetworkPolicy.AllowedHosts.SequenceEqual(before.NetworkPolicy.AllowedHosts, StringComparer.Ordinal) ||
            !now.CustomHosts.AllowedHosts.SequenceEqual(before.CustomHosts.AllowedHosts, StringComparer.Ordinal);
    }

    // A typed list that is in force when the person moves to Deny All or to a preset is not thrown away: it is saved, not in
    // force, next to any list that was saved before.
    private static NetworkPolicy KeptAfterLeaving(SandboxDestinationState state) => new(
        state.Choice.Kind == SandboxDestinationChoiceKind.Custom
            ? SandboxDestinationState.Union(state.InForce, state.Kept)
            : state.Kept);

    // Choosing a preset replaces the list, so it shows the whole new list and asks once. Deny All only narrows, so it asks
    // for nothing. What is saved is the exact preset object that the dialog showed.
    internal async Task ChoosePresetAsync(
        SandboxDestinationPreset preset, CancellationToken token,
        SandboxDestinationChangeKind ended = SandboxDestinationChangeKind.PresetChosen)
    {
        if (IsBusy || !SandboxDestinationPresets.Listed.Contains(preset)) return;
        ClearMessages();
        if (!settings.CanEditAppearance)
        {
            Status = SandboxDestinationText.Format(strings, "SandboxDestinationErrorBusy");
            OnPropertyChanged(nameof(HasStatus)); return;
        }
        var before = settings.CurrentAgentSandboxes;
        var state = before.DestinationState;
        var name = SandboxDestinationText.PresetName(strings, preset.Name);
        var committed = false;
        IsBusy = true;
        try
        {
            if (!preset.Hosts.IsEmpty)
            {
                if (confirmation is null ||
                    !await confirmation.ConfirmAsync(
                        SandboxDestinationText.PresetConsent(strings, preset, state.Choice, state.InForce), token))
                {
                    Status = strings.GetString("SandboxPresetCanceled"); return;
                }
                if (ChangedSince(before))
                {
                    Status = strings.GetString("SandboxPresetChangedMeanwhile");
                    Refresh(); return;
                }
            }
            committed = await settings.SetAgentSandboxDestinationsAsync(
                preset.Policy, preset.Hosts.IsEmpty ? null : new SandboxDestinationSelection(preset.Name, preset.Version),
                KeptAfterLeaving(state), token);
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
            ChangeEnded?.Invoke(this, new(ended, preset.Name, committed));
        }
    }

    // A list that the person typed and that is saved but not in force comes back only through this review: the whole list
    // first, then one question. It replaces what is in force now, as a preset does.
    internal async Task ReviewKeptListAsync(CancellationToken token)
    {
        if (IsBusy) return;
        ClearMessages();
        if (!settings.CanEditAppearance)
        {
            Status = SandboxDestinationText.Format(strings, "SandboxDestinationErrorBusy");
            OnPropertyChanged(nameof(HasStatus)); return;
        }
        var before = settings.CurrentAgentSandboxes;
        var state = before.DestinationState;
        if (state.Kept.IsEmpty || state.Choice.Kind == SandboxDestinationChoiceKind.Custom) return;
        var committed = false;
        IsBusy = true;
        try
        {
            if (confirmation is null ||
                !await confirmation.ConfirmAsync(
                    SandboxDestinationText.KeptListConsent(strings, state.Kept, state.InForce), token))
            {
                Status = strings.GetString("SandboxPresetCanceled"); return;
            }
            if (ChangedSince(before))
            {
                Status = strings.GetString("SandboxPresetChangedMeanwhile");
                Refresh(); return;
            }
            committed = await settings.SetAgentSandboxDestinationsAsync(
                new NetworkPolicy(state.Kept), SandboxDestinationSelection.Custom, new NetworkPolicy([]), token);
            Status = committed
                ? SandboxDestinationText.Format(strings, "SandboxPresetAllowed",
                    SandboxDestinationText.PresetName(strings, SandboxDestinationText.CustomKey))
                : settings.Notice ?? strings.GetString("SandboxDestinationNotSaved");
            Refresh();
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(HasStatus));
            ChangeEnded?.Invoke(this, new(SandboxDestinationChangeKind.PresetChosen, SandboxDestinationText.CustomKey, committed));
        }
    }
    public void UpdateSuggestions()
    {
        Suggestions.Clear();
        var current = new NetworkPolicy(ReadState().InForce);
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
        var added = false;
        IsBusy = true;
        try
        {
            if (!await confirmation.ConfirmAsync(proposal.Content, token))
            {
                Status = strings.GetString("SandboxDestinationAddCanceled"); return;
            }
            added = await SaveConfirmedAsync(proposal, proposal, token);
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(HasStatus));
            // A question was asked, so the dialog took the keyboard focus, whatever the answer was.
            ChangeEnded?.Invoke(this, new(SandboxDestinationChangeKind.HostAdded, proposal.Entry, added));
        }
    }

    // True when the host was saved.
    internal async Task<bool> SaveConfirmedAsync(
        DestinationProposal proposal, DestinationProposal confirmedProposal, CancellationToken token)
    {
        if (!ReferenceEquals(proposal, confirmedProposal))
            throw new InvalidOperationException("Confirm this exact destination proposal before saving.");
        var state = ReadState();
        var current = new NetworkPolicy(state.InForce);
        if (current.Covers(proposal.Entry))
        {
            Status = SandboxDestinationText.Format(strings, "SandboxDestinationErrorDuplicate",
                proposal.Entry);
            return false;
        }
        if (FullMessage(state) is { } full)
        {
            Status = full;
            return false;
        }
        var committed = await settings.SetAgentSandboxNetworkPolicyAsync(
            new NetworkPolicy([.. state.InForce, proposal.Entry]), token);
        if (!committed)
        {
            Status = settings.Notice ?? strings.GetString("SandboxDestinationNotSaved");
            return false;
        }
        reporter?.Report(SandboxNetworkEvent.DestinationAdded, null);
        Status = SandboxDestinationText.Format(strings, "SandboxDestinationAdded", proposal.Entry);
        Input = ""; Refresh(); OnPropertyChanged(nameof(HasInputError));
        return true;
    }

    // A list can hold 64 hosts. The hosts in force and the typed list that is saved but not in force are one budget, because
    // the saved list must always fit back beside the hosts in force when the person leaves Custom Approved Hosts. The text
    // names a way out that exists: the Custom row offers to review the saved list only while Custom Approved Hosts is not in
    // force, so while it is, the way is to choose Deny all first.
    private string? FullMessage(SandboxDestinationState state)
    {
        if (state.InForce.Length >= NetworkPolicy.MaxAllowedHosts)
            return SandboxDestinationText.Format(strings, "SandboxDestinationErrorFull", NetworkPolicy.MaxAllowedHosts);
        return SandboxDestinationState.Union(state.InForce, state.Kept).Length >= NetworkPolicy.MaxAllowedHosts
            ? SandboxDestinationText.Format(strings, state.Choice.Kind == SandboxDestinationChoiceKind.Custom
                ? "SandboxDestinationErrorFullSavedCustom" : "SandboxDestinationErrorFullSaved", NetworkPolicy.MaxAllowedHosts)
            : null;
    }

    internal async Task RemoveAsync(string entry, CancellationToken token)
    {
        if (IsBusy) return;
        IsBusy = true;
        var committed = false;
        // The Remove button that was pressed is still there when nothing was removed.
        string? focus = entry;
        try
        {
            var current = ReadState().InForce;
            var remaining = current.Where(value =>
                !string.Equals(value, entry, StringComparison.Ordinal)).ToArray();
            committed = await settings.SetAgentSandboxNetworkPolicyAsync(
                new NetworkPolicy(remaining), token);
            if (committed)
            {
                Status = SandboxDestinationText.Format(strings, "SandboxDestinationRemoved", entry);
                focus = HostToFocusAfterRemoving(current, entry);
            }
            else
                Status = settings.Notice ?? strings.GetString("SandboxDestinationNotSaved");
            Refresh();
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(HasStatus));
            // The buttons were off while the list was saved, and the button that had the focus may be gone with its host.
            ChangeEnded?.Invoke(this, new(SandboxDestinationChangeKind.HostRemoved, entry, committed, focus));
        }
    }

    // The Remove button that takes the keyboard focus after a host was removed: the one of the host that took its place, else
    // the one of the host before it. Null when no host is left, or when the host was not in the list.
    internal static string? HostToFocusAfterRemoving(ImmutableArray<string> before, string removed)
    {
        var index = before.IndexOf(removed);
        if (index < 0) return null;
        if (index + 1 < before.Length) return before[index + 1];
        return index > 0 ? before[index - 1] : null;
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
        var state = ReadState();
        var policy = new NetworkPolicy(state.InForce);
        if (policy.Covers(entry) || policy.AllowedHosts.Contains(entry, StringComparer.Ordinal))
            return Error("SandboxDestinationErrorDuplicate", entry);
        if (FullMessage(state) is { } full) return full;
        if (!settings.CanEditAppearance) return Error("SandboxDestinationErrorBusy");
        return "";
    }
}

internal sealed record DestinationProposal(string Entry, ConsentContent Content);

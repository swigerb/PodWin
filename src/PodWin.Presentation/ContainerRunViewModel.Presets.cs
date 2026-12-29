using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using PodWin.Core;

namespace PodWin.Presentation;

public enum RunPresetPromptKind { None, Replace, Delete }

// Saved presets: save, apply, rename and delete, with a question before a preset is replaced or deleted.
public sealed partial class ContainerRunViewModel
{
    private RunPresetPromptKind promptKind;
    private string promptName = "";
    private bool promptIncludesHiddenValues;

    public ObservableCollection<string> PresetNames { get; } = [];

    public bool ArePresetsAvailable => services.Presets is not null;
    public string PresetsHeader => HasPresetNotice
        ? string.Format(
            CultureInfo.CurrentCulture, strings.GetString("ContainerRunGroupHeaderAttention"),
            Header("ContainerRunGroupPresets", PresetNames.Count))
        : Header("ContainerRunGroupPresets", PresetNames.Count);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanApplyPreset), nameof(CanRenamePreset), nameof(CanDeletePreset))]
    public partial string? SelectedPreset { get; set; }

    /// <summary>The name to save under, or the new name for a rename.</summary>
    [ObservableProperty]
    public partial string PresetName { get; set; } = "";

    /// <summary>Unchecked each time. A hidden value is saved only when the person asks, and then it is encrypted.</summary>
    [ObservableProperty]
    public partial bool IncludeHiddenValues { get; set; }

    [ObservableProperty]
    public partial string PresetMessage { get; private set; } = "";

    /// <summary>Said when the presets file is damaged, newer or unreadable. The file is kept as it is.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPresetNotice))]
    public partial string PresetNotice { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPresetPrompt))]
    public partial string PresetPromptText { get; private set; } = "";

    [ObservableProperty]
    public partial string PresetPromptConfirmText { get; private set; } = "";

    public bool HasPresetNotice => PresetNotice.Length > 0;
    public bool HasPresetPrompt => promptKind != RunPresetPromptKind.None;
    public bool CanSavePreset => services.Presets is { CanSave: true };
    public bool CanApplyPreset => SelectedPreset is not null;
    public bool CanRenamePreset => SelectedPreset is not null && CanSavePreset;
    public bool CanDeletePreset => SelectedPreset is not null && CanSavePreset;

    /// <summary>The list can be replaced by a new one only when the file holds something that PodWin did not read.</summary>
    public bool CanStartNewPresetList =>
        services.Presets is { Notice: RunPresetLoadNotice.Invalid or RunPresetLoadNotice.UnsupportedSchema };

    partial void OnSelectedPresetChanged(string? value)
    {
        if (value is not null)
            PresetName = value;
    }

    public async Task LoadPresetsAsync(CancellationToken cancellationToken = default)
    {
        if (services.Presets is not { } catalog)
            return;

        await catalog.LoadAsync(cancellationToken);
        RefreshPresets(null);
    }

    public async Task SavePresetAsync(CancellationToken cancellationToken = default)
    {
        if (services.Presets is null)
            return;

        var name = RunPresetLimits.Normalize(PresetName);
        if (name is null)
        {
            PresetMessage = strings.GetString("ContainerRunPresetNameInvalid");
            return;
        }

        if (services.Presets.Find(name) is not null)
        {
            Ask(RunPresetPromptKind.Replace, name, IncludeHiddenValues);
            return;
        }

        await SaveAsync(name, replace: false, IncludeHiddenValues, cancellationToken);
    }

    public async Task RenamePresetAsync(CancellationToken cancellationToken = default)
    {
        if (services.Presets is not { } catalog || SelectedPreset is not { } selected)
            return;

        var result = await catalog.RenameAsync(selected, PresetName, cancellationToken);
        var name = RunPresetLimits.Normalize(PresetName) ?? selected;
        Report(result, name, result == RunPresetResult.Renamed ? name : selected);
    }

    public void AskToDeletePreset()
    {
        if (SelectedPreset is { } selected)
            Ask(RunPresetPromptKind.Delete, selected, false);
    }

    public async Task ConfirmPresetPromptAsync(CancellationToken cancellationToken = default)
    {
        var kind = promptKind;
        var name = promptName;
        var includeHidden = promptIncludesHiddenValues;
        ClearPrompt();
        if (services.Presets is not { } catalog)
            return;

        if (kind == RunPresetPromptKind.Replace)
            await SaveAsync(name, replace: true, includeHidden, cancellationToken);
        else if (kind == RunPresetPromptKind.Delete)
            Report(await catalog.DeleteAsync(name, cancellationToken), name, null);
    }

    public void CancelPresetPrompt() => ClearPrompt();

    public async Task StartNewPresetListAsync(CancellationToken cancellationToken = default)
    {
        if (services.Presets is not { } catalog || !CanStartNewPresetList)
            return;

        await catalog.StartNewAsync(cancellationToken);
        PresetMessage = strings.GetString("ContainerRunPresetStartedNew");
        RefreshPresets(null);
    }

    /// <summary>Fills in the form with the chosen preset. Nothing is run, and a hidden value that was left out is asked for again.</summary>
    public RunFormApplyResult ApplySelectedPreset()
    {
        if (SelectedPreset is not { } selected || services.Presets?.Find(selected) is not { } preset)
        {
            PresetMessage = strings.GetString("ContainerRunPresetNotFound");
            return new(false, PresetMessage);
        }

        // A value that the preset doesn't have must be entered again. PodWin never leaves it empty by itself.
        var values = preset.Values with
        {
            Environment = [.. preset.Values.Environment.Select(variable =>
                variable.Value is null ? variable with { Required = true } : variable)]
        };
        var result = Apply(values);
        // What a command left out no longer says anything about these values.
        if (result.Applied)
            CommandMessage = "";
        PresetMessage = result.Applied
            ? AppliedMessage(preset)
            : result.Problem;
        return result;
    }

    // A saved value that Windows can't decrypt is named, so that the person knows why the form asks for it.
    private string AppliedMessage(RunPreset preset)
    {
        var applied = Format("ContainerRunPresetApplied", preset.Name);
        return preset.UnreadableHiddenValues.IsEmpty
            ? applied
            : applied + " " + Format("ContainerRunPresetUndecryptable", string.Join(
                ", ", preset.UnreadableHiddenValues.Keys.Select(index => preset.Values.Environment[index].Name)));
    }

    private async Task SaveAsync(string name, bool replace, bool includeHiddenValues, CancellationToken cancellationToken)
    {
        var result = await services.Presets!.SaveAsync(name, GetValues(), includeHiddenValues, replace, cancellationToken);
        IncludeHiddenValues = false;
        Report(result, name, result is RunPresetResult.Saved or RunPresetResult.Replaced ? name : SelectedPreset);
    }

    private void Ask(RunPresetPromptKind kind, string name, bool includeHiddenValues)
    {
        promptKind = kind;
        promptName = name;
        promptIncludesHiddenValues = includeHiddenValues;
        PresetPromptText = string.Format(
            CultureInfo.CurrentCulture,
            strings.GetString(kind == RunPresetPromptKind.Replace ? "ContainerRunPresetPromptReplace" : "ContainerRunPresetPromptDelete"),
            name);
        PresetPromptConfirmText = strings.GetString(
            kind == RunPresetPromptKind.Replace ? "ContainerRunPresetPromptReplaceButton" : "ContainerRunPresetPromptDeleteButton");
        OnPropertyChanged(nameof(HasPresetPrompt));
    }

    private void ClearPrompt()
    {
        promptKind = RunPresetPromptKind.None;
        promptName = "";
        promptIncludesHiddenValues = false;
        PresetPromptText = "";
        PresetPromptConfirmText = "";
        OnPropertyChanged(nameof(HasPresetPrompt));
    }

    private void Report(RunPresetResult result, string name, string? select)
    {
        PresetMessage = result switch
        {
            RunPresetResult.Saved => Format("ContainerRunPresetSaved", name),
            RunPresetResult.Replaced => Format("ContainerRunPresetReplaced", name),
            RunPresetResult.Renamed => Format("ContainerRunPresetRenamed", name),
            RunPresetResult.Deleted => Format("ContainerRunPresetDeleted", name),
            RunPresetResult.NameInvalid => strings.GetString("ContainerRunPresetNameInvalid"),
            RunPresetResult.NameTaken => strings.GetString("ContainerRunPresetNameTaken"),
            RunPresetResult.LimitReached => strings.GetString("ContainerRunPresetLimitReached"),
            RunPresetResult.NotFound => strings.GetString("ContainerRunPresetNotFound"),
            RunPresetResult.Unavailable => strings.GetString("ContainerRunPresetUnavailable"),
            RunPresetResult.TooLarge => strings.GetString("ContainerRunPresetTooLarge"),
            _ => strings.GetString("ContainerRunPresetFailed")
        };
        RefreshPresets(select);
    }

    // The list changes in place, so the box keeps working. A change of the list clears the chosen name, so it is chosen again.
    private void RefreshPresets(string? select)
    {
        var names = (services.Presets?.Presets ?? []).Select(preset => preset.Name).ToArray();
        if (!PresetNames.SequenceEqual(names))
        {
            PresetNames.Clear();
            foreach (var name in names)
                PresetNames.Add(name);
        }

        SelectedPreset = select is not null && names.Contains(select, StringComparer.OrdinalIgnoreCase)
            ? names.First(name => string.Equals(name, select, StringComparison.OrdinalIgnoreCase))
            : null;
        PresetNotice = services.Presets?.Notice switch
        {
            RunPresetLoadNotice.Invalid => strings.GetString("ContainerRunPresetNoticeInvalid"),
            RunPresetLoadNotice.UnsupportedSchema => strings.GetString("ContainerRunPresetNoticeNewer"),
            RunPresetLoadNotice.Unreadable => strings.GetString("ContainerRunPresetNoticeUnreadable"),
            _ => ""
        };
        OnPropertyChanged(nameof(PresetsHeader));
        OnPropertyChanged(nameof(CanSavePreset));
        OnPropertyChanged(nameof(CanApplyPreset));
        OnPropertyChanged(nameof(CanRenamePreset));
        OnPropertyChanged(nameof(CanDeletePreset));
        OnPropertyChanged(nameof(CanStartNewPresetList));
    }

    private string Format(string key, string name) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString(key), name);
}

using System.Collections.Immutable;
using PodWin.Core;

namespace PodWin.Presentation;

public enum RunPresetResult
{
    Saved,
    Replaced,
    Renamed,
    Deleted,
    /// <summary>The name is empty, longer than 64 characters or has a control character.</summary>
    NameInvalid,
    NameTaken,
    LimitReached,
    NotFound,
    /// <summary>The file holds something that PodWin did not read, so it can't be changed until the person starts a new list.</summary>
    Unavailable,
    TooLarge,
    Failed
}

/// <summary>
/// The list of presets and the rules for it: up to 50, each with its own name of 1 to 64 characters, compared without regard
/// to case. Every change is saved at once, and a change that can't be saved leaves the list as it was.
/// </summary>
public sealed class RunPresetCatalog(IRunPresetStore store) : IDisposable
{
    private readonly SemaphoreSlim gate = new(1, 1);

    public void Dispose() => gate.Dispose();

    public ImmutableArray<RunPreset> Presets { get; private set; } = [];

    public RunPresetLoadNotice Notice { get; private set; }

    /// <summary>False when the file holds something that PodWin did not read. Then nothing is saved.</summary>
    public bool CanSave { get; private set; } = true;

    public RunPreset? Find(string name) => IndexOf(Presets, name) is var index and >= 0 ? Presets[index] : null;

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Apply(await store.LoadAsync(cancellationToken).ConfigureAwait(false));
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Saves the form's values under a name. A name that is taken needs <paramref name="replace"/>, which the person gives by
    /// answering a question about that exact name. Hidden values are saved only when <paramref name="includeHiddenValues"/>.
    /// </summary>
    public Task<RunPresetResult> SaveAsync(
        string name, RunFormValues values, bool includeHiddenValues, bool replace, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(values);

        var normalized = RunPresetLimits.Normalize(name);
        return normalized is null
            ? Task.FromResult(RunPresetResult.NameInvalid)
            : ChangeAsync(presets =>
            {
                var existing = IndexOf(presets, normalized);
                if (existing >= 0 && !replace)
                    return (RunPresetResult.NameTaken, default);
                if (existing < 0 && presets.Length >= RunPresetLimits.MaximumPresets)
                    return (RunPresetResult.LimitReached, default);

                var preset = new RunPreset(normalized, ForTheList(values, includeHiddenValues), includeHiddenValues);
                return existing >= 0
                    ? (RunPresetResult.Replaced, presets.SetItem(existing, preset))
                    : (RunPresetResult.Saved, presets.Add(preset));
            }, cancellationToken);
    }

    public Task<RunPresetResult> RenameAsync(string name, string newName, CancellationToken cancellationToken)
    {
        var normalized = RunPresetLimits.Normalize(newName);
        return normalized is null
            ? Task.FromResult(RunPresetResult.NameInvalid)
            : ChangeAsync(presets =>
            {
                var index = IndexOf(presets, name);
                if (index < 0)
                    return (RunPresetResult.NotFound, default);
                // A change of case only is a rename of the same preset, not a clash with itself.
                if (presets.Where((_, other) => other != index).Any(preset => SameName(preset.Name, normalized)))
                    return (RunPresetResult.NameTaken, default);
                return (RunPresetResult.Renamed, presets.SetItem(index, presets[index] with { Name = normalized }));
            }, cancellationToken);
    }

    public Task<RunPresetResult> DeleteAsync(string name, CancellationToken cancellationToken) =>
        ChangeAsync(presets =>
        {
            var index = IndexOf(presets, name);
            return index < 0 ? (RunPresetResult.NotFound, default) : (RunPresetResult.Deleted, presets.RemoveAt(index));
        }, cancellationToken);

    /// <summary>Sets a file aside that PodWin did not read, and starts with an empty list. The old file is kept.</summary>
    public async Task StartNewAsync(CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await store.StartNewAsync(cancellationToken).ConfigureAwait(false);
            Apply(await store.LoadAsync(cancellationToken).ConfigureAwait(false));
        }
        finally
        {
            gate.Release();
        }
    }

    // A change returns its result and the new list, or a default list when nothing is to be saved.
    private async Task<RunPresetResult> ChangeAsync(
        Func<ImmutableArray<RunPreset>, (RunPresetResult Result, ImmutableArray<RunPreset> Updated)> change,
        CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!CanSave)
                return RunPresetResult.Unavailable;

            var (result, updated) = change(Presets);
            if (updated.IsDefault)
                return result;

            try
            {
                await store.SaveAsync(updated, cancellationToken).ConfigureAwait(false);
            }
            catch (RunPresetsTooLargeException)
            {
                return RunPresetResult.TooLarge;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // The file may have changed since it was read, so the list is read again.
                Apply(await store.LoadAsync(cancellationToken).ConfigureAwait(false));
                return RunPresetResult.Failed;
            }

            Presets = updated;
            return result;
        }
        finally
        {
            gate.Release();
        }
    }

    private void Apply(RunPresetLoadResult loaded)
    {
        Presets = loaded.Presets;
        Notice = loaded.Notice;
        CanSave = loaded.CanSave;
    }

    // The list holds what a restart would read from the file, because a preset that is applied in the same session has to be the
    // one that the file gives later. So a hidden value is kept only when the person asked for it, and the required flag and the
    // license, which belong to a starter and are not saved, are not kept either. The store never gets a hidden value that was
    // not to be saved.
    private static RunFormValues ForTheList(RunFormValues values, bool includeHiddenValues) => values with
    {
        Environment = [.. values.Environment.Select(variable => new RunFormEnvironmentValue(
            variable.Name,
            variable.Hidden && !includeHiddenValues || IsNotEntered(variable) ? null : variable.Value,
            variable.Hidden))]
    };

    // A value that the form still asks for is missing, not empty. It is saved as missing, so the form asks for it again.
    private static bool IsNotEntered(RunFormEnvironmentValue variable) =>
        variable.Required && variable.Value is not { IsEmpty: false };

    private static int IndexOf(ImmutableArray<RunPreset> presets, string name)
    {
        for (var index = 0; index < presets.Length; index++)
            if (SameName(presets[index].Name, name))
                return index;
        return -1;
    }

    private static bool SameName(string left, string? right) =>
        string.Equals(left, right?.Trim(), StringComparison.OrdinalIgnoreCase);
}

using CommunityToolkit.Mvvm.ComponentModel;
using PodWin.Core;
using PodWin.Core.Contracts;

namespace PodWin.Presentation;

public sealed partial class SettingsViewModel(ISettingsStore store, IUiStrings strings) : ObservableObject
{
    private static readonly (SettingsLoadNotice Flag, string Key)[] loadNoticeKeys =
    [
        (SettingsLoadNotice.UnsupportedSchema, "SettingsLoadUnsupportedSchema"),
        (SettingsLoadNotice.Invalid, "SettingsLoadInvalid"),
        (SettingsLoadNotice.Unreadable, "SettingsLoadUnreadable"),
        (SettingsLoadNotice.PlacementIgnored, "SettingsLoadPlacementIgnored"),
        (SettingsLoadNotice.AgentSandboxesIgnored, "SettingsLoadAgentSandboxesIgnored"),
        (SettingsLoadNotice.OwnedSessionIgnored, "SettingsLoadOwnedSessionIgnored"),
    ];

    private Task? loadTask;
    private AppSettings loadedSettings = new();
    private bool requiresExplicitSave;

    public AgentSandboxSettings CurrentAgentSandboxes =>
        Volatile.Read(ref loadedSettings).AgentSandboxes ?? AgentSandboxSettings.DisabledDefaults;

    public double AgentSandboxCpuValue => CurrentAgentSandboxes.CpuCount;

    public double AgentSandboxMemoryValue => CurrentAgentSandboxes.MemorySizeInMB;

    public double AgentSandboxOutputBudgetMiBValue =>
        CurrentAgentSandboxes.Limits.CumulativeOutputBudgetBytes / (double)AgentSandboxSettings.BytesPerMiB;

    public WindowPlacement? CurrentPlacement => Volatile.Read(ref loadedSettings).Placement;

    public SessionCreationRequest CurrentOwnedSession(SessionCreationRequest legacyRequest)
    {
        ArgumentNullException.ThrowIfNull(legacyRequest);
        var persisted = Volatile.Read(ref loadedSettings).OwnedSession;
        return SessionSetupValidator.IsStructurallyPersistable(persisted)
            ? persisted!
            : legacyRequest;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditAppearance))]
    public partial bool IsLoaded { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditAppearance))]
    public partial bool IsSaving { get; private set; }

    public bool CanEditAppearance => IsLoaded && !IsSaving;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AppearanceIndex))]
    public partial Appearance Appearance { get; set; }

    public int AppearanceIndex => (int)Appearance;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotice))]
    public partial string? Notice { get; set; }

    public bool HasNotice => Notice is not null;

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        try
        {
            await (loadTask ??= LoadCoreAsync(cancellationToken));
        }
        catch
        {
            loadTask = null;
            throw;
        }
    }

    private async Task LoadCoreAsync(CancellationToken cancellationToken)
    {
        var result = await store.LoadAsync(cancellationToken);
        loadedSettings = result.Settings;
        requiresExplicitSave = result.RequiresExplicitSave;
        Appearance = result.Settings.Appearance;
        Notice = DescribeLoadNotice(result.Notice);
        IsLoaded = true;
        OnPropertyChanged(nameof(AgentSandboxCpuValue));
        OnPropertyChanged(nameof(AgentSandboxMemoryValue));
        OnPropertyChanged(nameof(AgentSandboxOutputBudgetMiBValue));
    }

    // Each load problem is one localized sentence; combined problems keep a fixed order.
    private string? DescribeLoadNotice(SettingsLoadNotice notice)
    {
        var sentences = loadNoticeKeys.Where(entry => notice.HasFlag(entry.Flag))
            .Select(entry => strings.GetString(entry.Key)).ToList();
        return sentences.Count == 0 ? null : string.Join(' ', sentences);
    }

    public async Task SetAppearanceAsync(Appearance appearance, CancellationToken cancellationToken)
    {
        if (!CanEditAppearance)
            return;

        IsSaving = true;
        try
        {
            Appearance = appearance;
            var updated = loadedSettings with { Appearance = appearance };
            await store.SaveAsync(updated, cancellationToken);
            loadedSettings = updated;
            requiresExplicitSave = false;
            Notice = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Notice = strings.GetString("SettingsAppearanceNotSaved");
        }
        finally
        {
            IsSaving = false;
        }
    }

    public async Task SetAgentSandboxSettingsAsync(AgentSandboxSettings settings, CancellationToken cancellationToken)
    {
        if (!CanEditAppearance)
            throw new InvalidOperationException("Settings are loading or another save is in progress; sandbox preferences were not saved.");

        IsSaving = true;
        try
        {
            var updated = loadedSettings with { AgentSandboxes = settings };
            await store.SaveAsync(updated, cancellationToken);
            loadedSettings = updated;
            requiresExplicitSave = false;
            Notice = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Notice = strings.GetString("SettingsAgentSandboxesNotSaved");
        }
        finally
        {
            IsSaving = false;
        }
    }

    // A change of the hosts by hand makes the choice Custom Approved Hosts, or Deny All when no host is left. The typed list
    // that is saved but not in force stays as it is.
    public Task<bool> SetAgentSandboxNetworkPolicyAsync(
        NetworkPolicy policy, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(policy);
        return SetAgentSandboxNetworkPolicyAsync(
            policy, policy.AllowedHosts.IsEmpty ? null : SandboxDestinationSelection.Custom, cancellationToken);
    }

    public Task<bool> SetAgentSandboxNetworkPolicyAsync(
        NetworkPolicy policy, SandboxDestinationSelection? selection, CancellationToken cancellationToken) =>
        SetAgentSandboxDestinationsAsync(policy, selection, CurrentAgentSandboxes.CustomHosts, cancellationToken);

    // Saves the hosts, the saved choice and the typed list that is not in force as one change, so that moving a list in or out
    // of force never leaves the three out of step. Returns whether exactly this state was committed.
    public async Task<bool> SetAgentSandboxDestinationsAsync(
        NetworkPolicy policy, SandboxDestinationSelection? selection, NetworkPolicy customHosts,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(customHosts);
        if (!CanEditAppearance)
            return false;

        var beforeSave = loadedSettings;
        await SetAgentSandboxSettingsAsync(
            CurrentAgentSandboxes.WithDestinations(policy, selection, customHosts),
            cancellationToken);
        var committed = CurrentAgentSandboxes;
        return !ReferenceEquals(beforeSave, loadedSettings) &&
            committed.NetworkPolicy.AllowedHosts.SequenceEqual(policy.AllowedHosts, StringComparer.Ordinal) &&
            committed.DestinationPreset == selection &&
            committed.CustomHosts.AllowedHosts.SequenceEqual(customHosts.AllowedHosts, StringComparer.Ordinal);
    }

    public async Task<bool> SetOwnedSessionAsync(
        SessionCreationRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!CanEditAppearance ||
            !SessionSetupValidator.IsStructurallyPersistable(request))
        {
            Notice = strings.GetString("SettingsOwnedSessionNotSaved");
            return false;
        }
        IsSaving = true;
        try
        {
            var updated = loadedSettings with { OwnedSession = request };
            await store.SaveAsync(updated, cancellationToken);
            loadedSettings = updated;
            requiresExplicitSave = false;
            Notice = null;
            return true;
        }
        catch (Exception ex) when (
            ex is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            Notice = strings.GetString("SettingsOwnedSessionNotSaved");
            return false;
        }
        finally
        {
            IsSaving = false;
        }
    }

    // NumberBox reports NaN for non-numeric text. Anything that is not a whole number
    // inside the validated sandbox range is refused before it can reach the store.
    public async Task<bool> SetAgentSandboxResourcesAsync(double cpuCount, double memorySizeInMB, CancellationToken cancellationToken)
    {
        try
        {
            if (!CanEditAppearance ||
                !IsWholeNumberInRange(cpuCount, AgentSandboxSettings.MinCpuCount, AgentSandboxSettings.MaxCpuCount) ||
                !IsWholeNumberInRange(memorySizeInMB, AgentSandboxSettings.MinMemorySizeInMB, AgentSandboxSettings.MaxMemorySizeInMB))
                return false;

            var current = CurrentAgentSandboxes;
            var cpu = (uint)cpuCount;
            var memory = (uint)memorySizeInMB;
            if (cpu != current.CpuCount || memory != current.MemorySizeInMB)
                await SetAgentSandboxSettingsAsync(current.WithResources(cpu, memory), cancellationToken);
            var committed = CurrentAgentSandboxes;
            return committed.CpuCount == cpu && committed.MemorySizeInMB == memory;
        }
        finally
        {
            // Re-publish the committed values so the UI snaps back after a refusal or failed save.
            OnPropertyChanged(nameof(AgentSandboxCpuValue));
            OnPropertyChanged(nameof(AgentSandboxMemoryValue));
        }
    }

    public async Task<bool> SetAgentSandboxOutputBudgetAsync(double outputBudgetMiB, CancellationToken cancellationToken)
    {
        try
        {
            if (!CanEditAppearance ||
                !IsWholeNumberInRange(outputBudgetMiB,
                    AgentSandboxSettings.MinOutputBudgetMiB, AgentSandboxSettings.MaxOutputBudgetMiB))
                return false;

            var outputBudgetBytes = checked((int)outputBudgetMiB * AgentSandboxSettings.BytesPerMiB);
            var current = CurrentAgentSandboxes;
            if (outputBudgetBytes != current.Limits.CumulativeOutputBudgetBytes)
            {
                var limits = current.Limits;
                await SetAgentSandboxSettingsAsync(
                    current.WithLimits(new SandboxLimits(limits.RuntimeTtlSeconds, limits.CommandTimeoutSeconds,
                        limits.OutputLimitBytes, limits.TokenBudget, outputBudgetBytes)),
                    cancellationToken);
            }
            return CurrentAgentSandboxes.Limits.CumulativeOutputBudgetBytes == outputBudgetBytes;
        }
        finally
        {
            // Re-publish the committed value so the UI snaps back after a refusal or failed save.
            OnPropertyChanged(nameof(AgentSandboxOutputBudgetMiBValue));
        }
    }

    private static bool IsWholeNumberInRange(double value, uint minimum, uint maximum) =>
        value == Math.Floor(value) && value >= minimum && value <= maximum;

    // Placement is best-effort convenience state: a failed save never sets Notice
    // and never blocks closing. Invalid placements are refused before the store sees them,
    // and a file that needs repair or migration is left for an explicit user save.
    public async Task<bool> SetPlacementAsync(WindowPlacement? placement, CancellationToken cancellationToken)
    {
        if (!CanEditAppearance || requiresExplicitSave || placement is { IsValid: false })
            return false;

        IsSaving = true;
        try
        {
            var updated = loadedSettings with { Placement = placement };
            await store.SaveAsync(updated, cancellationToken);
            loadedSettings = updated;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        finally
        {
            IsSaving = false;
        }
    }
}

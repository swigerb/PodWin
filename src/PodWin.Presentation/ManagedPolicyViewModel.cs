using System.Collections.Immutable;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using PodWin.Core.Policy;

namespace PodWin.Presentation;

public enum ManagedPolicyKind
{
    Containers,
    PrivilegedContainers,
    Registries
}

/// <summary>One row of <b>Managed by your organization</b>.</summary>
/// <param name="State">
/// One of the four states. A list of registries that is set is <see cref="WslPolicyState.Allowed"/>: only those registries
/// are. The list has no Blocked state, because WSL treats an empty list as no list.
/// </param>
/// <param name="Detail">One short sentence under the row, or empty when the state says it all.</param>
public sealed record ManagedPolicyRow(
    ManagedPolicyKind Kind,
    WslPolicyState State,
    string Label,
    string StateText,
    string Detail,
    string PolicyAutomationId,
    string AccessibleName)
{
    public bool HasDetail => Detail.Length > 0;
}

/// <summary>The words of the policy states and their reasons. The four words are never merged.</summary>
public static class ManagedPolicyText
{
    public static string State(IUiStrings strings, WslPolicyState state) => strings.GetString(state switch
    {
        WslPolicyState.Allowed => "ManagedPolicyStateAllowed",
        WslPolicyState.Blocked => "ManagedPolicyStateBlocked",
        WslPolicyState.NotConfigured => "ManagedPolicyStateNotConfigured",
        WslPolicyState.CouldNotRead => "ManagedPolicyStateCouldNotRead",
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Unknown policy state.")
    });

    /// <summary>Why PodWin could not read a value, in a sentence. A value that was read has no reason.</summary>
    public static string? Reason(IUiStrings strings, WslPolicyReadFailure failure) => failure switch
    {
        WslPolicyReadFailure.None => null,
        WslPolicyReadFailure.AccessDenied => strings.GetString("ManagedPolicyReasonAccessDenied"),
        WslPolicyReadFailure.WrongType => strings.GetString("ManagedPolicyReasonWrongType"),
        WslPolicyReadFailure.InvalidValue => strings.GetString("ManagedPolicyReasonInvalidValue"),
        WslPolicyReadFailure.Failed => strings.GetString("ManagedPolicyReasonFailed"),
        _ => throw new ArgumentOutOfRangeException(nameof(failure), failure, "Unknown read failure.")
    };

    /// <summary>The state of the registry list, for a diagnostic text. It names no registry and counts none.</summary>
    public static string Registries(IUiStrings strings, RegistryAllowlistState state) => strings.GetString(state switch
    {
        RegistryAllowlistState.Configured => "EnvironmentDiagnosticsPolicyConfigured",
        RegistryAllowlistState.NotConfigured => "ManagedPolicyStateNotConfigured",
        RegistryAllowlistState.CouldNotRead => "ManagedPolicyStateCouldNotRead",
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Unknown registry list state.")
    });
}

/// <summary>
/// The Environment page's section <b>Managed by your organization</b>: three read-only rows and, when a list of allowed
/// registries is set, that list. It appears only when at least one policy is set or could not be read. It never changes a
/// policy and never suggests a way around one.
/// </summary>
public sealed partial class ManagedPolicyViewModel : ObservableObject
{
    private readonly IUiStrings strings;
    private readonly ManagedPolicy policy;
    private readonly Func<DateTimeOffset> now;

    // The reads of the policy that this model has seen, and whether the one that is running now is its own Refresh.
    private int readsSeen;
    private bool refreshing;

    // The line that names the time of a read is true only until the next read. A confirmation of a copy stays true.
    private bool statusNamesARead;

    public ManagedPolicyViewModel(IUiStrings strings, ManagedPolicy policy, Func<DateTimeOffset>? now = null)
    {
        this.strings = strings ?? throw new ArgumentNullException(nameof(strings));
        this.policy = policy ?? throw new ArgumentNullException(nameof(policy));
        this.now = now ?? (() => DateTimeOffset.Now);
        policy.Changed += (_, _) => PolicyChanged();
        Project();
        readsSeen = policy.Reads;
    }

    public string Heading => strings.GetString("ManagedPolicyHeading");
    public string Caption => strings.GetString("ManagedPolicyCaption");
    public string RefreshLabel => strings.GetString("ManagedPolicyRefresh");
    public string RefreshAccessibleName => strings.GetString("ManagedPolicyRefreshName");
    public string CopyListLabel => strings.GetString("ManagedPolicyCopyList");
    public string CopyListAccessibleName => strings.GetString("ManagedPolicyCopyListName");
    public string RegistryListName => strings.GetString("ManagedPolicyRegistriesLabel");

    /// <summary>The state of each policy for a diagnostic text, or null before the first reading. It names no registry.</summary>
    public PolicyDiagnostics? Diagnostics => policy.Snapshot is { } snapshot ? PolicyDiagnostics.From(snapshot) : null;

    /// <summary>False when no policy is set and none could not be read. The section is then not on the page at all.</summary>
    [ObservableProperty]
    public partial bool IsVisible { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<ManagedPolicyRow> Rows { get; private set; } = [];

    /// <summary>The registries of the list, exactly as stored and in the order of their value names.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<string> Registries { get; private set; } = [];

    [ObservableProperty]
    public partial bool HasRegistries { get; private set; }

    /// <summary>What the last Refresh or Copy list did. Empty until one of them runs, and again after the page opens.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStatusVisible))]
    public partial string Status { get; private set; } = "";

    public bool IsStatusVisible => Status.Length > 0;

    /// <summary>
    /// Reads the policy again. A page that opens passes <paramref name="report"/> false, and says nothing. Discovery reads
    /// the policy too, so a line that names the time of this read goes when another read follows it.
    /// </summary>
    public void Refresh(bool report = true)
    {
        refreshing = true;
        try
        {
            policy.Refresh();
        }
        finally
        {
            refreshing = false;
        }
        readsSeen = policy.Reads;
        Say(report
            ? string.Format(CultureInfo.CurrentCulture, strings.GetString("ManagedPolicyRead"), now().ToString("T", CultureInfo.CurrentCulture))
            : "", namesARead: report);
    }

    /// <summary>
    /// Copies the allowed registries, one on each line, and says whether that worked. It copies the list that is on the
    /// page and nothing else, and keeps it out of the clipboard history and the cloud clipboard.
    /// </summary>
    public bool CopyList(IClipboardTextWriter clipboard)
    {
        ArgumentNullException.ThrowIfNull(clipboard);
        if (!HasRegistries)
            return false;
        var list = Registries;
        var copied = ClipboardCopy.TryCopy(clipboard, () => string.Join(Environment.NewLine, list), ClipboardWriteOptions.Private);
        Say(strings.GetString(copied ? "ManagedPolicyCopied" : "ManagedPolicyCopyFailed"));
        return copied;
    }

    // Every press is confirmed, also a second press with the same result, and the same text again is not a change.
    private void Say(string text, bool namesARead = false)
    {
        statusNamesARead = namesARead;
        Status = "";
        Status = text;
    }

    private void PolicyChanged()
    {
        Project();
        // Only a read changes what the line says. The answer of WSLc is no read of the policy.
        if (policy.Reads == readsSeen)
            return;
        readsSeen = policy.Reads;
        if (!refreshing && statusNamesARead)
            Say("");
    }

    private void Project()
    {
        var snapshot = policy.Snapshot;
        if (snapshot is null)
        {
            IsVisible = false;
            Rows = [];
            Registries = [];
            HasRegistries = false;
            return;
        }

        var registries = snapshot.Registries;
        var listed = registries.State == RegistryAllowlistState.Configured
            ? registries.Entries.Select(entry => entry.Value).ToImmutableArray()
            : ImmutableArray<string>.Empty;
        var registryState = registries.State switch
        {
            RegistryAllowlistState.Configured => WslPolicyState.Allowed,
            RegistryAllowlistState.CouldNotRead => WslPolicyState.CouldNotRead,
            _ => WslPolicyState.NotConfigured
        };
        Rows =
        [
            BuildRow(ManagedPolicyKind.Containers, snapshot.Containers.State, snapshot.Containers.Failure,
                "ManagedPolicyContainersLabel", "EnvironmentManagedContainers", ContainersDetail(snapshot.Containers.State)),
            BuildRow(ManagedPolicyKind.PrivilegedContainers, snapshot.PrivilegedContainers.State, snapshot.PrivilegedContainers.Failure,
                "ManagedPolicyPrivilegedLabel", "EnvironmentManagedPrivileged", "ManagedPolicyPrivilegedNote"),
            BuildRow(ManagedPolicyKind.Registries, registryState, registries.Failure,
                "ManagedPolicyRegistriesLabel", "EnvironmentManagedRegistries", RegistriesDetail(registryState),
                listed.Length)
        ];
        Registries = listed;
        HasRegistries = listed.Length > 0;
        IsVisible = Rows.Any(row => row.State != WslPolicyState.NotConfigured);
    }

    private static string? ContainersDetail(WslPolicyState state) => state switch
    {
        WslPolicyState.Blocked => "ManagedPolicyContainersBlocked",
        WslPolicyState.NotConfigured => "ManagedPolicyContainersNotConfigured",
        _ => null
    };

    private static string? RegistriesDetail(WslPolicyState state) => state switch
    {
        WslPolicyState.NotConfigured => "ManagedPolicyRegistriesNotConfigured",
        _ => null
    };

    private ManagedPolicyRow BuildRow(
        ManagedPolicyKind kind, WslPolicyState state, WslPolicyReadFailure failure, string labelKey, string automationId,
        string? detailKey, int listed = 0)
    {
        var label = strings.GetString(labelKey);
        var stateText = ManagedPolicyText.State(strings, state);
        var detail = state == WslPolicyState.CouldNotRead
            ? string.Join(' ', new[] { strings.GetString("ManagedPolicyCouldNotRead"), ManagedPolicyText.Reason(strings, failure) }
                .Where(sentence => !string.IsNullOrEmpty(sentence)))
            : kind == ManagedPolicyKind.Registries && listed > 0
                ? CountText.Format(listed, "ManagedPolicyRegistriesAllowedOne", "ManagedPolicyRegistriesAllowedMany", strings)
                : detailKey is null ? "" : strings.GetString(detailKey);
        var name = detail.Length == 0
            ? string.Format(CultureInfo.CurrentCulture, strings.GetString("ManagedPolicyRowName"), label, stateText)
            : string.Format(CultureInfo.CurrentCulture, strings.GetString("ManagedPolicyRowNameDetail"), label, stateText, detail);
        return new(kind, state, label, stateText, detail, automationId, name);
    }
}

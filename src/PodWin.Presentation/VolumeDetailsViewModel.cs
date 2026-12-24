using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using PodWin.Core;

namespace PodWin.Presentation;

public sealed partial class VolumeDetailsViewModel(
    IUiStrings strings,
    Func<CancellationToken, Task<VolumeInspect>> readInspect,
    VolumeListItem volume) : ObservableObject
{
    private IReadOnlyDictionary<string, string>? options;
    private IReadOnlyDictionary<string, string>? labels;
    private IReadOnlyDictionary<string, string>? inspectStatus;
    private int loadGeneration;

    public string HeaderName { get; } = volume.Name;

    public string HeaderBadge { get; } = string.Format(
        CultureInfo.CurrentCulture, strings.GetString("VolumeDetailsHeaderBadge"), volume.Driver, volume.Scope);
    public bool CanDelete => volume.CanDelete;
    public string DeleteUnavailableReason => volume.DeleteUnavailableReason;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanReveal))]
    public partial bool HasInspect { get; private set; }

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanReveal))]
    [NotifyPropertyChangedFor(nameof(IsSensitiveNoticeVisible))]
    [NotifyPropertyChangedFor(nameof(RevealLabel))]
    [NotifyPropertyChangedFor(nameof(RevealAccessibleName))]
    public partial bool ValuesRevealed { get; private set; }

    [ObservableProperty]
    public partial string Status { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<PropertyRow> OverviewRows { get; private set; } = [];

    [ObservableProperty]
    public partial string Options { get; private set; } = "";

    [ObservableProperty]
    public partial string Labels { get; private set; } = "";

    [ObservableProperty]
    public partial string InspectStatus { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<PropertyRow> OptionsRows { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<PropertyRow> LabelsRows { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<PropertyRow> InspectStatusRows { get; private set; } = [];

    public bool CanReveal => HasInspect && !ValuesRevealed;
    public bool IsSensitiveNoticeVisible => !ValuesRevealed;
    public string RevealLabel => strings.GetString(ValuesRevealed
        ? "SensitiveValuesRevealedLabel"
        : "VolumeDetailsRevealActionLabel");
    public string RevealAccessibleName => strings.GetString(ValuesRevealed
        ? "VolumeDetailsValuesRevealedAccessibleName"
        : "VolumeDetailsRevealAccessibleName");

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        Discard();
        var currentLoad = loadGeneration;
        IsLoading = true;
        Status = strings.GetString("VolumeDetailsLoading");
        try
        {
            var inspect = await readInspect(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (currentLoad != loadGeneration)
                return;
            if (!string.Equals(inspect.Name, volume.Name, StringComparison.Ordinal))
                throw new FormatException("WSLc returned a different volume inspect target.");

            options = inspect.Options;
            labels = inspect.Labels;
            inspectStatus = inspect.Status;
            OverviewRows =
            [
                new("Name", strings.GetString("VolumeDetailsPropertyName"), Display(inspect.Name)),
                new("Driver", strings.GetString("VolumeDetailsPropertyDriver"), Display(inspect.Driver)),
                new("Scope", strings.GetString("VolumeDetailsPropertyScope"), Display(inspect.Scope)),
                new("Mountpoint", strings.GetString("VolumeDetailsPropertyMountpoint"),
                    Display(inspect.Mountpoint), IsMonospace: true,
                    strings.GetString("VolumeDetailsCopyMountpoint")),
                CreateCreatedRow(inspect.CreatedAt),
            ];
            HasInspect = true;
            ValuesRevealed = false;
            RenderValues();
            Status = strings.GetString("VolumeDetailsReady");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            if (currentLoad != loadGeneration)
                return;
            Discard();
            // WSLc refuses every call once the organization turned off containers, and the reason is plain.
            Status = PolicyRefusal.Message(strings, exception) ?? strings.GetString("VolumeDetailsFailed");
        }
        finally
        {
            if (currentLoad == loadGeneration)
                IsLoading = false;
        }
    }

    public void RevealValues()
    {
        if (!HasInspect || ValuesRevealed)
            return;
        ValuesRevealed = true;
        RenderValues();
        Status = strings.GetString("VolumeDetailsRevealed");
    }

    public void Discard()
    {
        loadGeneration++;
        HasInspect = false;
        IsLoading = false;
        ValuesRevealed = false;
        options = null;
        labels = null;
        inspectStatus = null;
        OverviewRows = [];
        Options = "";
        Labels = "";
        InspectStatus = "";
        OptionsRows = [];
        LabelsRows = [];
        InspectStatusRows = [];
        Status = "";
    }

    public void ReportCopyResult(bool copied)
    {
        // Every press is confirmed, so the same result is new again after it is cleared.
        Status = "";
        Status = strings.GetString(copied
            ? "VolumeDetailsMountpointCopied"
            : "VolumeDetailsClipboardUnavailable");
    }

    private void RenderValues()
    {
        OptionsRows = MapRows(options);
        LabelsRows = MapRows(labels);
        InspectStatusRows = MapRows(inspectStatus);
        Options = FormatRows(OptionsRows);
        Labels = FormatRows(LabelsRows);
        InspectStatus = FormatRows(InspectStatusRows);
    }

    private PropertyRow[] MapRows(IReadOnlyDictionary<string, string>? values)
    {
        if (values is null || values.Count == 0)
            return [new("0", "", strings.GetString("VolumeDetailsNotReported"),
                IsMonospace: true)];
        var redacted = strings.GetString("SensitiveValueRedacted");
        return values
            .OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select((pair, index) => new PropertyRow(
                index.ToString(CultureInfo.InvariantCulture),
                Clean(pair.Key),
                ValuesRevealed ? Clean(pair.Value) : redacted,
                IsMonospace: true))
            .ToArray();
    }

    private static string FormatRows(IReadOnlyList<PropertyRow> rows) =>
        string.Join(Environment.NewLine, rows.Select(row =>
            string.IsNullOrEmpty(row.Label) ? row.Value : $"{row.Label}: {row.Value}"));

    private PropertyRow CreateCreatedRow(string? rawCreated)
    {
        var label = strings.GetString("VolumeDetailsPropertyCreated");
        if (string.IsNullOrWhiteSpace(rawCreated))
            return new("Created", label, strings.GetString("VolumeDetailsNotReported"));

        var iso = Clean(rawCreated);
        var value = DateTimeOffset.TryParse(
            iso,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.RoundtripKind,
            out var created)
            ? created.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)
            : iso;
        return new PropertyRow("Created", label, value) { ValueTooltip = iso };
    }

    private string Display(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? strings.GetString("VolumeDetailsNotReported")
            : Clean(value);

    private static string Clean(string value)
    {
        var characters = value.Select(character =>
            char.IsControl(character) || char.GetUnicodeCategory(character) == UnicodeCategory.Format
                ? ' '
                : character);
        return new string(characters.ToArray());
    }
}

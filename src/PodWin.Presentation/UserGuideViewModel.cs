using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace PodWin.Presentation;

public sealed partial class UserGuideViewModel(
    IUiStrings strings, Func<CancellationToken, Task<string>> readGuide,
    string? initialSectionTitle = null) : ObservableObject
{
    public const string AgentSandboxesSectionTitle = "Agent Sandboxes and opt-in MCP";
    public const string LimitsSectionTitle = "Limits";
    public const string ExternalLinkGlyph = "\uE8A7";
    private UserGuideSection? retainedSelection;

    public static string RowAccessibleName(UserGuideSection item) => item.Title;

    public string ExternalLinkAccessibleName(string label) =>
        string.Format(CultureInfo.CurrentCulture,
            strings.GetString("UserGuideExternalLinkName"), label);

    [ObservableProperty]
    public partial string Content { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSections))]
    public partial IReadOnlyList<UserGuideSection> Sections { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<UserGuideSection> VisibleSections { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedSectionText))]
    public partial UserGuideSection? SelectedSection { get; set; }
    public int SelectedSectionIndex { get; private set; }

    /// <summary>"Topic 3 of 24" for the compact strip, which can't show all topics at once. Empty while no topic is selected.</summary>
    [ObservableProperty]
    public partial string TopicPosition { get; private set; } = "";

    public bool HasSections => Sections.Count > 0;

    public string SelectedSectionText => SelectedSection?.Text ?? "";

    [ObservableProperty]
    public partial bool IsLoadFailed { get; private set; }

    public string Filter
    {
        get;
        set
        {
            var next = value ?? "";
            if (SetProperty(ref field, next))
                ApplyFilter();
        }
    } = "";

    [ObservableProperty]
    public partial string Status { get; private set; } = strings.GetString("UserGuideLoading");

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Content = "";
        ClearSections();
        Filter = "";
        IsLoadFailed = false;
        Status = strings.GetString("UserGuideLoading");
        try
        {
            var content = await readGuide(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(content))
                throw new InvalidDataException("The packaged user guide is empty.");
            var sections = UserGuideDocument.Parse(
                content, strings.GetString("UserGuideDefaultSectionTitle"), strings.GetString("UserGuideWarningLabel"));
            if (sections.Count == 0)
                throw new InvalidDataException("The packaged user guide has no sections.");
            Content = content;
            Sections = sections;
            ApplyFilter(sections[FindInitialSectionIndex(sections)]);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ClearSections();
            IsLoadFailed = true;
            Status = strings.GetString("UserGuideFailed");
        }
    }

    public void ReportExternalLinkFailure(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        Status = string.Format(CultureInfo.CurrentCulture,
            strings.GetString("UserGuideExternalLinkFailed"), uri.AbsoluteUri);
    }

    partial void OnSelectedSectionChanged(UserGuideSection? value)
    {
        if (value is not null)
            retainedSelection = value;
        UpdateSelectedSectionIndex(value);
    }

    private void ApplyFilter(UserGuideSection? preferredSelection = null)
    {
        var term = Filter.Trim();
        var visible = Sections.Where(section =>
                term.Length == 0 ||
                section.Title.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                section.Text.Contains(term, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        VisibleSections = visible;
        if (Sections.Count == 0)
            return;

        var desired = preferredSelection ?? SelectedSection ?? retainedSelection;
        var titleMatch = term.Length > 0
            ? visible.FirstOrDefault(section =>
                section.Title.Contains(term, StringComparison.OrdinalIgnoreCase))
            : null;
        SelectedSection = titleMatch ??
            (desired is not null && visible.Contains(desired)
                ? desired
                : visible.FirstOrDefault());
        UpdateSelectedSectionIndex(SelectedSection);
        Status = visible.Length == 0
            ? string.Format(CultureInfo.CurrentCulture, strings.GetString("UserGuideNoTopicsMatch"), term)
            : strings.GetString("UserGuideReady");
    }

    private void ClearSections()
    {
        retainedSelection = null;
        SelectedSection = null;
        Sections = [];
        SelectedSectionIndex = 0;
        VisibleSections = [];
    }

    private int FindInitialSectionIndex(IReadOnlyList<UserGuideSection> sections)
    {
        if (string.IsNullOrWhiteSpace(initialSectionTitle))
            return 0;
        for (var index = 0; index < sections.Count; index++)
            if (string.Equals(sections[index].Title, initialSectionTitle, StringComparison.Ordinal))
                return index;
        return 0;
    }

    private void UpdateSelectedSectionIndex(UserGuideSection? value)
    {
        var index = IndexOfVisible(value);
        SelectedSectionIndex = Math.Max(index, 0);
        TopicPosition = index < 0
            ? ""
            : string.Format(CultureInfo.CurrentCulture,
                strings.GetString("UserGuideTopicPosition"), index + 1, VisibleSections.Count);
    }

    private int IndexOfVisible(UserGuideSection? value)
    {
        for (var index = 0; value is not null && index < VisibleSections.Count; index++)
            if (ReferenceEquals(VisibleSections[index], value))
                return index;
        return -1;
    }
}

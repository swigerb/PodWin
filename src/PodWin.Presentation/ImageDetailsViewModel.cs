using System.Globalization;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using PodWin.Core;

namespace PodWin.Presentation;

public sealed partial class ImageDetailsViewModel(
    IUiStrings strings,
    Func<CancellationToken, Task<ImageInspect>> readInspect,
    Func<ImageInspect, IReadOnlyList<ContainerSummary>?> findContainers,
    ImageSummary? image = null,
    Func<ContainerSummary, bool>? canUseContainer = null) : ObservableObject
{
    private const int maximumUsedByItems = 100;
    private (string Name, string Value)[] environment = [];
    private int loadGeneration;

    // Images have no runtime state to show, so the pinned header pairs the image reference with its short ID.
    [ObservableProperty]
    public partial string HeaderName { get; private set; } = image is null ? "" : ReferenceOf(image);

    [ObservableProperty]
    public partial string HeaderBadge { get; private set; } = image is null ? "" : BadgeOf(image.Id, strings);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasInspect))]
    public partial ImageInspect? Inspect { get; private set; }

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    public partial bool EnvironmentValuesRevealed { get; private set; }

    [ObservableProperty]
    public partial string Status { get; private set; } = "";

    [ObservableProperty]
    public partial string Overview { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<PropertyRow> OverviewRows { get; private set; } = [];

    [ObservableProperty]
    public partial string Configuration { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<string> EnvironmentVariables { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<string> Layers { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ImageDetailsLayerRow> LayerRows { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<string> UsedBy { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ImageDetailsUsedByItem> UsedByItems { get; private set; } = [];

    [ObservableProperty]
    public partial string UsedByStatus { get; private set; } = "";

    [ObservableProperty]
    public partial string LayerCountText { get; private set; } = "";

    public bool HasInspect => Inspect is not null;

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        Discard();
        var currentLoad = loadGeneration;
        IsLoading = true;
        Status = strings.GetString("ImageDetailsLoading");
        try
        {
            var inspect = await readInspect(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (currentLoad != loadGeneration)
                return;

            var nextEnvironment = (inspect.Config?.Env ?? [])
                .Select(ParseEnvironment)
                .Where(variable => variable.Name.Length > 0)
                .ToArray();
            var layers = inspect.RootFS?.Layers ?? [];
            var containers = findContainers(inspect);

            Inspect = inspect;
            if (HeaderName.Length == 0)
                HeaderName = inspect.RepoTags?.FirstOrDefault() is { Length: > 0 } tag ? tag : ImageIdText.Shorten(inspect.Id);
            if (HeaderBadge.Length == 0)
                HeaderBadge = BadgeOf(inspect.Id, strings);
            environment = nextEnvironment;
            Overview = CreateOverview(inspect);
            OverviewRows = CreateOverviewRows(inspect);
            Configuration = CreateConfiguration(inspect);
            Layers = layers;
            LayerRows = layers.Select((digest, index) => new ImageDetailsLayerRow(index + 1, digest)).ToArray();
            LayerCountText = string.Format(CultureInfo.CurrentCulture,
                strings.GetString("ImageDetailsLayerCount"), layers.Length);
            var usedBy = (containers ?? []).Take(maximumUsedByItems).ToArray();
            UsedBy = usedBy
                .Select(container => string.Format(CultureInfo.CurrentCulture,
                    strings.GetString("ImageDetailsUsedByItemFormat"), container.Name, container.Id))
                .ToArray();
            UsedByItems = usedBy.Select(container => new ImageDetailsUsedByItem(
                container,
                Display(container.Name, strings.GetString("ImageDetailsNotReported")),
                ContainersViewModel.ShortId(container.Id),
                canUseContainer?.Invoke(container) == true)).ToArray();
            UsedByStatus = containers is null
                ? strings.GetString("ImageDetailsUsedByUnknown")
                : containers.Count == 0
                    ? strings.GetString("ImageDetailsUsedByNone")
                    : containers.Count > maximumUsedByItems
                        ? string.Format(CultureInfo.CurrentCulture,
                            strings.GetString("ImageDetailsUsedByMore"), containers.Count)
                        : "";
            EnvironmentValuesRevealed = false;
            RenderEnvironment();
            Status = strings.GetString("ImageDetailsReady");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            if (currentLoad != loadGeneration)
                return;

            Discard();
            Status = strings.GetString("ImageDetailsFailed");
        }
        finally
        {
            if (currentLoad == loadGeneration)
                IsLoading = false;
        }
    }

    public void RevealEnvironmentValues()
    {
        if (Inspect is null)
            return;
        EnvironmentValuesRevealed = true;
        RenderEnvironment();
        Status = strings.GetString("ImageDetailsRevealed");
    }

    public void Discard()
    {
        loadGeneration++;
        Inspect = null;
        IsLoading = false;
        EnvironmentValuesRevealed = false;
        environment = [];
        Overview = "";
        OverviewRows = [];
        Configuration = "";
        EnvironmentVariables = [];
        Layers = [];
        LayerRows = [];
        UsedBy = [];
        UsedByItems = [];
        UsedByStatus = "";
        LayerCountText = "";
        Status = "";
    }

    private static string ReferenceOf(ImageSummary image) =>
        image.IsDangling ? ImageIdText.Shorten(image.Id)
        : image.Tag is "" or "<none>" ? image.Repository
        : $"{image.Repository}:{image.Tag}";

    private static string BadgeOf(string? id, IUiStrings strings) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString("ImageDetailsHeaderId"), ImageIdText.Shorten(id));

    private void RenderEnvironment() =>
        EnvironmentVariables = environment
            .Select(variable => $"{variable.Name}={(EnvironmentValuesRevealed ? variable.Value : "********")}")
            .ToArray();

    private static (string Name, string Value) ParseEnvironment(string value)
    {
        var separator = value.IndexOf('=');
        return separator < 0
            ? (value, "")
            : (value[..separator], value[(separator + 1)..]);
    }

    private string CreateOverview(ImageInspect inspect)
    {
        var missing = strings.GetString("ImageDetailsNotReported");
        return string.Format(CultureInfo.CurrentCulture, strings.GetString("ImageDetailsOverviewFormat"),
            Display(inspect.Id, missing),
            Join(inspect.RepoTags, missing),
            Join(inspect.RepoDigests, missing),
            Display(inspect.Created, missing),
            Display(inspect.Author, missing),
            Display(inspect.Architecture, missing),
            Display(inspect.Os, missing),
            inspect.Size,
            Display(inspect.Parent, missing),
            Display(inspect.Comment, missing));
    }

    private IReadOnlyList<PropertyRow> CreateOverviewRows(ImageInspect inspect)
    {
        var missing = strings.GetString("ImageDetailsNotReported");
        var created = Display(inspect.Created, missing);
        var displayedCreated = FormatCreated(created, missing);
        return
        [
            new("Id", strings.GetString("ImageDetailsOverviewIdLabel"), Display(inspect.Id, missing), true,
                strings.GetString("ImageDetailsCopyImageId")),
            new("Tags", strings.GetString("ImageDetailsOverviewTagsLabel"), Join(inspect.RepoTags, missing)),
            new("Digests", strings.GetString("ImageDetailsOverviewDigestsLabel"), Join(inspect.RepoDigests, missing), true),
            new("Created", strings.GetString("ImageDetailsOverviewCreatedLabel"), displayedCreated)
                { ValueTooltip = created == missing ? null : created },
            new("Author", strings.GetString("ImageDetailsOverviewAuthorLabel"), Display(inspect.Author, missing)),
            new("Architecture", strings.GetString("ImageDetailsOverviewArchitectureLabel"),
                Display(inspect.Architecture, missing)),
            new("OperatingSystem", strings.GetString("ImageDetailsOverviewOperatingSystemLabel"),
                Display(inspect.Os, missing)),
            new("Size", strings.GetString("ImageDetailsOverviewSizeLabel"), FormatSize(inspect.Size, missing)),
            new("Parent", strings.GetString("ImageDetailsOverviewParentLabel"), Display(inspect.Parent, missing), true),
            new("Comment", strings.GetString("ImageDetailsOverviewCommentLabel"), Display(inspect.Comment, missing))
        ];
    }

    public bool CanViewContainer(ImageDetailsUsedByItem item) =>
        UsedByItems.Any(candidate => ReferenceEquals(candidate, item)) &&
        canUseContainer?.Invoke(item.Container) == true;

    public void ReportCopy(bool copied) =>
        Status = strings.GetString(copied
            ? "ImageDetailsCopyIdCopied"
            : "ImageDetailsCopyIdFailed");

    private string CreateConfiguration(ImageInspect inspect)
    {
        var config = inspect.Config;
        var missing = strings.GetString("ImageDetailsNotReported");
        return string.Format(CultureInfo.CurrentCulture, strings.GetString("ImageDetailsConfigurationFormat"),
            Join(config?.Cmd, missing),
            Join(config?.Entrypoint, missing),
            Display(config?.WorkingDir, missing),
            Display(config?.User, missing),
            Display(config?.StopSignal, missing),
            FormatJsonDictionary(config?.ExposedPorts, missing),
            FormatJsonDictionary(config?.Volumes, missing),
            FormatDictionary(config?.Labels, missing),
            FormatDictionary(inspect.Metadata, missing));
    }

    private static string Display(string? value, string missing) =>
        string.IsNullOrWhiteSpace(value) ? missing : value;

    private static string Join(IEnumerable<string>? values, string missing)
    {
        var joined = values is null ? "" : string.Join(", ", values);
        return string.IsNullOrWhiteSpace(joined) ? missing : joined;
    }

    private static string FormatCreated(string value, string missing) =>
        value == missing ? missing :
        DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var created)
            ? created.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)
            : value;

    private string FormatSize(long bytes, string missing) => bytes < 0
        ? missing
        : string.Format(CultureInfo.CurrentCulture, strings.GetString("ImageDetailsSizeFormat"),
            BinarySizeFormatter.Format(bytes, CultureInfo.CurrentCulture), bytes);

    private static string FormatDictionary<T>(IReadOnlyDictionary<string, T>? values, string missing)
    {
        var formatted = values is null
            ? ""
            : string.Join(Environment.NewLine, values.Select(value => $"{value.Key}: {value.Value}"));
        return string.IsNullOrWhiteSpace(formatted) ? missing : formatted;
    }

    private static string FormatJsonDictionary(
        IReadOnlyDictionary<string, JsonElement>? values, string missing)
    {
        var formatted = values is null
            ? ""
            : string.Join(Environment.NewLine, values.Select(value => $"{value.Key}: {value.Value}"));
        return string.IsNullOrWhiteSpace(formatted) ? missing : formatted;
    }
}

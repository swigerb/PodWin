using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using PodWin.Core;

namespace PodWin.Presentation;

public enum CommandPaletteResultKind
{
    Navigation,
    Action,
    Container,
    Image
}

public enum CommandPaletteAction
{
    OpenSessionControls,
    OpenUserGuide,
    RefreshInventory
}

public interface ICommandPaletteInventoryRefresh
{
    bool CanExecute { get; }

    Task ExecuteAsync();
}

public static class NavigationGlyphs
{
    public static string For(NavigationDestination destination) => destination switch
    {
        NavigationDestination.Containers => "\uE7B8",
        NavigationDestination.Images => "\uE81E",
        NavigationDestination.Volumes => "\uEDA2",
        NavigationDestination.Networks => "\uE968",
        NavigationDestination.Compose => "\uE8A5",
        NavigationDestination.Environment => "\uE770",
        NavigationDestination.Settings => "\uE713",
        NavigationDestination.AgentSandboxes => "\uEA18",
        _ => throw new ArgumentOutOfRangeException(nameof(destination))
    };
}

public static class ActionGlyphs
{
    public static string For(CommandPaletteAction action) => action switch
    {
        CommandPaletteAction.OpenSessionControls => "\uE703",
        CommandPaletteAction.OpenUserGuide => "\uE897",
        CommandPaletteAction.RefreshInventory => "\uE72C",
        _ => throw new ArgumentOutOfRangeException(nameof(action))
    };
}

public sealed record CommandPaletteResult(
    CommandPaletteResultKind Kind,
    string Title,
    string Detail,
    string SearchText,
    NavigationDestination? Destination = null,
    CommandPaletteAction? Action = null,
    ContainerSummary? Container = null,
    ImageListItem? Image = null,
    bool IsLastKnown = false)
{
    public string Shortcut { get; init; } = "";

    public string ShortcutAccessibleText { get; init; } = "";

    public string Glyph { get; init; } = "";

    public bool HasDetail => !string.IsNullOrEmpty(Detail);

    public bool HasShortcut => !string.IsNullOrEmpty(Shortcut);

    public string AccessibleName => string.Join(". ",
        new[] { Title, Detail, ShortcutAccessibleText }.Where(part => !string.IsNullOrEmpty(part)));
}

public sealed record CommandPaletteResultGroup(
    CommandPaletteResultKind Kind,
    string Name,
    IReadOnlyList<CommandPaletteResult> Items)
{
    // ListView group headers derive their UI Automation name from the group object's text.
    public override string ToString() => Name;
}

public sealed partial class CommandPaletteViewModel : ObservableObject
{
    private readonly IUiStrings strings;
    private readonly CommandPaletteResult[] navigationResults;
    private readonly CommandPaletteResult[] actionResults;

    public CommandPaletteViewModel(IUiStrings strings)
        : this(strings, PodWinChannelCapabilities.Direct) { }

    public CommandPaletteViewModel(IUiStrings strings, PodWinChannelCapabilities channelCapabilities)
    {
        this.strings = strings;
        navigationResults = NavigationDestinations()
            .Where(item => channelCapabilities.IsNavigationAvailable(item.Destination))
            .Select(item =>
        {
            var title = strings.GetString($"CommandPalette{item.Destination}");
            var shortcut = item.Number == NavigationShortcutMap.CommaKeyCode
                ? strings.GetString("CommandPaletteShortcutComma")
                : string.Format(
                    CultureInfo.CurrentCulture, strings.GetString("CommandPaletteShortcut"), item.Number);
            return new CommandPaletteResult(
                CommandPaletteResultKind.Navigation,
                title,
                "",
                $"{title} {item.Destination}",
                Destination: item.Destination)
            {
                Shortcut = shortcut,
                ShortcutAccessibleText = string.Format(
                    CultureInfo.CurrentCulture, strings.GetString("CommandPaletteShortcutName"), shortcut),
                Glyph = NavigationGlyphs.For(item.Destination)
            };
        }).ToArray();
        actionResults =
        [
            ActionResult(CommandPaletteAction.OpenSessionControls, "CommandPaletteActionOpenSessionControls"),
            ActionResult(CommandPaletteAction.OpenUserGuide, "CommandPaletteActionOpenUserGuide")
        ];
        Search("", ContainerInventoryState.Unknown, null, null);
    }

    [ObservableProperty]
    public partial string InventoryNotice { get; private set; } = "";

    [ObservableProperty]
    public partial string EmptyState { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<CommandPaletteResult> Results { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<CommandPaletteResultGroup> ResultGroups { get; private set; } = [];

    [ObservableProperty]
    public partial string ResultSummary { get; private set; } = "";

    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanOpen))]
    public partial CommandPaletteResult? SelectedResult { get; set; }

    public bool CanOpen => SelectedResult is not null;

    public void MoveSelection(int delta)
    {
        if (Results.Count == 0 || delta == 0)
            return;
        var index = SelectedResult is null ? -1 : IndexOf(SelectedResult);
        var next = index < 0
            ? delta > 0 ? 0 : Results.Count - 1
            : Math.Clamp(index + delta, 0, Results.Count - 1);
        SelectedResult = Results[next];
    }

    private int IndexOf(CommandPaletteResult result)
    {
        for (var i = 0; i < Results.Count; i++)
            if (Results[i].Equals(result))
                return i;
        return -1;
    }

    public void Search(
        string? query,
        ContainerInventoryState inventoryState,
        IReadOnlyList<ContainerSummary>? containers,
        IReadOnlyList<ImageListItem>? images,
        ICommandPaletteInventoryRefresh? inventoryRefresh = null)
    {
        var previousSelection = SelectedResult;
        var term = query?.Trim() ?? "";
        var matches = navigationResults.Where(result => Matches(result.SearchText, term))
            .Concat(actionResults.Where(result => Matches(result.SearchText, term)));
        if (inventoryRefresh?.CanExecute == true)
        {
            var refresh = ActionResult(
                CommandPaletteAction.RefreshInventory,
                "CommandPaletteActionRefreshInventory");
            if (Matches(refresh.SearchText, term))
                matches = matches.Concat([refresh]);
        }

        if (term.Length > 0 && inventoryState is ContainerInventoryState.Ready or
            ContainerInventoryState.Stale or ContainerInventoryState.Loading)
        {
            var lastKnown = inventoryState is ContainerInventoryState.Stale or ContainerInventoryState.Loading;
            var containerResults = (containers ?? []).Where(row =>
                    Matches($"{row.Name} {row.Image} {row.Id} {row.State} {row.Status}", term))
                .Select(row => ContainerResult(row, lastKnown));
            var imageResults = (images ?? []).Where(row =>
                    Matches($"{row.Repository}:{row.Tag} {row.Repository} {row.Tag} {row.Id} {row.Size}", term))
                .Select(row => ImageResult(row, lastKnown));
            matches = matches.Concat(containerResults).Concat(imageResults);
        }

        Results = matches.ToArray();
        SelectedResult = previousSelection is not null && Results.Contains(previousSelection)
            ? previousSelection
            : Results.Count > 0 ? Results[0] : null;
        ResultGroups = Results.GroupBy(result => result.Kind)
            .Select(group => new CommandPaletteResultGroup(group.Key, GroupName(group.Key), group.ToArray()))
            .ToArray();
        ResultSummary = CountText.Format(
            Results.Count, "CommandPaletteResultCountOne", "CommandPaletteResultCountMany", strings);
        EmptyState = Results.Count == 0
            ? string.Format(CultureInfo.CurrentCulture, strings.GetString("CommandPaletteNoResults"), term)
            : "";
        InventoryNotice = InventoryMessage(inventoryState, containers, images);
    }

    public bool TryActivateSelected(out CommandPaletteResult? result)
    {
        result = SelectedResult is { } selected && Results.Contains(selected) ? selected : null;
        return result is not null;
    }

    public static async Task<bool> TryExecuteInventoryRefreshAsync(
        ICommandPaletteInventoryRefresh? inventoryRefresh)
    {
        if (inventoryRefresh?.CanExecute != true)
            return false;

        await inventoryRefresh.ExecuteAsync();
        return true;
    }

    private CommandPaletteResult ContainerResult(ContainerSummary row, bool lastKnown)
    {
        var name = ContainersViewModel.Display(row.Name, strings);
        var state = ContainersViewModel.Display(row.State, strings);
        var image = ContainersViewModel.Display(row.Image, strings);
        var title = string.Format(CultureInfo.CurrentCulture,
            strings.GetString("CommandPaletteContainerTitle"), name);
        var detail = string.Format(CultureInfo.CurrentCulture,
            strings.GetString("CommandPaletteContainerDetails"), state, image, row.Id);
        if (lastKnown)
            detail = string.Format(CultureInfo.CurrentCulture,
                strings.GetString("CommandPaletteLastKnown"), detail);
        return new CommandPaletteResult(CommandPaletteResultKind.Container, title, detail,
            $"{row.Name} {row.Image} {row.Id} {row.State} {row.Status}", Container: row, IsLastKnown: lastKnown)
        {
            Glyph = NavigationGlyphs.For(NavigationDestination.Containers)
        };
    }

    private CommandPaletteResult ImageResult(ImageListItem row, bool lastKnown)
    {
        var title = string.Format(CultureInfo.CurrentCulture,
            strings.GetString("CommandPaletteImageTitle"), $"{row.Repository}:{row.Tag}");
        var detail = string.Format(CultureInfo.CurrentCulture,
            strings.GetString("CommandPaletteImageDetails"), row.Id, row.Size);
        if (lastKnown)
            detail = string.Format(CultureInfo.CurrentCulture,
                strings.GetString("CommandPaletteLastKnown"), detail);
        return new CommandPaletteResult(CommandPaletteResultKind.Image, title, detail,
            $"{row.Repository}:{row.Tag} {row.Repository} {row.Tag} {row.Id} {row.Size}",
            Image: row, IsLastKnown: lastKnown)
        {
            Glyph = NavigationGlyphs.For(NavigationDestination.Images)
        };
    }

    private string InventoryMessage(
        ContainerInventoryState state,
        IReadOnlyList<ContainerSummary>? containers,
        IReadOnlyList<ImageListItem>? images) => state switch
    {
        ContainerInventoryState.Loading => strings.GetString("CommandPaletteInventoryLoading"),
        ContainerInventoryState.Failed => strings.GetString("CommandPaletteInventoryFailed"),
        ContainerInventoryState.Stale => strings.GetString("CommandPaletteInventoryStale"),
        ContainerInventoryState.Ready => string.Format(CultureInfo.CurrentCulture,
            strings.GetString("CommandPaletteInventoryReady"),
            CountText.Format(containers?.Count ?? 0,
                "CommandPaletteContainerCountOne", "CommandPaletteContainerCountMany", strings),
            CountText.Format(images?.Count ?? 0,
                "CommandPaletteImageCountOne", "CommandPaletteImageCountMany", strings)),
        ContainerInventoryState.Unknown => strings.GetString("CommandPaletteInventoryUnknown"),
        _ => strings.GetString("CommandPaletteInventoryUnknown")
    };

    private string GroupName(CommandPaletteResultKind kind) => strings.GetString(kind switch
    {
        CommandPaletteResultKind.Navigation => "CommandPaletteGroupPages",
        CommandPaletteResultKind.Action => "CommandPaletteGroupActions",
        CommandPaletteResultKind.Container => "CommandPaletteGroupContainers",
        _ => "CommandPaletteGroupImages"
    });

    private static bool Matches(string text, string term) =>
        term.Length == 0 || text.Contains(term, StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<(NavigationDestination Destination, int Number)> NavigationDestinations()
    {
        for (var number = 1; number <= 6; number++)
        {
            NavigationShortcutMap.TryGetDestination(number, out var destination);
            yield return (destination, number);
        }
        yield return (NavigationDestination.Settings, NavigationShortcutMap.CommaKeyCode);
    }

    private CommandPaletteResult ActionResult(CommandPaletteAction action, string resourceKey)
    {
        var title = strings.GetString(resourceKey);
        return new CommandPaletteResult(
            CommandPaletteResultKind.Action,
            title,
            "",
            title,
            Action: action)
        {
            Glyph = ActionGlyphs.For(action)
        };
    }
}

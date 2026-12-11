using System.ComponentModel;
using System.Text.Json.Nodes;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// NetworksPage one-way x:Binds these view-model values. A bound value only changes when PropertyChanged names it,
// so each transition must notify every value it changes or the page shows a stale empty state.
public sealed class NetworksEmptyStateVisibilityBindingTests
{
    private const string notReadTitle = "Networks not read yet";
    private const string notReadSubtitle = "Select Read networks to review and confirm a read.";
    private const string noMatchesTitle = "No matching networks";
    private const string noMatchesSubtitle = "Change or clear the network filter.";
    private const string failedTitle = "Network inventory unavailable";
    private const string failedSubtitle = "The read failed; this is not an empty result.";
    private const string readyTitle = "No networks found";
    private const string readySubtitle = "The confirmed read returned no networks.";

    private static readonly RuntimeCapabilityContext context = new(
        "3.0.4", null, null, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);
    private static readonly RuntimeSession target = new(51, "owned synthetic");

    [Fact]
    public async Task BoundEmptyStateFollowsReadFilterFailureAndEmptyResultWithoutRebinding()
    {
        var source = new Reader();
        var model = new NetworksViewModel(LocalizationTests.English, source, () => true);
        var page = new OneWayBinding(model);

        model.UpdateAvailability();
        page.AssertEmptyState(notReadTitle, notReadSubtitle);

        source.Rows = ThreeNetworks();
        await model.RefreshAsync(context, new Consent(), default);
        Assert.StartsWith("Snapshot · 3 of 3 networks · ", model.Status, StringComparison.Ordinal);
        Assert.Equal("bridge, host, none", string.Join(", ", model.Items.Select(row => row.Name)));
        page.AssertList();

        model.SearchText = "zz-no-match";
        page.AssertEmptyState(noMatchesTitle, noMatchesSubtitle);

        model.SearchText = "";
        page.AssertList();

        source.Failure = new IOException("synthetic read failure");
        await model.RefreshAsync(context, new Consent(), default);
        page.AssertEmptyState(failedTitle, failedSubtitle);

        source.Failure = null;
        await model.RefreshAsync(context, new Consent(), default);
        page.AssertList();

        source.Rows = [];
        await model.RefreshAsync(context, new Consent(), default);
        Assert.StartsWith("Snapshot · 0 of 0 networks · ", model.Status, StringComparison.Ordinal);
        page.AssertEmptyState(readyTitle, readySubtitle);
    }

    [Theory]
    [InlineData(true, failedTitle, failedSubtitle)]
    [InlineData(false, readyTitle, readySubtitle)]
    public async Task RowsClearedAfterThePageBoundOverThemShowTheEmptyState(
        bool readFails, string title, string subtitle)
    {
        var source = new Reader { Rows = ThreeNetworks() };
        var model = new NetworksViewModel(LocalizationTests.English, source, () => true);
        model.UpdateAvailability();
        await model.RefreshAsync(context, new Consent(), default);
        // NetworksPage binds the shell-owned view model in OnNavigatedTo, so it can bind while rows are shown.
        var page = new OneWayBinding(model);
        page.AssertList();

        if (readFails)
            source.Failure = new IOException("synthetic read failure");
        else
            source.Rows = [];
        await model.RefreshAsync(context, new Consent(), default);

        page.AssertEmptyState(title, subtitle);
    }

    private static NetworkInspect[] ThreeNetworks() => [Network("bridge"), Network("host"), Network("none")];

    private static NetworkInspect Network(string name)
    {
        var root = JsonNode.Parse(File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "Fixtures", "network-inspect.json")))!;
        var network = root.AsArray()[0]!;
        network["Id"] = $"synthetic-{name}-id";
        network["Name"] = name;
        network["Driver"] = name;
        network["Containers"] = new JsonObject();
        return WslcJson.ParseNetworkInspect($"[{network.ToJsonString()}]");
    }

    /// <summary>
    /// Caches the bound values when the page binds and refreshes one only when PropertyChanged names it,
    /// or names no property, the way a one-way x:Bind does.
    /// </summary>
    private sealed class OneWayBinding
    {
        private readonly NetworksViewModel model;

        public OneWayBinding(NetworksViewModel model)
        {
            this.model = model;
            IsEmptyStateVisible = model.IsEmptyStateVisible;
            IsListVisible = model.IsListVisible;
            Title = model.EmptyStateTitle;
            Subtitle = model.EmptyStateSubtitle;
            model.PropertyChanged += OnPropertyChanged;
        }

        public bool IsEmptyStateVisible { get; private set; }
        public bool IsListVisible { get; private set; }
        public string Title { get; private set; }
        public string Subtitle { get; private set; }

        public void AssertEmptyState(string title, string subtitle)
        {
            AssertMatchesViewModel();
            Assert.True(IsEmptyStateVisible);
            Assert.False(IsListVisible);
            Assert.Equal(title, Title);
            Assert.Equal(subtitle, Subtitle);
        }

        public void AssertList()
        {
            AssertMatchesViewModel();
            Assert.True(IsListVisible);
            Assert.False(IsEmptyStateVisible);
        }

        private void AssertMatchesViewModel()
        {
            Assert.True(IsEmptyStateVisible == model.IsEmptyStateVisible,
                $"Stale IsEmptyStateVisible binding: bound {IsEmptyStateVisible}, view model {model.IsEmptyStateVisible}.");
            Assert.True(IsListVisible == model.IsListVisible,
                $"Stale IsListVisible binding: bound {IsListVisible}, view model {model.IsListVisible}.");
            Assert.True(Title == model.EmptyStateTitle,
                $"Stale EmptyStateTitle binding: bound '{Title}', view model '{model.EmptyStateTitle}'.");
            Assert.True(Subtitle == model.EmptyStateSubtitle,
                $"Stale EmptyStateSubtitle binding: bound '{Subtitle}', view model '{model.EmptyStateSubtitle}'.");
        }

        private void OnPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            var all = string.IsNullOrEmpty(e.PropertyName);
            if (all || e.PropertyName == nameof(NetworksViewModel.IsEmptyStateVisible))
                IsEmptyStateVisible = model.IsEmptyStateVisible;
            if (all || e.PropertyName == nameof(NetworksViewModel.IsListVisible))
                IsListVisible = model.IsListVisible;
            if (all || e.PropertyName == nameof(NetworksViewModel.EmptyStateTitle))
                Title = model.EmptyStateTitle;
            if (all || e.PropertyName == nameof(NetworksViewModel.EmptyStateSubtitle))
                Subtitle = model.EmptyStateSubtitle;
        }
    }

    private sealed class Reader : INetworkReader
    {
        public RuntimeSession? Target { get; set; } = target;
        public NetworkInspect[] Rows { get; set; } = [];
        public Exception? Failure { get; set; }

        public Task<IReadOnlyList<NetworkInspect>> ReadAsync(
            RuntimeSession confirmedTarget, RuntimeCapabilityContext capability, CancellationToken cancellationToken)
        {
            Assert.Equal(target, confirmedTarget);
            if (Failure is not null)
                throw Failure;
            return Task.FromResult<IReadOnlyList<NetworkInspect>>(Rows);
        }
    }

    private sealed class Consent : INetworkReadConsent
    {
        public Task<bool> ConfirmAsync(RuntimeSession exactTarget, CancellationToken cancellationToken) =>
            Task.FromResult(true);
    }
}

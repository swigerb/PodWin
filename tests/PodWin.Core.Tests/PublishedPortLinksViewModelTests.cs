using System.Text.Json.Nodes;
using System.Xml.Linq;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class PublishedPortLinksViewModelTests
{
    private static string Fixture =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "container-inspect.json"));

    [Fact]
    public void PortTemplateDoesNotDisplayABareColon()
    {
        var xaml = File.ReadAllText(Path.Combine(SourceTree.Root(),
            "src", "PodWin.App", "ContainerDetailsDialog.xaml"));

        Assert.DoesNotContain("Text=\" : \"", xaml);
        Assert.DoesNotContain("Text=\":\"", xaml);
    }

    [Fact]
    public void PortTemplateUsesPresentationTextHelpers()
    {
        XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        var markup = XDocument.Load(Path.Combine(SourceTree.Root(),
            "src", "PodWin.App", "ContainerDetailsDialog.xaml"));
        var list = Assert.Single(markup.Descendants(presentation + "ListView"),
            element => (string?)element.Attribute("AutomationProperties.AutomationId")
                == "PublishedPortCandidates");
        var itemTemplate = Assert.Single(list.Elements(presentation + "ListView.ItemTemplate"));
        var template = Assert.Single(itemTemplate.Elements(presentation + "DataTemplate"));
        var primary = Assert.Single(template.Descendants(presentation + "TextBlock"),
            element => (string?)element.Attribute(xaml + "Name") == "PublishedPortPrimaryText");
        var host = Assert.Single(template.Descendants(presentation + "TextBlock"),
            element => (string?)element.Attribute(xaml + "Name") == "PublishedPortHostText");
        var presentationSource = File.ReadAllText(Path.Combine(SourceTree.Root(),
            "src", "PodWin.Presentation", "PublishedPortLinksViewModel.cs"));
        var dialog = File.ReadAllText(Path.Combine(SourceTree.Root(),
            "src", "PodWin.App", "ContainerDetailsDialog.xaml.cs"));

        Assert.Null(primary.Attribute("Text"));
        Assert.Null(host.Attribute("Text"));
        Assert.Empty(primary.Nodes());
        Assert.Empty(host.Nodes());
        Assert.Equal("Collapsed", (string?)host.Attribute("Visibility"));
        Assert.Contains("RowPrimaryText", presentationSource);
        Assert.Contains("RowHostText", presentationSource);
        Assert.Contains("var item = !args.InRecycleQueue ? args.Item as PublishedPortLink : null;", dialog);
        Assert.Contains("PublishedPortLinksViewModel.RowPrimaryText(item, strings)", dialog);
        Assert.Contains("PublishedPortLinksViewModel.RowHostText(item, strings)", dialog);
        Assert.Contains(
            "host.Visibility = string.IsNullOrEmpty(hostText) ? Visibility.Collapsed : Visibility.Visible;",
            dialog);
    }

    [Theory]
    [InlineData("PublishedPortLaunching")]
    [InlineData("PublishedPortLaunchRequested")]
    [InlineData("PublishedPortLaunchRejected")]
    [InlineData("PublishedPortLaunchFailed")]
    [InlineData("PublishedPortNoMappings")]
    [InlineData("PublishedPortChooseScheme")]
    [InlineData("PublishedPortUnsupportedScheme")]
    [InlineData("PublishedPortUnsupportedProtocol")]
    [InlineData("PublishedPortUnbound")]
    [InlineData("PublishedPortInvalidPort")]
    [InlineData("PublishedPortInvalidAddress")]
    [InlineData("PublishedPortRuntimeNotRunning")]
    [InlineData("PublishedPortRuntimeStateUnknown")]
    [InlineData("PublishedPortRowAccessibleNameSingleHostPart")]
    [InlineData("PublishedPortHostBinding")]
    public void PublishedPortResourcesExistInEnglish(string key)
    {
        Assert.False(string.IsNullOrWhiteSpace(LocalizationTests.English.GetString(key)));
    }

    [Theory]
    [InlineData("80", "127.0.0.1", 8080, PortLinkDisabledReason.SchemeRequired,
        "80", "127.0.0.1:8080", "80, 127.0.0.1:8080")]
    [InlineData("8080", "::1", 49153, PortLinkDisabledReason.SchemeRequired,
        "8080", "[::1]:49153", "8080, [::1]:49153")]
    [InlineData("80", "127.0.0.1", null, PortLinkDisabledReason.InvalidPort,
        "80", "127.0.0.1", "80, 127.0.0.1")]
    [InlineData("80", null, 8080, PortLinkDisabledReason.InvalidAddress,
        "80", "8080", "80, 8080")]
    [InlineData("5432", null, null, PortLinkDisabledReason.Unbound,
        "5432", "This container port has no reported host binding.",
        "5432, This container port has no reported host binding.")]
    [InlineData("", null, null, PortLinkDisabledReason.InvalidPort,
        "The reported port mapping is invalid. Ports must be between 1 and 65535.",
        "", "The reported port mapping is invalid. Ports must be between 1 and 65535.")]
    [InlineData(" ", null, null, PortLinkDisabledReason.InvalidPort,
        "The reported port mapping is invalid. Ports must be between 1 and 65535.",
        "", "The reported port mapping is invalid. Ports must be between 1 and 65535.")]
    [InlineData("53", null, null, PortLinkDisabledReason.UnsupportedProtocol,
        "53", "", "53")]
    public void RowAccessibleNameMatchesVisiblePortFields(
        string containerPort,
        string? hostAddress,
        int? hostPort,
        PortLinkDisabledReason disabledReason,
        string expectedPrimary,
        string expectedHost,
        string expectedName)
    {
        var item = new PublishedPortLink(
            containerPort, "tcp", hostAddress, hostPort, null, disabledReason);

        var primary = PublishedPortLinksViewModel.RowPrimaryText(item, LocalizationTests.English);
        var host = PublishedPortLinksViewModel.RowHostText(item, LocalizationTests.English);
        var name = PublishedPortLinksViewModel.RowAccessibleName(item, LocalizationTests.English);

        Assert.Equal(expectedPrimary, primary);
        Assert.Equal(expectedHost, host);
        Assert.Equal(expectedName, name);
        Assert.Equal(expectedHost.Length == 0 ? expectedPrimary : $"{expectedPrimary}, {expectedHost}", name);
        Assert.False(string.IsNullOrWhiteSpace(name));
        Assert.False(primary.EndsWith(':'));
        Assert.False(host.EndsWith(':'));
        Assert.False(name.EndsWith(':'));
        Assert.DoesNotContain(nameof(PublishedPortLink), name, StringComparison.Ordinal);
        Assert.DoesNotContain("PodWin.Core", name, StringComparison.Ordinal);
    }

    [Fact]
    public void RowHostTextBracketsAddressOnlyIpv6Binding()
    {
        var item = new PublishedPortLink(
            "8080", "tcp", "::1", null, null, PortLinkDisabledReason.InvalidPort);

        Assert.Equal("[::1]", PublishedPortLinksViewModel.RowHostText(item, LocalizationTests.English));
        Assert.Equal("8080, [::1]",
            PublishedPortLinksViewModel.RowAccessibleName(item, LocalizationTests.English));
    }

    [Fact]
    public void EmptyMappingInventoryShowsDisabledState()
    {
        var launcher = new FakeLauncher();
        var viewModel = CreateViewModel(launcher);
        viewModel.Load(ParseInspect(container => container["Ports"] = new JsonObject()));

        Assert.Empty(viewModel.Candidates);
        Assert.Null(viewModel.SelectedScheme);
        Assert.Equal(-1, viewModel.SelectedSchemeIndex);
        Assert.False(viewModel.CanOpenInBrowser);
        Assert.Equal(LocalizationTests.English.GetString("PublishedPortNoMappings"), viewModel.Status);
        Assert.Equal(0, launcher.CallCount);
    }

    [Fact]
    public void PublishedPortsDefaultToHttpAndCanBeOpenedExplicitly()
    {
        var viewModel = CreateViewModel(new FakeLauncher());
        viewModel.Load(ParseInspect(_ => { }));

        Assert.Equal(PortLinkScheme.Http, viewModel.SelectedScheme);
        Assert.Equal(0, viewModel.SelectedSchemeIndex);
        Assert.True(viewModel.CanOpenInBrowser);
        Assert.Equal("http://127.0.0.1:8080", viewModel.SelectedUrl);
        Assert.Empty(viewModel.SelectedMessage);
    }

    [Fact]
    public void UnboundSelectionLeavesStatusEmptyAndExplainsTheSelectionOnce()
    {
        var viewModel = CreateViewModel(new FakeLauncher());
        viewModel.Load(ParseInspect(container =>
        {
            container["Ports"] = new JsonObject
            {
                ["5432/tcp"] = new JsonArray()
            };
        }));

        Assert.Equal(PortLinkDisabledReason.Unbound, viewModel.SelectedCandidate!.DisabledReason);
        Assert.Equal(LocalizationTests.English.GetString("PublishedPortUnbound"), viewModel.SelectedMessage);
        Assert.Empty(viewModel.Status);
        Assert.False(viewModel.HasStatus);
        Assert.False(viewModel.HasSelectedUrl);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void SchemePickerEligibilityTracksWhetherACandidateCanUseAScheme(
        bool firstBound,
        bool secondBound)
    {
        var viewModel = CreateViewModel(new FakeLauncher());
        viewModel.Load(ParseInspect(container =>
        {
            container["Ports"] = new JsonObject
            {
                ["5432/tcp"] = Binding(firstBound, 5432),
                ["8080/tcp"] = Binding(secondBound, 8080)
            };
        }));

        Assert.Equal(firstBound || secondBound, viewModel.CanChooseScheme);
    }

    [Theory]
    [InlineData(-1, null)]
    [InlineData(0, PortLinkScheme.Http)]
    [InlineData(1, PortLinkScheme.Https)]
    public void SchemePickerIndexMapsToExplicitScheme(int index, PortLinkScheme? expected)
    {
        var viewModel = CreateViewModel(new FakeLauncher());

        viewModel.SelectedSchemeIndex = index;

        Assert.Equal(expected, viewModel.SelectedScheme);
        Assert.Equal(index, viewModel.SelectedSchemeIndex);
    }

    [Theory]
    [InlineData(PortLinkLaunchResult.Opened, "PublishedPortLaunchRequested")]
    [InlineData(PortLinkLaunchResult.Rejected, "PublishedPortLaunchRejected")]
    [InlineData(PortLinkLaunchResult.Failed, "PublishedPortLaunchFailed")]
    public async Task LauncherOutcomeIsVisibleWithoutClaimingReachability(
        PortLinkLaunchResult result,
        string expectedStatus)
    {
        var launcher = new FakeLauncher { Result = result };
        var viewModel = CreateViewModel(launcher);
        viewModel.Load(ParseInspect(_ => { }));
        viewModel.SelectedScheme = PortLinkScheme.Https;

        await viewModel.OpenInBrowserAsync(CancellationToken.None);

        Assert.Equal(1, launcher.CallCount);
        Assert.Equal("https://127.0.0.1:8080", launcher.LastUri!.OriginalString);
        Assert.Equal(LocalizationTests.English.GetString(expectedStatus), viewModel.Status);
        Assert.DoesNotContain("reachable", viewModel.Status, StringComparison.OrdinalIgnoreCase);
        Assert.False(viewModel.IsLaunching);
    }

    [Fact]
    public async Task ExpectedLauncherExceptionBecomesVisibleFailureWithoutExceptionDetails()
    {
        var launcher = new FakeLauncher { Exception = new IOException("private launcher detail") };
        var viewModel = CreateViewModel(launcher);
        viewModel.Load(ParseInspect(_ => { }));
        viewModel.SelectedScheme = PortLinkScheme.Http;

        await viewModel.OpenInBrowserAsync(CancellationToken.None);

        Assert.Equal(LocalizationTests.English.GetString("PublishedPortLaunchFailed"), viewModel.Status);
        Assert.DoesNotContain("private launcher detail", viewModel.Status);
    }

    [Fact]
    public async Task MissingLaunchingResourceResetsBusyStateAndNeverCallsLauncher()
    {
        var launcher = new FakeLauncher();
        var strings = new ResourceStrings(key => key == "PublishedPortLaunching"
            ? "" : LocalizationTests.English.GetString(key));
        var viewModel = new PublishedPortLinksViewModel(strings, launcher);
        viewModel.Load(ParseInspect(_ => { }));
        viewModel.SelectedScheme = PortLinkScheme.Http;

        await viewModel.OpenInBrowserAsync(CancellationToken.None);

        Assert.False(viewModel.IsLaunching);
        Assert.True(viewModel.CanOpenInBrowser);
        Assert.Equal(LocalizationTests.English.GetString("PublishedPortLaunchFailed"), viewModel.Status);
        Assert.Equal(0, launcher.CallCount);
    }

    [Fact]
    public async Task DisabledCandidatesNeverReachLauncher()
    {
        var launcher = new FakeLauncher();
        var viewModel = CreateViewModel(launcher);
        viewModel.Load(ParseInspect(node =>
        {
            node["State"]!["Running"] = false;
            node["State"]!["Status"] = "exited";
        }));
        viewModel.SelectedScheme = PortLinkScheme.Http;

        Assert.False(viewModel.CanOpenInBrowser);
        Assert.Equal(LocalizationTests.English.GetString("PublishedPortRuntimeNotRunning"), viewModel.SelectedMessage);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            viewModel.OpenInBrowserAsync(CancellationToken.None));
        Assert.Equal(0, launcher.CallCount);
    }

    [Fact]
    public void CandidateSelectionRejectsObjectsOutsideTheValidatedSet()
    {
        var viewModel = CreateViewModel(new FakeLauncher());
        viewModel.Load(ParseInspect(_ => { }));
        viewModel.SelectedScheme = PortLinkScheme.Http;
        var foreignCandidate = Assert.Single(PublishedPortLinkBuilder.Build(
            ParseInspect(container =>
            {
                container["Ports"]!["8080/tcp"]![0]!["HostPort"] = "9090";
            }),
            PortLinkScheme.Http));

        viewModel.SelectedCandidate = foreignCandidate;

        Assert.Null(viewModel.SelectedCandidate);
        Assert.False(viewModel.CanOpenInBrowser);
    }

    private static PublishedPortLinksViewModel CreateViewModel(FakeLauncher launcher) =>
        new(LocalizationTests.English, launcher);

    private static ContainerInspect ParseInspect(Action<JsonObject> update)
    {
        var root = JsonNode.Parse(Fixture)!.AsArray();
        var container = root[0]!.AsObject();
        container["State"]!["Running"] = true;
        container["State"]!["Status"] = "running";
        container["Ports"]!["8080/tcp"]![0]!["HostIp"] = "127.0.0.1";
        update(container);
        return WslcJson.ParseContainerInspect(root.ToJsonString());
    }

    private static JsonArray Binding(bool bound, int hostPort) =>
        bound
            ? new JsonArray(new JsonObject
            {
                ["HostIp"] = "127.0.0.1",
                ["HostPort"] = hostPort.ToString(System.Globalization.CultureInfo.InvariantCulture)
            })
            : [];

    private sealed class FakeLauncher : IPortLinkLauncher
    {
        public PortLinkLaunchResult Result { get; init; } = PortLinkLaunchResult.Opened;
        public Exception? Exception { get; init; }
        public Uri? LastUri { get; private set; }
        public int CallCount { get; private set; }

        public Task<PortLinkLaunchResult> LaunchAsync(Uri uri, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CallCount++;
            LastUri = uri;
            return Exception is null
                ? Task.FromResult(Result)
                : Task.FromException<PortLinkLaunchResult>(Exception);
        }
    }
}

using System.Xml.Linq;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ContainerDetailsTests
{
    private static string InspectJson =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "container-inspect.json"))
            .Replace("FIXTURE=REDACTED", "FIXTURE=secret-value", StringComparison.Ordinal);

    [Fact]
    public void SectionContractContainsOnlyShippedDialogTabs()
    {
        Assert.Equal(["Overview", "Inspect", "Logs"], Enum.GetNames<ContainerDetailsSection>());
    }

    [Fact]
    public async Task Wslc304InspectProducesTheNormalDetailsOverview()
    {
        var inspectJson = File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "Fixtures", "container-inspect-3.0.4.json"));
        var viewModel = new ContainerDetailsViewModel(
            LocalizationTests.English, _ => Task.FromResult(inspectJson));

        await viewModel.LoadAsync(CancellationToken.None);

        Assert.True(viewModel.HasInspect);
        Assert.Equal(LocalizationTests.English.GetString("ContainerDetailsReady"), viewModel.Status);
        Assert.Contains("Name: synthetic-304", viewModel.Overview);
        Assert.Contains("State: Exited", viewModel.Overview);
        Assert.Contains("Networks: synthetic-304", viewModel.Overview);
    }

    [Fact]
    public async Task StructuredOverviewGroupsRuntimeAndNetworkingRows()
    {
        var viewModel = new ContainerDetailsViewModel(
            LocalizationTests.English, _ => Task.FromResult(InspectJson));
        await viewModel.LoadAsync(CancellationToken.None);

        var runtime = viewModel.RuntimeImageRows;
        var networking = viewModel.NetworkingMountRows;

        Assert.Equal(
            ["Name", "Id", "Image", "Created", "State", "Health", "HealthFailures", "HealthLastCheck", "ExitCode", "User", "WorkingDirectory"],
            runtime.Select(row => row.Key));
        Assert.Equal("synthetic", runtime.Single(row => row.Key == "Name").Value);
        Assert.True(runtime.Single(row => row.Key == "Id").IsMonospace);
        var id = runtime.Single(row => row.Key == "Id");
        Assert.Equal("synthetic-co", id.Value);
        Assert.Equal("synthetic-container", id.ValueTooltip);
        Assert.Equal("synthetic-container", ContainerDetailsViewModel.CopyOverviewValue(id));
        Assert.Equal("Copy container ID", runtime.Single(row => row.Key == "Id").CopyName);
        Assert.Equal("Copy image", runtime.Single(row => row.Key == "Image").CopyName);
        var created = runtime.Single(row => row.Key == "Created");
        Assert.Equal(
            InspectTimestampText.Format("2026-01-01T00:00:00Z", LocalizationTests.English),
            created.Value);
        Assert.Equal("2026-01-01T00:00:00Z", created.ValueTooltip);
        Assert.Equal("Exited", runtime.Single(row => row.Key == "State").Value);

        Assert.Equal(
            ["NetworkMode", "Ports", "MountDestinations", "Networks"],
            networking.Select(row => row.Key));
        Assert.Equal("none", networking.Single(row => row.Key == "NetworkMode").Value);
        Assert.Equal("8080/tcp", networking.Single(row => row.Key == "Ports").Value);
        Assert.Equal("/fixture", networking.Single(row => row.Key == "MountDestinations").Value);
        Assert.Equal("synthetic", networking.Single(row => row.Key == "Networks").Value);
    }

    // The runtime reports 0 for a container that has not exited, and that is no result.
    [Theory]
    [InlineData("running", 0, null)]
    [InlineData("Running", 0, null)]
    [InlineData("paused", 0, null)]
    [InlineData("restarting", 1, null)]
    [InlineData("created", 0, null)]
    [InlineData("exited", 0, "0")]
    [InlineData("exited", 137, "137")]
    [InlineData("dead", 1, "1")]
    [InlineData("removing", 0, "Not reported")]
    [InlineData("hibernating", 0, "Not reported")]
    [InlineData("", 0, "Not reported")]
    public async Task OverviewShowsTheExitCodeOnlyOfAContainerThatHasExited(string state, int code, string? expected)
    {
        var json = System.Text.Json.Nodes.JsonNode.Parse(InspectJson)!;
        var stateNode = json.AsArray()[0]!["State"]!;
        stateNode["Status"] = state;
        stateNode["Running"] = state.Equals("running", StringComparison.OrdinalIgnoreCase);
        stateNode["ExitCode"] = code;
        var viewModel = new ContainerDetailsViewModel(
            LocalizationTests.English, _ => Task.FromResult(json.ToJsonString()));

        await viewModel.LoadAsync(CancellationToken.None);

        Assert.True(viewModel.HasInspect);
        Assert.Equal(expected, viewModel.RuntimeImageRows.SingleOrDefault(row => row.Key == "ExitCode")?.Value);
        // The text form agrees with the rows, and nothing else leaves it with the line.
        var lines = viewModel.Overview.Split('\n');
        Assert.Equal(expected is null ? null : $"Exit code: {expected}",
            lines.SingleOrDefault(line => line.StartsWith("Exit code:", StringComparison.Ordinal)));
        Assert.Equal(expected is null ? 11 : 12, lines.Length);
        // The row keeps its place between the health and the user.
        var keys = viewModel.RuntimeImageRows.Select(row => row.Key).ToList();
        if (expected is not null)
            Assert.Equal(keys.IndexOf("User") - 1, keys.IndexOf("ExitCode"));
    }

    [Fact]
    public async Task InspectAndAllCopyPathsRedactUntilExplicitReveal()
    {
        var viewModel = CreateViewModel(_ => Task.FromResult(InspectJson));

        await viewModel.LoadAsync(CancellationToken.None);

        Assert.True(viewModel.HasInspect);
        Assert.False(viewModel.EnvironmentValuesRevealed);
        Assert.Equal("FIXTURE=<redacted>", GetEnvironmentValue(viewModel.Json));
        Assert.Contains("\"FIXTURE=<redacted>\"", viewModel.Json);
        Assert.DoesNotContain("\\u003C", viewModel.Json);
        Assert.DoesNotContain("\\u003E", viewModel.Json);
        Assert.DoesNotContain("secret-value", viewModel.Json);
        Assert.DoesNotContain("secret-value", viewModel.CopyJson());
        Assert.Contains("\"FIXTURE=<redacted>\"", viewModel.CopyJson());
        Assert.DoesNotContain("\\u003C", viewModel.CopyJson());
        Assert.DoesNotContain("\\u003E", viewModel.CopyJson());
        Assert.Equal("FIXTURE=<redacted>", Assert.Single(viewModel.EnvironmentVariables));
        Assert.DoesNotContain("secret-value", viewModel.CopyEnvironmentVariable());
        Assert.DoesNotContain("secret-value", viewModel.CopyAllEnvironmentVariables());
        Assert.Contains("<redacted>", viewModel.CopyEnvironmentVariable());

        viewModel.RevealEnvironmentValues();

        Assert.True(viewModel.EnvironmentValuesRevealed);
        Assert.Contains("secret-value", viewModel.Json);
        Assert.Contains("secret-value", viewModel.CopyJson());
        Assert.Contains("secret-value", viewModel.CopyEnvironmentVariable());
        Assert.Contains("secret-value", viewModel.CopyAllEnvironmentVariables());
    }

    [Fact]
    public async Task InspectAndCopyPathsUseTheLocalizedRedactionToken()
    {
        var localized = new ResourceStrings(key =>
            key == "SensitiveValueRedacted" ? "[rédacted~~~~]" : LocalizationTests.English.GetString(key));
        var viewModel = new ContainerDetailsViewModel(localized, _ => Task.FromResult(InspectJson));

        await viewModel.LoadAsync(CancellationToken.None);

        Assert.Equal("FIXTURE=[rédacted~~~~]", GetEnvironmentValue(viewModel.Json));
        Assert.Equal(["FIXTURE=[rédacted~~~~]"], viewModel.EnvironmentVariables);
        Assert.Contains("FIXTURE=[rédacted~~~~]", viewModel.CopyJson());
        Assert.Contains("FIXTURE=[rédacted~~~~]", viewModel.CopyAllEnvironmentVariables());
        Assert.DoesNotContain("<redacted>", viewModel.Json);
    }

    [Fact]
    public async Task OverviewIdUsesTwelveCharactersAndCopiesTheFullIdentifier()
    {
        var fullId = new string('a', 64);
        var viewModel = CreateViewModel(_ => Task.FromResult(
            InspectJson.Replace("synthetic-container", fullId, StringComparison.Ordinal)));
        await viewModel.LoadAsync(CancellationToken.None);

        var id = Assert.Single(viewModel.RuntimeImageRows, row => row.Key == "Id");

        Assert.Equal(fullId[..12], id.Value);
        Assert.Equal(12, id.Value.Length);
        Assert.Equal(fullId, id.ValueTooltip);
        Assert.Equal(fullId, ContainerDetailsViewModel.CopyOverviewValue(id));
    }

    [Fact]
    public async Task RevealUpdatesButtonStateAndResetAfterDiscard()
    {
        var viewModel = CreateViewModel(_ => Task.FromResult(InspectJson));
        await viewModel.LoadAsync(CancellationToken.None);

        Assert.True(viewModel.CanReveal);
        Assert.True(viewModel.IsSensitiveNoticeVisible);
        Assert.Equal("ContainerDetailsRevealText", viewModel.RevealLabel);
        Assert.Equal("ContainerDetailsRevealAccessibleName", viewModel.RevealAccessibleName);

        viewModel.RevealEnvironmentValues();

        Assert.True(viewModel.EnvironmentValuesRevealed);
        Assert.False(viewModel.CanReveal);
        Assert.False(viewModel.IsSensitiveNoticeVisible);
        Assert.Equal("SensitiveValuesRevealedLabel", viewModel.RevealLabel);
        Assert.Equal("ContainerDetailsValuesRevealedAccessibleName", viewModel.RevealAccessibleName);
        Assert.Equal("FIXTURE=secret-value", Assert.Single(viewModel.EnvironmentVariables));

        viewModel.Discard();

        Assert.False(viewModel.EnvironmentValuesRevealed);
        Assert.False(viewModel.CanReveal);
        Assert.True(viewModel.IsSensitiveNoticeVisible);
    }

    [Fact]
    public async Task RevealWithNoEnvironmentSelectionIsSafe()
    {
        var viewModel = CreateViewModel(_ => Task.FromResult(InspectJson));
        await viewModel.LoadAsync(CancellationToken.None);
        viewModel.SelectedEnvironmentVariable = null;

        viewModel.RevealEnvironmentValues();

        Assert.True(viewModel.EnvironmentValuesRevealed);
        Assert.Null(viewModel.SelectedEnvironmentVariable);
        Assert.False(viewModel.CanCopyEnvironmentVariable);
        Assert.Equal("FIXTURE=secret-value", Assert.Single(viewModel.EnvironmentVariables));
    }

    [Fact]
    public async Task CopyWithNoEnvironmentSelectionIsSafe()
    {
        var viewModel = CreateViewModel(_ => Task.FromResult(InspectJson));
        await viewModel.LoadAsync(CancellationToken.None);
        viewModel.SelectedEnvironmentVariable = null;

        Assert.Equal("", viewModel.CopyEnvironmentVariable());
        Assert.False(viewModel.CanCopyEnvironmentVariable);
    }

    [Fact]
    public async Task EnvironmentListUsesRedactorProjectionForNameOnlyEmptyAndDuplicateEntries()
    {
        var rawJson = InspectJson.Replace(
            "\"FIXTURE=secret-value\"",
            "\"FLAG\",\"=ignored\",\"TOKEN=first=rest\",\"TOKEN=duplicate\",\"\"",
            StringComparison.Ordinal);
        var viewModel = CreateViewModel(_ => Task.FromResult(rawJson));
        await viewModel.LoadAsync(CancellationToken.None);

        Assert.Equal(["FLAG", "TOKEN=<redacted>"], viewModel.EnvironmentVariables);
        viewModel.SelectedEnvironmentVariable = "TOKEN=<redacted>";
        Assert.Equal(
            $"TOKEN=<redacted>{Environment.NewLine}TOKEN=<redacted>",
            viewModel.CopyEnvironmentVariable());

        viewModel.RevealEnvironmentValues();

        Assert.Equal(["FLAG", "TOKEN=first=rest"], viewModel.EnvironmentVariables);
        Assert.Equal(
            $"TOKEN=first=rest{Environment.NewLine}TOKEN=duplicate",
            viewModel.CopyEnvironmentVariable());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedAndInvalidInspectNeverLookLikeAnEmptySuccess(bool throws)
    {
        var viewModel = CreateViewModel(throws
            ? _ => Task.FromException<string>(new IOException("secret-payload"))
            : _ => Task.FromResult("{\"Config\":{\"Env\":[\"secret-payload\"]}"));

        await viewModel.LoadAsync(CancellationToken.None);

        Assert.False(viewModel.HasInspect);
        Assert.False(viewModel.EnvironmentValuesRevealed);
        Assert.Empty(viewModel.Json);
        Assert.Empty(viewModel.Overview);
        Assert.Equal("ContainerDetailsFailed", viewModel.Status);
        Assert.DoesNotContain("secret-payload", viewModel.Status);
    }

    [Fact]
    public async Task ThrowingInspectedCallbackKeepsASuccessfulInspectReady()
    {
        var viewModel = new ContainerDetailsViewModel(
            new KeyStrings(),
            _ => Task.FromResult(InspectJson),
            _ => throw new InvalidOperationException("reporter failure"));

        await viewModel.LoadAsync(CancellationToken.None);

        Assert.True(viewModel.HasInspect);
        Assert.Equal("ContainerDetailsReady", viewModel.Status);
        Assert.Equal("FIXTURE=<redacted>", GetEnvironmentValue(viewModel.Json));
    }

    [Fact]
    public async Task DiscardAndReloadStartWithAReRedactedInstance()
    {
        var viewModel = CreateViewModel(_ => Task.FromResult(InspectJson));
        await viewModel.LoadAsync(CancellationToken.None);
        viewModel.RevealEnvironmentValues();

        viewModel.Discard();

        Assert.False(viewModel.HasInspect);
        Assert.False(viewModel.EnvironmentValuesRevealed);
        Assert.Empty(viewModel.Json);
        Assert.Empty(viewModel.Overview);
        Assert.Empty(viewModel.EnvironmentVariables);

        await viewModel.LoadAsync(CancellationToken.None);

        Assert.True(viewModel.HasInspect);
        Assert.False(viewModel.EnvironmentValuesRevealed);
        Assert.Equal("FIXTURE=<redacted>", GetEnvironmentValue(viewModel.Json));
        Assert.DoesNotContain("secret-value", viewModel.Json);
    }

    [Fact]
    public async Task DiscardWhileLoadingDoesNotRestoreInspectData()
    {
        var pendingInspect = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var viewModel = CreateViewModel(_ => pendingInspect.Task);
        var load = viewModel.LoadAsync(CancellationToken.None);

        Assert.True(viewModel.IsLoading);
        viewModel.Discard();
        pendingInspect.SetResult(InspectJson);

        await load;

        Assert.False(viewModel.IsLoading);
        Assert.False(viewModel.HasInspect);
        Assert.False(viewModel.EnvironmentValuesRevealed);
        Assert.Empty(viewModel.Json);
        Assert.Empty(viewModel.Overview);
        Assert.Empty(viewModel.EnvironmentVariables);
        Assert.DoesNotContain("secret-value", viewModel.Json);
    }

    [Fact]
    public async Task ClosingDiscardsPublishedPortsAndLateInspectCannotRestoreThem()
    {
        var pendingInspect = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        int reads = 0;
        var viewModel = CreateViewModel(_ => ++reads == 1 ? Task.FromResult(InspectJson) : pendingInspect.Task);
        var portLinks = new PublishedPortLinksViewModel(new KeyStrings(), new NoBrowserLauncher());
        await viewModel.LoadAsync(CancellationToken.None);
        viewModel.LoadPublishedPortLinks(portLinks);
        Assert.Single(portLinks.Candidates);
        portLinks.SelectedScheme = PortLinkScheme.Http;

        var pendingLoad = viewModel.LoadAsync(CancellationToken.None);
        viewModel.Discard();
        portLinks.Discard();
        pendingInspect.SetResult(InspectJson);
        await pendingLoad;
        viewModel.LoadPublishedPortLinks(portLinks);

        Assert.Empty(viewModel.Json);
        Assert.False(viewModel.HasInspect);
        Assert.Empty(portLinks.Candidates);
        Assert.Null(portLinks.SelectedCandidate);
        Assert.Null(portLinks.SelectedScheme);
        Assert.Empty(portLinks.SelectedUrl);
        Assert.Empty(portLinks.Status);
        Assert.False(portLinks.CanOpenInBrowser);
    }

    [Fact]
    public void DetailsDialogInheritsTheEffectivePageTheme()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "ShellSource", "ContainersPage.xaml.cs"));
        Assert.Matches(@"ShowOwnedAsync\(XamlRoot,\s*\(\) => new ContainerDetailsDialog\([^{]+\)\s*\{\s*" +
            @"RequestedTheme = ActualTheme\s*\}", source);
    }

    [Fact]
    public void DialogOpenedContainsCloseCancellationAtTheAsyncVoidBoundary()
    {
        var source = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "ShellSource", "ContainerDetailsDialog.xaml.cs"));
        Assert.Matches(
            @"private async void Dialog_Opened\([^)]*\)\s*\{\s*" +
            @"var cancellationToken = lifetime.Token;\s*try\s*\{\s*" +
            @"await contentLoaded\.WaitAsync\(cancellationToken\);\s*" +
            @"(?:if \(AppShutdown\.HasBegun\)\s*return;\s*)?" +
            @"await ViewModel.LoadAsync\(cancellationToken\);\s*" +
            @"ViewModel\.LoadPublishedPortLinks\(PortLinks\);\s*\}\s*" +
            @"catch \(OperationCanceledException\) when \(cancellationToken.IsCancellationRequested\)\s*" +
            @"\{\s*(?://[^\r\n]*\s*)?\}\s*\}",
            source);
        Assert.DoesNotContain(
            "if (ReferenceEquals(DetailsTabs.SelectedItem, LogsTab))",
            source.Split("private async void Dialog_Opened", 2)[1]
                .Split("public async ValueTask DisposeAsync()", 2)[0]);
    }

    [Fact]
    public void DetailsDialogFeedsTheParsedInspectIntoThePortLinksViewModel()
    {
        var presentationSource = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "ShellSource", "ContainerDetailsViewModel.cs"));
        var dialogSource = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "ShellSource", "ContainerDetailsDialog.xaml.cs"));
        Assert.Contains("private ContainerInspect? inspect;", presentationSource);
        Assert.Contains("inspect = parsedInspect;", presentationSource);
        Assert.Contains("inspect = null;", presentationSource);
        Assert.Contains("ViewModel.LoadPublishedPortLinks(PortLinks);", dialogSource);
        Assert.Contains("public void LoadPublishedPortLinks(PublishedPortLinksViewModel portLinks)", presentationSource);
        Assert.Contains("portLinks.Load(currentInspect);", presentationSource);
    }

    [Fact]
    public void AppCompositionRegistersThePortLauncherAndDialogViewModel()
    {
        var source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "StartupSources", "AppServices.cs"));
        var appSource = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "StartupSources", "App.xaml.cs"));
        Assert.Contains("services.AddSingleton<IPortLinkLauncher, PublishedPortLinkLauncher>();", source);
        Assert.Contains("services.AddTransient<PublishedPortLinksViewModel>();", source);
        Assert.Contains("services.AddSingleton<Func<PublishedPortLinksViewModel>>", source);
        Assert.Contains("() => provider.GetRequiredService<PublishedPortLinksViewModel>()", source);
        Assert.DoesNotContain("GetRequiredService<T>()", appSource);
        var dialogSource = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "ShellSource", "ContainerDetailsDialog.xaml.cs"));
        Assert.Contains("PublishedPortLinksViewModel portLinks,", dialogSource);
        Assert.Contains("PortLinks = portLinks;", dialogSource);
        Assert.DoesNotContain("Application.Current", dialogSource);
        foreach (var caller in new[] { "MainWindow.xaml.cs", "ContainersPage.xaml.cs" })
            Assert.Contains("pages.CreatePortLinks(),", File.ReadAllText(Path.Combine(
                AppContext.BaseDirectory, "ShellSource", caller)));
        Assert.Contains("CreatePortLinks = createPortLinks,", File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "ShellSource", "MainWindow.xaml.cs")));
    }

    [Fact]
    public async Task ClosingWhileReadIsBlockedDiscardsDataWithoutPublishingFailure()
    {
        using var cancellation = new CancellationTokenSource();
        var viewModel = CreateViewModel(async token =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return InspectJson;
        });
        var load = viewModel.LoadAsync(cancellation.Token);
        Assert.True(viewModel.IsLoading);

        cancellation.Cancel();
        viewModel.Discard();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => load);

        Assert.False(viewModel.IsLoading);
        Assert.False(viewModel.HasInspect);
        Assert.Empty(viewModel.Json);
        Assert.Empty(viewModel.Overview);
        Assert.Empty(viewModel.EnvironmentVariables);
        Assert.Equal("ContainerDetailsLoading", viewModel.Status);
        Assert.Empty(viewModel.ActionStatus);
    }

    [Fact]
    public async Task CancellationIsNotConvertedIntoAnInspectFailure()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var viewModel = CreateViewModel(token =>
        {
            token.ThrowIfCancellationRequested();
            return Task.FromResult(InspectJson);
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => viewModel.LoadAsync(cancellation.Token));
    }

    [Fact]
    public async Task CancellationAfterReadBeforeUiContinuationDoesNotPublishInspectData()
    {
        using var cancellation = new CancellationTokenSource();
        var pendingInspect = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var context = new QueuedContext();
        var viewModel = CreateViewModel(_ => pendingInspect.Task);
        var previousContext = SynchronizationContext.Current;
        Task load;
        try
        {
            SynchronizationContext.SetSynchronizationContext(context);
            load = viewModel.LoadAsync(cancellation.Token);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previousContext);
        }

        pendingInspect.SetResult(InspectJson);
        Assert.Single(context.Callbacks);
        cancellation.Cancel();
        context.Run();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => load);
        Assert.False(viewModel.IsLoading);
        Assert.False(viewModel.HasInspect);
        Assert.Empty(viewModel.Json);
        Assert.Empty(viewModel.Overview);
        Assert.Empty(viewModel.EnvironmentVariables);
        Assert.NotEqual("ContainerDetailsFailed", viewModel.Status);
    }

    [Fact]
    public void PinnedHeaderShowsTheOpenedRowUntilInspectReplacesIt()
    {
        var row = new ContainerSummary("container-id", "/web", "example:latest", "running", "Up 2 minutes", "");

        var viewModel = new ContainerDetailsViewModel(new KeyStrings(), _ => Task.FromResult(InspectJson), row: row);

        Assert.Equal("web", viewModel.HeaderName);
        Assert.Equal("ContainersStateRunning", viewModel.HeaderState);
        Assert.Equal(ContainerStateTone.Running, viewModel.HeaderStateTone);
    }

    [Fact]
    public async Task PinnedHeaderFallsBackToNotReportedWithoutRowAndKeepsRowOnFailedInspect()
    {
        var noRow = CreateViewModel(_ => Task.FromResult(InspectJson));
        Assert.Equal("ContainerDetailsNotReported", noRow.HeaderName);
        Assert.Equal("ContainersNotReported", noRow.HeaderState);

        var row = new ContainerSummary("container-id", "/web", "example:latest", "running", "Up", "");
        var failed = new ContainerDetailsViewModel(new KeyStrings(),
            _ => Task.FromException<string>(new IOException("secret-payload")), row: row);

        await failed.LoadAsync(CancellationToken.None);

        Assert.Equal("web", failed.HeaderName);
        Assert.Equal("ContainersStateRunning", failed.HeaderState);
        Assert.Equal(ContainerStateTone.Running, failed.HeaderStateTone);
    }

    [Fact]
    public async Task SuccessfulInspectUpdatesTheHeaderStateAndKeepsTheOpenedName()
    {
        var row = new ContainerSummary("container-id", "/web", "example:latest", "running", "Up", "");
        var viewModel = new ContainerDetailsViewModel(new KeyStrings(), _ => Task.FromResult(InspectJson), row: row);

        await viewModel.LoadAsync(CancellationToken.None);

        Assert.Equal("web", viewModel.HeaderName);
        Assert.Equal("ContainersStateExited", viewModel.HeaderState);
        Assert.Equal(ContainerStateTone.Neutral, viewModel.HeaderStateTone);
    }

    [Fact]
    public async Task SuccessfulInspectSuppliesTheHeaderNameWhenNoRowWasOpened()
    {
        var viewModel = CreateViewModel(_ => Task.FromResult(InspectJson));

        await viewModel.LoadAsync(CancellationToken.None);

        Assert.Equal("synthetic", viewModel.HeaderName);
        Assert.Equal("ContainersStateExited", viewModel.HeaderState);
        Assert.Equal(ContainerStateTone.Neutral, viewModel.HeaderStateTone);
    }

    [Fact]
    public void DialogBindsTheDefaultSchemePickerAndCollapsesEmptyPortOutput()
    {
        XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        var dialog = XDocument.Load(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "ContainerDetailsDialog.xaml"));
        var picker = Assert.Single(dialog.Descendants(presentation + "ComboBox"),
            element => (string?)element.Attribute("AutomationProperties.AutomationId")
                == "PublishedPortSchemePicker");
        Assert.Equal("PublishedPortSchemePicker", (string?)picker.Attribute(xaml + "Uid"));
        Assert.Contains("CanChooseScheme(", (string?)picker.Attribute("IsEnabled"));
        Assert.Contains("ViewModel.HasInspect", (string?)picker.Attribute("IsEnabled"));
        Assert.Contains("PortLinks.CanChooseScheme", (string?)picker.Attribute("IsEnabled"));
        Assert.Equal("{x:Bind PortLinks.SelectedSchemeIndex, Mode=TwoWay}",
            (string?)picker.Attribute("SelectedIndex"));

        foreach (var (attribute, value) in new[]
        {
            (xaml + "Uid", "PublishedPortSelectedUrl"),
            (XName.Get("AutomationProperties.AutomationId"), "PublishedPortStatus")
        })
        {
            var element = Assert.Single(dialog.Descendants(presentation + "TextBlock"),
                candidate => (string?)candidate.Attribute(attribute) == value);
            Assert.NotNull(element.Attribute("Visibility"));
        }

        var pill = Assert.Single(dialog.Descendants(
            XName.Get("{using:PodWin.App.Controls}ContainerStatePill")));
        Assert.Equal("{x:Bind ViewModel.HeaderState, Mode=OneWay}", (string?)pill.Attribute("State"));
        Assert.Equal("ContainerDetailsHeaderState", (string?)pill.Attribute("AutomationId"));
    }

    [Fact]
    public void DialogPresentsStructuredOverviewCardsAndAPortCard()
    {
        XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        var dialog = XDocument.Load(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "ContainerDetailsDialog.xaml"));
        var controls = dialog.Descendants(
            XName.Get("{using:PodWin.App.Controls}PropertyGridControl")).ToArray();
        Assert.Equal(2, controls.Length);
        Assert.Contains(controls, control =>
            (string?)control.Attribute("AutomationIdPrefix") == "ContainerDetailsRuntimeImage");
        Assert.Contains(controls, control =>
            (string?)control.Attribute("AutomationIdPrefix") == "ContainerDetailsNetworkingMounts");
        var runtimeControl = Assert.Single(controls, control =>
            (string?)control.Attribute("AutomationIdPrefix") == "ContainerDetailsRuntimeImage");
        Assert.Equal("ContainerDetailsCopy", (string?)runtimeControl.Attribute("CopyAutomationIdPrefix"));
        Assert.Equal("Overview_CopyRequested", (string?)runtimeControl.Attribute("CopyRequested"));

        var cards = dialog.Descendants().Where(element =>
            (string?)element.Attribute("Style") == "{StaticResource PodWinCardStyle}").ToArray();
        Assert.True(cards.Length >= 3);
        Assert.Contains(cards, card =>
            (string?)card.Attribute("AutomationProperties.AutomationId") == "ContainerDetailsPublishedPortsCard");
        Assert.DoesNotContain(dialog.Descendants(), element =>
            (string?)element.Attribute(
                XName.Get("Uid", "http://schemas.microsoft.com/winfx/2006/xaml"))
            == "ContainerDetailsOverview"
            && element.Name.LocalName == "TextBlock");
        Assert.Contains(
            "ViewModel.ReportOverviewCopy(row, TryCopy(() => ContainerDetailsViewModel.CopyOverviewValue(row)))",
            File.ReadAllText(Path.Combine(
                SourceTree.Root(), "src", "PodWin.App", "ContainerDetailsDialog.xaml.cs")));
        var runtimeCard = Assert.Single(dialog.Descendants(presentation + "Border"),
            element => (string?)element.Attribute("AutomationProperties.AutomationId")
                == "ContainerDetailsRuntimeImageCard");
        var networkingCard = Assert.Single(dialog.Descendants(presentation + "Border"),
            element => (string?)element.Attribute("AutomationProperties.AutomationId")
                == "ContainerDetailsNetworkingMountsCard");
        Assert.Equal("{StaticResource PodWinCardPaddingCompact}", (string?)runtimeCard.Attribute("Padding"));
        Assert.Equal("{StaticResource PodWinCardPaddingCompact}", (string?)networkingCard.Attribute("Padding"));
        var overview = Assert.Single(dialog.Descendants(presentation + "ScrollViewer"),
            element => (string?)element.Attribute(xaml + "Name") == "OverviewSection");
        Assert.Equal("{StaticResource PodWinSpaceSmall}",
            (string?)Assert.Single(overview.Elements(presentation + "StackPanel")).Attribute("Spacing"));
        var overviewStatus = Assert.Single(overview.Descendants(presentation + "TextBlock"), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "ContainerDetailsOverviewActionStatus");
        Assert.Equal("{x:Bind ViewModel.OverviewActionStatus, Mode=OneWay}", (string?)overviewStatus.Attribute("Text"));
        Assert.Equal("{x:Bind ViewModel.HasOverviewActionStatus, Mode=OneWay}",
            (string?)overviewStatus.Attribute("Visibility"));
        Assert.Equal("Polite", (string?)overviewStatus.Attribute("AutomationProperties.LiveSetting"));
        Assert.Null(overviewStatus.Attribute("AutomationProperties.Name"));
        Assert.DoesNotContain(overview.Descendants(), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") == "ContainerDetailsActionStatus");
        var dialogSource = File.ReadAllText(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "ContainerDetailsDialog.xaml.cs"));
        Assert.Matches(@"private void ShowSection\(SelectorBarItem selected\)\s*\{\s*ViewModel\.ClearActionStatus\(\);",
            dialogSource);
        var copyRequested = MethodBody(
            dialogSource,
            "private void Overview_CopyRequested",
            "private void AnnounceOverviewCopyStatus");
        var announce = MethodBody(
            dialogSource,
            "private void AnnounceOverviewCopyStatus",
            "private async void OpenPublishedPort_Click");
        var reportCopy = copyRequested.IndexOf(
            "ViewModel.ReportOverviewCopy(row, TryCopy(", StringComparison.Ordinal);
        var announceCopy = copyRequested.IndexOf(
            "AnnounceOverviewCopyStatus();", StringComparison.Ordinal);
        Assert.True(reportCopy >= 0 && announceCopy > reportCopy, copyRequested);
        Assert.Contains("RaiseAutomationEvent(AutomationEvents.LiveRegionChanged)", announce);
    }

    [Fact]
    public async Task OverviewCopyStatusNamesTheCopiedValueStaysOffInspectAndClears()
    {
        var reads = 0;
        var viewModel = CreateViewModel(_ => { reads++; return Task.FromResult(InspectJson); });
        await viewModel.LoadAsync(CancellationToken.None);
        var id = viewModel.RuntimeImageRows.Single(row => row.Key == "Id");
        var image = viewModel.RuntimeImageRows.Single(row => row.Key == "Image");
        var name = viewModel.RuntimeImageRows.Single(row => row.Key == "Name");
        viewModel.SetActionStatus("ContainerDetailsCopied");
        viewModel.ReportOverviewCopy(id, copied: true);
        Assert.Equal("ContainerDetailsCopiedId", viewModel.OverviewActionStatus);
        Assert.True(viewModel.HasOverviewActionStatus);
        Assert.Empty(viewModel.ActionStatus);
        viewModel.ReportOverviewCopy(image, copied: true);
        Assert.Equal("ContainerDetailsCopiedImage", viewModel.OverviewActionStatus);
        viewModel.ReportOverviewCopy(name, copied: true);
        Assert.Equal("ContainerDetailsCopiedValue", viewModel.OverviewActionStatus);
        viewModel.ReportOverviewCopy(id, copied: false);
        Assert.Equal("ContainerDetailsClipboardUnavailable", viewModel.OverviewActionStatus);
        Assert.Empty(viewModel.ActionStatus);
        viewModel.SetActionStatus("ContainerDetailsCopied");
        Assert.Empty(viewModel.OverviewActionStatus);
        Assert.False(viewModel.HasOverviewActionStatus);
        viewModel.SetActionStatus("ContainerDetailsCopied");
        viewModel.ClearActionStatus();
        Assert.Empty(viewModel.ActionStatus);
        viewModel.ReportOverviewCopy(id, copied: true);
        viewModel.ClearActionStatus();
        Assert.Empty(viewModel.OverviewActionStatus);
        Assert.False(viewModel.HasOverviewActionStatus);
        viewModel.ReportOverviewCopy(image, copied: true);
        viewModel.Discard();
        Assert.Empty(viewModel.OverviewActionStatus);
        Assert.False(viewModel.HasOverviewActionStatus);
        Assert.Equal(1, reads);
        var english = new ContainerDetailsViewModel(LocalizationTests.English, _ => Task.FromResult(InspectJson));
        await english.LoadAsync(CancellationToken.None);
        english.ReportOverviewCopy(english.RuntimeImageRows.Single(row => row.Key == "Id"), copied: true);
        Assert.StartsWith("Container ID copied.", english.OverviewActionStatus, StringComparison.Ordinal);
        english.ReportOverviewCopy(english.RuntimeImageRows.Single(row => row.Key == "Image"), copied: true);
        Assert.StartsWith("Image name copied.", english.OverviewActionStatus, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OverviewActionStatusChangesNotifyHasOverviewActionStatus()
    {
        var viewModel = CreateViewModel(_ => Task.FromResult(InspectJson));
        await viewModel.LoadAsync(CancellationToken.None);
        var id = viewModel.RuntimeImageRows.Single(row => row.Key == "Id");
        var changes = new List<string?>();
        viewModel.PropertyChanged += (_, args) => changes.Add(args.PropertyName);

        viewModel.ReportOverviewCopy(id, copied: true);

        Assert.Contains(nameof(ContainerDetailsViewModel.HasOverviewActionStatus), changes);
        changes.Clear();

        viewModel.ClearActionStatus();

        Assert.Contains(nameof(ContainerDetailsViewModel.HasOverviewActionStatus), changes);
    }

    [Fact]
    public void InspectTabGroupsEnvironmentAndRawJsonActionsIntoCards()
    {
        XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        var dialog = XDocument.Load(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "ContainerDetailsDialog.xaml"));
        var environment = Assert.Single(dialog.Descendants(presentation + "Border"),
            element => (string?)element.Attribute("AutomationProperties.AutomationId")
                == "ContainerDetailsEnvironmentVariablesCard");
        var rawJson = Assert.Single(dialog.Descendants(presentation + "Border"),
            element => (string?)element.Attribute("AutomationProperties.AutomationId")
                == "ContainerDetailsRawInspectJsonCard");
        Assert.Equal("{StaticResource PodWinCardStyle}", (string?)environment.Attribute("Style"));
        Assert.Equal("{StaticResource PodWinCardStyle}", (string?)rawJson.Attribute("Style"));
        foreach (var id in new[]
                 {
                     "ContainerDetailsReveal",
                     "ContainerDetailsCopyAll",
                     "ContainerDetailsCopyVariable",
                 })
            Assert.Contains(environment.Descendants(), element =>
                (string?)element.Attribute("AutomationProperties.AutomationId") == id);
        Assert.Contains(rawJson.Descendants(), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId")
                == "ContainerDetailsCopyJson");
        var json = Assert.Single(rawJson.Descendants(presentation + "TextBox"), element =>
            (string?)element.Attribute(xaml + "Uid") == "ContainerDetailsJson");
        Assert.Equal("True", (string?)json.Attribute("IsReadOnly"));
        Assert.Equal("True", (string?)json.Attribute("AcceptsReturn"));
        Assert.Equal("Wrap", (string?)json.Attribute("TextWrapping"));
        Assert.Equal("Disabled", (string?)json.Attribute("ScrollViewer.HorizontalScrollBarVisibility"));
        Assert.DoesNotContain(environment.Descendants(), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId")
                == "ContainerDetailsCopyJson");
        var variables = Assert.Single(environment.Descendants(presentation + "ListView"),
            element => (string?)element.Attribute("AutomationProperties.AutomationId")
                == "ContainerDetailsEnvironment");
        Assert.Equal("{StaticResource PodWinDetailsListMinHeight}", (string?)variables.Attribute("MinHeight"));
        Assert.Equal("{StaticResource PodWinDetailsListMaxHeight}", (string?)variables.Attribute("MaxHeight"));
        Assert.Equal("Disabled", (string?)variables.Attribute("ScrollViewer.HorizontalScrollMode"));
        Assert.Equal("Disabled", (string?)variables.Attribute("ScrollViewer.HorizontalScrollBarVisibility"));
        Assert.Equal("Single", (string?)variables.Attribute("SelectionMode"));
        var variableText = Assert.Single(variables.Descendants(presentation + "TextBlock"));
        Assert.Equal("{StaticResource PodWinMonospaceFont}", (string?)variableText.Attribute("FontFamily"));
        Assert.Equal("Wrap", (string?)variableText.Attribute("TextWrapping"));
        Assert.Null(variableText.Attribute("IsTextSelectionEnabled"));
        var copyVariable = Assert.Single(environment.Descendants(presentation + "Button"),
            element => (string?)element.Attribute("AutomationProperties.AutomationId")
                == "ContainerDetailsCopyVariable");
        Assert.Equal("Grid", copyVariable.Parent?.Name.LocalName);
        Assert.Same(variables.Parent, copyVariable.Parent);
        Assert.Equal("1", (string?)copyVariable.Attribute("Grid.Row"));
        Assert.Empty(variables.Parent!.Descendants(presentation + "ColumnDefinition"));
        Assert.Equal("{StaticResource PodWinDialogActionMaxWidth}", (string?)copyVariable.Attribute("MaxWidth"));
        var copyVariableLabel = Assert.Single(copyVariable.Descendants(presentation + "TextBlock"),
            element => (string?)element.Attribute(xaml + "Uid") == "ContainerDetailsCopyVariableLabel");
        Assert.Equal("Wrap", (string?)copyVariableLabel.Attribute("TextWrapping"));
        var reveal = Assert.Single(environment.Descendants(presentation + "Button"),
            element => (string?)element.Attribute("AutomationProperties.AutomationId")
                == "ContainerDetailsReveal");
        Assert.Equal("{x:Bind ViewModel.CanReveal, Mode=OneWay}", (string?)reveal.Attribute("IsEnabled"));
        Assert.Contains("ContainerDetailsRevealCheckGlyph", (string?)environment.ToString());
        Assert.Equal(
            "Values revealed",
            LocalizationTests.English.GetString("SensitiveValuesRevealedLabel"));
        Assert.Equal(
            "Reveal environment values",
            LocalizationTests.English.GetString("ContainerDetailsRevealText"));
        Assert.Equal(
            "Reveal environment values in inspect data",
            LocalizationTests.English.GetString("ContainerDetailsRevealAccessibleName"));
        var dialogSource = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "ShellSource", "ContainerDetailsDialog.xaml.cs"));
        Assert.Contains("EnvironmentVariablesList.Focus(FocusState.Programmatic);", dialogSource);
        Assert.Equal(
            "Environment variables",
            LocalizationTests.English.GetString("ContainerDetailsEnvironmentVariablesHeading.Text"));
        Assert.Equal(
            "Raw inspect JSON",
            LocalizationTests.English.GetString("ContainerDetailsRawInspectJsonHeading.Text"));
        var revealTooltip = LocalizationTests.English.GetString(
            "ContainerDetailsReveal.ToolTipService.ToolTip");
        Assert.Contains("variable list", revealTooltip, StringComparison.Ordinal);
        Assert.Contains("raw inspect JSON", revealTooltip, StringComparison.Ordinal);
    }

    [Fact]
    public void InspectTabBodyWidthCannotGrowWithTextScale()
    {
        XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        var dialog = XDocument.Load(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "ContainerDetailsDialog.xaml"));
        var body = Assert.Single(dialog.Descendants(presentation + "Grid"),
            element => (string?)element.Attribute(xaml + "Name") == "DialogBody");

        Assert.Equal("{StaticResource PodWinDetailsDialogBodyWidth}", (string?)body.Attribute("MinWidth"));
        Assert.Equal("{StaticResource PodWinDetailsDialogBodyWidth}", (string?)body.Attribute("MaxWidth"));
    }

    [Fact]
    public void InspectCardHeadingsOwnRowsSeparateFromActions()
    {
        XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        var dialog = XDocument.Load(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "ContainerDetailsDialog.xaml"));

        AssertHeadingOwnsRow(
            dialog, "ContainerDetailsEnvironmentVariablesHeading",
            "ContainerDetailsReveal", "ContainerDetailsCopyAll");
        AssertHeadingOwnsRow(
            dialog, "ContainerDetailsRawInspectJsonHeading",
            "ContainerDetailsCopyJson");

        void AssertHeadingOwnsRow(
            XDocument document,
            string headingUid,
            params string[] actionIds)
        {
            var heading = Assert.Single(document.Descendants(presentation + "TextBlock"),
                element => (string?)element.Attribute(xaml + "Uid") == headingUid);
            Assert.Equal("WrapWholeWords", (string?)heading.Attribute("TextWrapping"));
            var header = Assert.IsAssignableFrom<XElement>(heading.Parent);
            Assert.Equal("Grid", header.Name.LocalName);
            Assert.DoesNotContain(header.Elements(presentation + "Grid.ColumnDefinitions")
                .Descendants(presentation + "ColumnDefinition"),
                column => (string?)column.Attribute("Width") == "*");

            foreach (var id in actionIds)
            {
                var action = Assert.Single(document.Descendants(presentation + "Button"),
                    element => (string?)element.Attribute("AutomationProperties.AutomationId") == id);
                var headerChild = action.AncestorsAndSelf().Single(element => element.Parent == header);
                Assert.NotEqual(GridRow(heading), GridRow(headerChild));
            }
        }

        static int GridRow(XElement element) =>
            int.Parse((string?)element.Attribute("Grid.Row") ?? "0",
                System.Globalization.CultureInfo.InvariantCulture);
    }

    private static ContainerDetailsViewModel CreateViewModel(
        Func<CancellationToken, Task<string>> readInspect) =>
        new(new KeyStrings(), readInspect);

    private static string MethodBody(string source, string startSignature, string nextSignature)
    {
        int start = source.IndexOf(startSignature, StringComparison.Ordinal);
        int end = source.IndexOf(nextSignature, start, StringComparison.Ordinal);
        Assert.True(start >= 0, $"Source must contain {startSignature}.");
        Assert.True(end > start, $"Source must contain {nextSignature} after {startSignature}.");
        return source[start..end];
    }

    private static string? GetEnvironmentValue(string json) =>
        System.Text.Json.JsonElement.Parse(json)[0]
            .GetProperty("Config").GetProperty("Env")[0].GetString();

    private sealed class KeyStrings : IUiStrings
    {
        public string GetString(string key) =>
            key == "SensitiveValueRedacted" ? "<redacted>" : key;
    }

    private sealed class NoBrowserLauncher : IPortLinkLauncher
    {
        public Task<PortLinkLaunchResult> LaunchAsync(Uri uri, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Inspect loading and cleanup must not launch a browser.");
    }

    private sealed class QueuedContext : SynchronizationContext
    {
        public Queue<(SendOrPostCallback Callback, object? State)> Callbacks { get; } = [];

        public override void Post(SendOrPostCallback callback, object? state) =>
            Callbacks.Enqueue((callback, state));

        public void Run()
        {
            while (Callbacks.TryDequeue(out var callback))
                callback.Callback(callback.State);
        }
    }
}

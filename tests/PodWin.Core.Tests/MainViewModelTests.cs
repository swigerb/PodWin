using Microsoft.Extensions.Logging;
using PodWin.App;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class MainViewModelTests
{
    private const string discoveryJson =
        """{"Client":{"Version":"3.0.3"},"Server":{"SessionManagerVersion":"3.0.3","Sessions":[{"ID":4,"Name":"private-session"}]}}""";

    public static TheoryData<PrerequisiteFailure> PrerequisiteFailures =>
        new(Enum.GetValues<PrerequisiteFailure>());

    [Fact]
    public void RuntimeAvailabilityFlowsToEveryPageAndNotifies()
    {
        var model = new MainViewModel(new(new FakeRunner(_ =>
                Task.FromResult(new CommandResult(0, discoveryJson, "")))),
            new RecordingLogger(), LocalizationTests.English, new FakeRuntimePrerequisites());
        var changed = new List<string?>();
        model.Containers.PropertyChanged += (_, args) => changed.Add($"Containers:{args.PropertyName}");
        model.Images.PropertyChanged += (_, args) => changed.Add($"Images:{args.PropertyName}");
        model.Volumes.PropertyChanged += (_, args) => changed.Add($"Volumes:{args.PropertyName}");
        model.Networks.PropertyChanged += (_, args) => changed.Add($"Networks:{args.PropertyName}");
        model.Compose.PropertyChanged += (_, args) => changed.Add($"Compose:{args.PropertyName}");

        model.RuntimeAvailability = RuntimeAvailability.PrerequisitesBlocked;

        Assert.All(
            [model.Containers.RuntimeAvailability, model.Images.RuntimeAvailability,
                model.Volumes.RuntimeAvailability, model.Networks.RuntimeAvailability,
                model.Compose.RuntimeAvailability],
            availability => Assert.Equal(RuntimeAvailability.PrerequisitesBlocked, availability));
        Assert.Contains("Containers:IsConnectActionVisible", changed);
        Assert.Contains("Images:IsConnectActionVisible", changed);
        Assert.Contains("Volumes:IsConnectActionVisible", changed);
        Assert.Contains("Networks:IsConnectActionVisible", changed);
        Assert.Contains("Compose:Title", changed);

        model.RuntimeAvailability = RuntimeAvailability.UnavailableOnThisPc;
        Assert.All(
            [model.Containers.EmptyStateLinkText, model.Images.EmptyStateLinkText,
                model.Volumes.EmptyStateLinkText, model.Networks.EmptyStateLinkText,
                model.Compose.EmptyStateLinkText],
            Assert.Empty);
        Assert.All(
            [model.Containers.IsEmptyStateVisible, model.Images.IsEmptyStateVisible,
                model.Volumes.IsEmptyStateVisible, model.Networks.IsEmptyStateVisible,
                model.Compose.IsEmptyStateVisible],
            visible => Assert.False(visible));
        Assert.Equal("Container features aren't available on this PC", model.Compose.Title);

        model.RuntimeAvailability = RuntimeAvailability.Available;

        Assert.Equal("Connect a WSLc session", model.Containers.EmptyStateTitle);
        Assert.Equal(LocalizationTests.English.GetString("ComposeUnavailableMessage"), model.Compose.Message);
    }

    [Theory]
    [MemberData(nameof(PrerequisiteFailures))]
    public async Task PrerequisiteFailureBlocksDiscoveryAndRetryRechecksBeforeReading(PrerequisiteFailure failure)
    {
        var runner = new FakeRunner(_ => Task.FromResult(new CommandResult(0, discoveryJson, "")));
        var prerequisites = new FakeRuntimePrerequisites();
        var model = new MainViewModel(new(runner), new RecordingLogger(), LocalizationTests.English, prerequisites);
        await model.DiscoverCommand.ExecuteAsync(null);
        Assert.NotNull(model.Environment);
        prerequisites.Report = new([new(failure, HResult: unchecked((int)0x80040154))]);

        await Assert.ThrowsAsync<RuntimePrerequisiteException>(() => model.DiscoverCommand.ExecuteAsync(null));

        Assert.Null(model.Environment);
        Assert.Single(runner.Calls);
        Assert.Equal(DiscoveryNotice.FromPrerequisites(LocalizationTests.English, prerequisites.Report), model.Discovery);
        Assert.Equal(
            failure == PrerequisiteFailure.UnsupportedArchitecture ? "Discover" : "Retry discovery",
            model.Discovery.ActionLabel);
        prerequisites.Report = new([]);

        await model.DiscoverCommand.ExecuteAsync(null);

        Assert.NotNull(model.Environment);
        Assert.False(model.Discovery.IsError);
        Assert.Equal(2, runner.Calls.Count);
        Assert.Equal(3, prerequisites.Calls.Count);
        Assert.All(prerequisites.Calls, operation => Assert.Equal(RuntimeOperation.Discover, operation));
    }

    [Fact]
    public void DestinationStateIsStableAndNavigationDoesNotCallRuntime()
    {
        var runner = new FakeRunner(_ => throw new InvalidOperationException("Navigation must not call the runtime."));
        var model = new MainViewModel(new WslcClient(runner), new RecordingLogger(), LocalizationTests.English, new FakeRuntimePrerequisites());
        var containers = model.Containers;
        var images = model.Images;
        var row = new ContainerSummary("id", "web", "nginx", "running", "Up", "");
        containers.Apply([row]);
        containers.SearchText = "web";
        containers.SelectedContainer = row;
        using var navigation = new NavigationViewModel(
            new NavigationService(), PodWinChannelCapabilities.Direct);

        foreach (var destination in Enum.GetValues<NavigationDestination>())
            navigation.NavigateCommand.Execute(destination);
        while (navigation.CanGoBack)
            navigation.GoBackCommand.Execute(null);

        Assert.Same(containers, model.Containers);
        Assert.Same(images, model.Images);
        Assert.Equal("web", model.Containers.SearchText);
        Assert.Same(row, model.Containers.SelectedContainer);
        Assert.Same(row, Assert.Single(model.Containers.Items));
        Assert.NotNull(model.Volumes);
        Assert.NotNull(model.Networks);
        Assert.NotNull(model.Compose);
        Assert.NotNull(model.EnvironmentPage);
        Assert.Empty(runner.Calls);
        Assert.Null(model.Environment);
    }

    [Fact]
    public async Task DiscoveryPublishesObservableEnvironmentWithoutOpeningASession()
    {
        var runner = new FakeRunner(_ => Task.FromResult(new CommandResult(0, discoveryJson, "private stderr")));
        var logger = new RecordingLogger();
        var model = new MainViewModel(new WslcClient(runner), logger, LocalizationTests.English, new FakeRuntimePrerequisites());
        var changed = new List<string?>();
        model.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        await model.DiscoverCommand.ExecuteAsync(null);

        Assert.Equal("3.0.3", model.Environment!.ClientVersion);
        Assert.True(model.Environment.MeetsBaseline);
        Assert.Equal(new RuntimeSession(4, "private-session"), Assert.Single(model.Environment.Sessions));
        Assert.Contains(nameof(model.Environment), changed);
        Assert.Contains(nameof(model.Discovery), changed);
        Assert.Equal("Choose an existing session", model.Discovery.Title);
        Assert.Equal("Select the exact existing WSLc session and choose Connect. Connecting can start its VM; discovery has not read its inventory.",
            model.Discovery.Message);
        Assert.Equal(["info", "--format", "json"], Assert.Single(runner.Calls));
        Assert.Equal((LogLevel.Information, "Runtime discovery completed.", (Exception?)null),
            Assert.Single(logger.Entries));
    }

    [Fact]
    public async Task Patch5StoreDiscoveryUsesTheCliRouteWithoutActivatingTheSdk()
    {
        var wsl = new FakeRunner(_ => Task.FromResult(new CommandResult(
            0, "WSL version: 3.0.5.0\r\nKernel version: 6.6.1", "")));
        var prerequisites = new RuntimePrerequisites(
            () => new RuntimeCapabilityContext(
                "3.0.5", null, null, 26300, RuntimeArchitecture.X64, RuntimeChannel.Store),
            wsl, new ForbiddenSdkProbe());
        var runtime = new FakeRunner(_ => Task.FromResult(new CommandResult(0,
            """{"Client":{"Version":"3.0.5"},"Server":{"SessionManagerVersion":"3.0.5","Sessions":[{"ID":4,"Name":"private-session"}]}}""",
            "")));
        var model = new MainViewModel(
            new(runtime), new RecordingLogger(), LocalizationTests.English, prerequisites);

        await model.DiscoverCommand.ExecuteAsync(null);

        Assert.Equal("3.0.5", model.Environment!.ClientVersion);
        Assert.True(model.Environment.MeetsBaseline);
        Assert.Equal(["--version"], Assert.Single(wsl.Calls));
        Assert.Equal(["info", "--format", "json"], Assert.Single(runtime.Calls));
    }

    [Theory]
    [InlineData("3.0.2", false)]
    [InlineData("3.0.3", true)]
    [InlineData("3.0.4", true)]
    [InlineData("3.0.5", true)]
    [InlineData("3.0.5.1", true)]
    [InlineData("3.1.0", true)]
    [InlineData("malformed", false)]
    public async Task DiscoveryPreservesEmptySessionsAndBaselineStatus(string version, bool meetsBaseline)
    {
        var json = $$$"""{"Client":{"Version":"{{{version}}}"},"Server":{"SessionManagerVersion":"3.0.3","Sessions":[]}}""";
        var runner = new FakeRunner(_ => Task.FromResult(new CommandResult(0, json, "")));
        var model = new MainViewModel(new WslcClient(runner), new RecordingLogger(), LocalizationTests.English, new FakeRuntimePrerequisites());

        await model.DiscoverCommand.ExecuteAsync(null);

        Assert.NotNull(model.Environment);
        Assert.Empty(model.Environment.Sessions);
        Assert.Equal(meetsBaseline, model.Environment.MeetsBaseline);
        Assert.Single(runner.Calls);
    }

    [Theory]
    [InlineData("3.1.0", false)]
    [InlineData("3.1.0.0", false)]
    [InlineData("3.1.0.1", true)]
    [InlineData("3.1.1", true)]
    public async Task StoreDiscoveryOnlyNotifiesForClientsNewerThan310(string clientVersion, bool notify)
    {
        var wsl = new FakeRunner(_ => Task.FromResult(
            new CommandResult(0, "WSL version: 3.1.0.0\r\nKernel version: 6.6.0", "")));
        var prerequisites = new RuntimePrerequisites(
            () => new(clientVersion, "3.1.0", WslcSdk.PackageVersion, 26300,
                RuntimeArchitecture.X64, RuntimeChannel.Store),
            wsl, new ForbiddenSdkProbe());
        var report = await prerequisites.CheckAsync(RuntimeOperation.Discover, default);
        Assert.True(report.IsReady);
        Assert.DoesNotContain(report.Issues, issue => issue.Failure == PrerequisiteFailure.Configuration);

        var json = File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "Fixtures", "info-3.1.0.json")).Replace(
            "\"Version\":\"3.1.0\"", $"\"Version\":\"{clientVersion}\"", StringComparison.Ordinal);
        var parsed = WslcJson.ParseEnvironment(json);
        Assert.True(parsed.MeetsBaseline);
        var runner = new FakeRunner(_ => Task.FromResult(new CommandResult(0, json, "")));
        var model = new MainViewModel(new(runner), new RecordingLogger(),
            LocalizationTests.English, prerequisites);

        await model.DiscoverCommand.ExecuteAsync(null);

        Assert.True(model.Environment!.MeetsBaseline);
        Assert.Equal(notify, model.IsRuntimeVersionNoticeOpen);
        Assert.Equal(notify
            ? $"WSLc {clientVersion} is newer than 3.1.0, the latest version tested with PodWin. You can keep using PodWin. If something doesn't work as expected, check for a PodWin update."
            : "", model.RuntimeVersionNoticeMessage);
        Assert.Equal("Choose an existing session", model.Discovery.Title);
        Assert.False(model.Discovery.IsError);
        Assert.Equal(DiscoveryNotice.FromEnvironment(LocalizationTests.English, parsed), model.Discovery);
    }

    [Theory]
    [InlineData("3.0.3")]
    [InlineData("3.0.4")]
    [InlineData("3.0.5")]
    [InlineData("3.1.0")]
    public async Task TestedClientDoesNotOpenTheNoticeEvenWithANewerSessionManager(string version)
    {
        var json = $$$"""{"Client":{"Version":"{{{version}}}"},"Server":{"SessionManagerVersion":"3.1.1","Sessions":[]}}""";
        var model = new MainViewModel(
            new(new FakeRunner(_ => Task.FromResult(new CommandResult(0, json, "")))),
            new RecordingLogger(), LocalizationTests.English, new FakeRuntimePrerequisites());

        await model.DiscoverCommand.ExecuteAsync(null);

        Assert.False(model.IsRuntimeVersionNoticeOpen);
    }

    [Fact]
    public async Task NoticeIsClearedOnRediscoveryAndNeverSetOnFailure()
    {
        var newer = """{"Client":{"Version":"3.1.1"},"Server":{"SessionManagerVersion":"3.1.0","Sessions":[]}}""";
        var responses = new Queue<CommandResult>([new(0, newer, ""), new(0, "not json", "")]);
        var model = new MainViewModel(
            new(new FakeRunner(_ => Task.FromResult(responses.Dequeue()))),
            new RecordingLogger(), LocalizationTests.English, new FakeRuntimePrerequisites());
        await model.DiscoverCommand.ExecuteAsync(null);
        Assert.True(model.IsRuntimeVersionNoticeOpen);
        await Assert.ThrowsAnyAsync<Exception>(() => model.DiscoverCommand.ExecuteAsync(null));
        Assert.False(model.IsRuntimeVersionNoticeOpen);

        int cancellationRunnerCalls = 0;
        var cancellationRunner = new FakeRunner(async token =>
        {
            if (cancellationRunnerCalls++ == 0)
                return new(0, newer, "");
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return new(0, newer, "");
        });
        var canceled = new MainViewModel(new(cancellationRunner), new RecordingLogger(),
            LocalizationTests.English, new FakeRuntimePrerequisites());
        await canceled.DiscoverCommand.ExecuteAsync(null);
        Assert.True(canceled.IsRuntimeVersionNoticeOpen);
        var pending = canceled.DiscoverCommand.ExecuteAsync(null);
        canceled.DiscoverCommand.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.False(canceled.IsRuntimeVersionNoticeOpen);
    }

    [Theory]
    [InlineData(26100, false)]
    [InlineData(26200, false)]
    [InlineData(26300, false)]
    [InlineData(28000, false)]
    [InlineData(26400, true)]
    [InlineData(27000, true)]
    [InlineData(28100, true)]
    [InlineData(null, false)]
    public async Task WindowsBuildNoticeShowsOnlyForUnreviewedBuildsAtOrAbove26100(int? build, bool shown)
    {
        var json = """{"Client":{"Version":"3.1.0"},"Server":{"SessionManagerVersion":"3.1.0","Sessions":[]}}""";
        var model = new MainViewModel(
            new(new FakeRunner(_ => Task.FromResult(new CommandResult(0, json, "")))),
            new RecordingLogger(), LocalizationTests.English, new FakeRuntimePrerequisites(),
            readWindowsBuild: () => build);

        await model.DiscoverCommand.ExecuteAsync(null);

        Assert.Equal(shown, model.IsRuntimeVersionNoticeOpen);
        if (shown)
            Assert.Equal(
                $"PodWin has not been tested on Windows build {build}. You can keep using PodWin, but some features may behave differently. If something doesn't work as expected, check for a PodWin update.",
                model.RuntimeVersionNoticeMessage);
    }

    [Fact]
    public async Task WindowsBuildAndClientVersionNoticesShowTogetherAndClearOnRediscovery()
    {
        var newer = """{"Client":{"Version":"3.1.1"},"Server":{"SessionManagerVersion":"3.1.0","Sessions":[]}}""";
        var tested = """{"Client":{"Version":"3.1.0.0"},"Server":{"SessionManagerVersion":"3.1.0","Sessions":[]}}""";
        var responses = new Queue<CommandResult>([new(0, newer, ""), new(0, tested, "")]);
        int? build = 28100;
        var model = new MainViewModel(
            new(new FakeRunner(_ => Task.FromResult(responses.Dequeue()))),
            new RecordingLogger(), LocalizationTests.English, new FakeRuntimePrerequisites(),
            readWindowsBuild: () => build);

        await model.DiscoverCommand.ExecuteAsync(null);

        Assert.True(model.IsRuntimeVersionNoticeOpen);
        Assert.Contains("WSLc 3.1.1 is newer than 3.1.0", model.RuntimeVersionNoticeMessage);
        Assert.Contains("PodWin has not been tested on Windows build 28100.", model.RuntimeVersionNoticeMessage);

        build = 26300;
        await model.DiscoverCommand.ExecuteAsync(null);
        Assert.False(model.IsRuntimeVersionNoticeOpen);
        Assert.Empty(model.RuntimeVersionNoticeMessage);
    }

    [Fact]
    public async Task WindowsBuildNoticeAloneReplacesAClientNoticeOnRediscoveryAndOrderIsClientThenBuild()
    {
        var newer = """{"Client":{"Version":"3.1.1"},"Server":{"SessionManagerVersion":"3.1.0","Sessions":[]}}""";
        var older = """{"Client":{"Version":"3.0.5"},"Server":{"SessionManagerVersion":"3.0.5","Sessions":[]}}""";
        var responses = new Queue<CommandResult>([new(0, older, ""), new(0, newer, ""), new(0, newer, "")]);
        int? build = 28100;
        var model = new MainViewModel(
            new(new FakeRunner(_ => Task.FromResult(responses.Dequeue()))),
            new RecordingLogger(), LocalizationTests.English, new FakeRuntimePrerequisites(),
            readWindowsBuild: () => build);

        await model.DiscoverCommand.ExecuteAsync(null);
        Assert.True(model.IsRuntimeVersionNoticeOpen);
        Assert.StartsWith("PodWin has not been tested on Windows build 28100.", model.RuntimeVersionNoticeMessage);
        Assert.DoesNotContain("WSLc", model.RuntimeVersionNoticeMessage, StringComparison.Ordinal);

        build = 26300;
        await model.DiscoverCommand.ExecuteAsync(null);
        Assert.True(model.IsRuntimeVersionNoticeOpen);
        Assert.StartsWith("WSLc 3.1.1 is newer", model.RuntimeVersionNoticeMessage, StringComparison.Ordinal);
        Assert.DoesNotContain("Windows build", model.RuntimeVersionNoticeMessage, StringComparison.Ordinal);

        build = 28100;
        await model.DiscoverCommand.ExecuteAsync(null);
        var message = model.RuntimeVersionNoticeMessage;
        Assert.StartsWith("WSLc 3.1.1 is newer", message, StringComparison.Ordinal);
        Assert.Contains("Windows build 28100", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BelowFloorClientShowsUnsupportedWarningWithoutTheNotice()
    {
        var model = new MainViewModel(
            new(new FakeRunner(_ => Task.FromResult(new CommandResult(0,
                """{"Client":{"Version":"3.0.2"},"Server":{"SessionManagerVersion":"3.0.5","Sessions":[]}}""", "")))),
            new RecordingLogger(), LocalizationTests.English, new FakeRuntimePrerequisites());

        await model.DiscoverCommand.ExecuteAsync(null);

        Assert.Equal("WSLc version is not supported", model.Discovery.Title);
        Assert.False(model.Discovery.IsError);
        Assert.False(model.IsRuntimeVersionNoticeOpen);
    }

    [Theory]
    [InlineData(5, "")]
    [InlineData(0, "private malformed output")]
    public async Task FailedRediscoveryClearsOldStateAndNeverLogsRuntimePayloads(int exitCode, string output)
    {
        var responses = new Queue<CommandResult>(
            [new(0, discoveryJson, ""), new(exitCode, output, "private credentials or container output")]);
        var runner = new FakeRunner(_ => Task.FromResult(responses.Dequeue()));
        var logger = new RecordingLogger();
        var model = new MainViewModel(new WslcClient(runner), logger, LocalizationTests.English, new FakeRuntimePrerequisites());
        await model.DiscoverCommand.ExecuteAsync(null);
        Assert.NotNull(model.Environment);

        var failure = await Assert.ThrowsAnyAsync<Exception>(() => model.DiscoverCommand.ExecuteAsync(null));

        Assert.Null(model.Environment);
        Assert.True(model.Discovery.IsError);
        Assert.Equal("Retry discovery", model.Discovery.ActionLabel);
        Assert.Equal(exitCode == 0 ? "WSLc response could not be read" : "WSLc discovery failed",
            model.Discovery.Title);
        Assert.DoesNotContain("private", model.Discovery.Message);
        Assert.Equal(2, logger.Entries.Count);
        Assert.Equal((LogLevel.Warning, $"Runtime discovery failed. HResult={failure.HResult}.", (Exception?)null), logger.Entries[1]);
        Assert.False(model.DiscoverCommand.IsRunning);
        Assert.True(model.DiscoverCommand.CanExecute(null));
    }

    [Fact]
    public async Task DiscoveryExplainsThatPolicyTurnedWslContainersOffWithoutShowingRuntimeText()
    {
        // The wslc client fails before it lists anything when AllowWSLContainer is 0 and prints the code by name.
        const string stderr = "private policy text for contoso\r\nError code: WSLC_E_CONTAINER_DISABLED\r\n";
        var runner = new FakeRunner(_ => Task.FromResult(new CommandResult(1, "", stderr)));
        var logger = new RecordingLogger();
        var model = new MainViewModel(new WslcClient(runner), logger, LocalizationTests.English, new FakeRuntimePrerequisites());

        var failure = await Assert.ThrowsAsync<WslcCommandException>(() => model.DiscoverCommand.ExecuteAsync(null));

        Assert.Null(model.Environment);
        Assert.True(model.Discovery.IsError);
        Assert.Equal("WSL containers are turned off", model.Discovery.Title);
        Assert.Equal("Your organization has turned off WSL containers on this PC. Contact your administrator.",
            model.Discovery.Message);
        Assert.Equal("Retry discovery", model.Discovery.ActionLabel);
        var shown = model.Discovery.Title + model.Discovery.Message;
        Assert.DoesNotContain("WSLC_E_", shown);
        Assert.DoesNotContain("private", shown);
        Assert.DoesNotContain("contoso", shown);
        Assert.Equal((LogLevel.Warning, $"Runtime discovery failed. HResult={failure.HResult}.", (Exception?)null),
            Assert.Single(logger.Entries));
        Assert.Equal(["info", "--format", "json"], Assert.Single(runner.Calls));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CommandCancellationReachesRuntimeAndDoesNotReportFailureOrSuccess(bool throughShellBoundary)
    {
        var runner = new FakeRunner(async token =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return new CommandResult(0, discoveryJson, "");
        });
        var logger = new RecordingLogger();
        var model = new MainViewModel(new WslcClient(runner), logger, LocalizationTests.English, new FakeRuntimePrerequisites());
        var pending = throughShellBoundary
            ? OperationErrorBoundary.RunAsync(() => model.DiscoverCommand.ExecuteAsync(null),
                _ => Assert.Fail("Cancellation must not display a failure."))
            : model.DiscoverCommand.ExecuteAsync(null);
        Assert.True(model.DiscoverCommand.IsRunning);
        Assert.False(model.DiscoverCommand.CanExecute(null));
        Assert.Equal("Checking WSLc", model.Discovery.Title);
        Assert.Equal("Discovery is in progress. No session is being opened.", model.Discovery.Message);

        model.DiscoverCommand.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);

        Assert.Null(model.Environment);
        Assert.Empty(logger.Entries);
        Assert.False(model.DiscoverCommand.IsRunning);
        Assert.True(model.DiscoverCommand.CanExecute(null));
        Assert.Single(runner.Calls);
        Assert.Equal("Discovery canceled", model.Discovery.Title);
        Assert.Equal("Runtime readiness is unknown. Retry discovery when you are ready.", model.Discovery.Message);
        Assert.Equal("Retry discovery", model.Discovery.ActionLabel);
    }

    [Theory]
    [MemberData(nameof(DiscoveryFailures))]
    public async Task ShellBoundaryDisplaysSafeDiscoveryNoticeForEveryFailure(Exception failure)
    {
        var runner = new FakeRunner(_ => Task.FromException<CommandResult>(failure));
        var logger = new RecordingLogger();
        var model = new MainViewModel(new WslcClient(runner), logger, LocalizationTests.English, new FakeRuntimePrerequisites());
        var displayed = new List<DiscoveryNotice>();

        await OperationErrorBoundary.RunAsync(() => model.DiscoverCommand.ExecuteAsync(null),
            error =>
            {
                Assert.Same(failure, error);
                displayed.Add(OperationErrorBoundary.DiscoveryFailureNotice(model.Discovery, error, LocalizationTests.English));
            });

        var notice = Assert.Single(displayed);
        Assert.Equal(DiscoveryNotice.FromFailure(LocalizationTests.English, failure), notice);
        Assert.True(notice.IsError);
        Assert.Equal("Retry discovery", notice.ActionLabel);
        Assert.DoesNotContain("private runtime payload", notice.Title + notice.Message);
        Assert.Null(model.Environment);
        Assert.Equal((LogLevel.Warning, $"Runtime discovery failed. HResult={failure.HResult}.", (Exception?)null),
            Assert.Single(logger.Entries));
        Assert.False(model.DiscoverCommand.IsRunning);
        Assert.Equal(["info", "--format", "json"], Assert.Single(runner.Calls));
    }

    public static TheoryData<Exception> DiscoveryFailures => new()
    {
        new InvalidOperationException("private runtime payload"),
        new NotSupportedException("private runtime payload"),
        new IOException("private runtime payload"),
        new System.Text.Json.JsonException("private runtime payload"),
        new FormatException("private runtime payload"),
        new TimeoutException("private runtime payload"),
        new System.ComponentModel.Win32Exception(2, "private runtime payload"),
        new UnauthorizedAccessException("private runtime payload")
    };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ShellFailuresOutsideDiscoveryCommandDisplaySafeErrorInsteadOfCurrentNotice(bool afterCommand)
    {
        var runner = new FakeRunner(_ => Task.FromResult(new CommandResult(0, discoveryJson, "")));
        var logger = new RecordingLogger();
        var model = new MainViewModel(new WslcClient(runner), logger, LocalizationTests.English, new FakeRuntimePrerequisites());
        var failure = new InvalidOperationException("private runtime payload");
        var displayed = new List<DiscoveryNotice>();

        await OperationErrorBoundary.RunAsync(async () =>
        {
            if (afterCommand)
                await model.DiscoverCommand.ExecuteAsync(null);
            Assert.False(model.Discovery.IsError);
            throw failure;
        },
            error => displayed.Add(OperationErrorBoundary.DiscoveryFailureNotice(model.Discovery, error, LocalizationTests.English)));

        var notice = Assert.Single(displayed);
        Assert.Equal(DiscoveryNotice.FromFailure(LocalizationTests.English, failure), notice);
        Assert.True(notice.IsError);
        Assert.Equal("WSLc readiness is unknown", notice.Title);
        Assert.Equal("Retry discovery", notice.ActionLabel);
        Assert.DoesNotContain("private runtime payload", notice.Title + notice.Message);
        Assert.Equal(afterCommand ? "Choose an existing session" : "Discovery only", model.Discovery.Title);
        Assert.Equal(afterCommand ? 1 : 0, runner.Calls.Count);
        if (afterCommand)
            Assert.Equal((LogLevel.Information, "Runtime discovery completed.", (Exception?)null),
                Assert.Single(logger.Entries));
        else
            Assert.Empty(logger.Entries);
    }

    [Fact]
    public async Task MissingExecutableCanBeRetriedWithoutOpeningASession()
    {
        var attempts = 0;
        var runner = new FakeRunner(_ => ++attempts == 1
            ? Task.FromException<CommandResult>(new System.ComponentModel.Win32Exception(2, "private path"))
            : Task.FromResult(new CommandResult(0, discoveryJson, "")));
        var model = new MainViewModel(new WslcClient(runner), new RecordingLogger(), LocalizationTests.English, new FakeRuntimePrerequisites());
        await Assert.ThrowsAsync<System.ComponentModel.Win32Exception>(() => model.DiscoverCommand.ExecuteAsync(null));
        Assert.Null(model.Environment);
        Assert.Equal("WSLc executable not found", model.Discovery.Title);
        Assert.Equal("Retry discovery", model.Discovery.ActionLabel);

        await model.DiscoverCommand.ExecuteAsync(null);

        Assert.NotNull(model.Environment);
        Assert.Equal("Choose an existing session", model.Discovery.Title);
        Assert.False(model.Discovery.IsError);
        Assert.Equal("Retry discovery", model.Discovery.ActionLabel);
        Assert.Equal(2, runner.Calls.Count);
        Assert.All(runner.Calls, arguments => Assert.Equal(["info", "--format", "json"], arguments));
    }

    private sealed class FakeRunner(Func<CancellationToken, Task<CommandResult>> run) : ICommandRunner
    {
        public List<string[]> Calls { get; } = [];

        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            Calls.Add(arguments.ToArray());
            return run(cancellationToken);
        }
    }

    private sealed class RecordingLogger : ILogger<MainViewModel>
    {
        public List<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception), exception));
    }

    private sealed class ForbiddenSdkProbe : ISdkPrerequisiteProbe
    {
        public Task<SdkPrerequisiteSnapshot> ReadAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Store CLI discovery must not activate the SDK.");
    }
}

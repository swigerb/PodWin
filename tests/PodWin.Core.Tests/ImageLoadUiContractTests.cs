using System.Text.RegularExpressions;
using System.Xml.Linq;
using PodWin.Core;
using PodWin.Core.Archives;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ImageLoadUiContractTests
{
    private static readonly string[] placeholders = ["{0}", "{1}", "{2}"];
    private static readonly string[] locales = ["en-US", "de-DE", "es-ES", "fr-FR", "ja-JP"];

    private static ImageLoadViewModel Create() => new(new ResourceStrings(key => Strings("en-US")[key]));

    private static Dictionary<string, string> Strings(string locale) =>
        XDocument.Load(Path.Combine(SourceTree.Root(), "src", "PodWin.App", "Strings", locale, "Resources.resw"))
            .Root!.Elements("data")
            .ToDictionary(d => (string)d.Attribute("name")!, d => (string)d.Element("value")!, StringComparer.Ordinal);

    private static string Flat(string text) => Regex.Replace(text, @"\s+", " ");

    private static string Read(params string[] segments) =>
        File.ReadAllText(Path.Combine([SourceTree.Root(), .. segments]));

    private static ImageLoadResult Result(
        ImageLoadOutcome outcome,
        ImageLoadRefusal refusal = ImageLoadRefusal.None,
        ArchiveStageFailure failure = ArchiveStageFailure.None,
        ArchiveCleanupState cleanup = ArchiveCleanupState.Succeeded,
        int? hresult = null) =>
        new(outcome, refusal, failure, hresult, new ArchiveCleanupResult(cleanup));

    [Theory]
    [InlineData("en-US", "Refresh inventory")]
    [InlineData("de-DE", "Aktualisieren Sie das Inventar")]
    [InlineData("es-ES", "Actualice el inventario")]
    [InlineData("fr-FR", "Actualisez l’inventaire")]
    [InlineData("ja-JP", "インベントリを更新してください")]
    public void FailedAndCanceledDoNotTellTheUserToRefreshWhileTheViewModelRefreshes(string locale, string instruction)
    {
        var strings = Strings(locale);
        foreach (var key in new[] { "ImageLoadFailed", "ImageLoadCanceled" })
            Assert.DoesNotContain(instruction, strings[key], StringComparison.Ordinal);
        Assert.Contains("{0}", strings["ImageLoadFailed"], StringComparison.Ordinal);
    }

    [Fact]
    public void ConfirmationNamesFileSizeAndSession()
    {
        var text = Create().ConfirmationMessage(
            new ImageArchivePick(@"C:\x\base.tar", "base.tar", 3L * 1024 * 1024), new RuntimeSession(7, "PodWin-Alpha"));

        Assert.Contains("\"base.tar\"", text, StringComparison.Ordinal);
        Assert.Contains("(3 MB)", text, StringComparison.Ordinal);
        Assert.Contains("\"PodWin-Alpha\"", text, StringComparison.Ordinal);
        Assert.DoesNotContain("{", text, StringComparison.Ordinal);
    }

    [Fact]
    public void LoadOpenTooltipUsesLocalizedPlainKeysInEveryShippedLocale()
    {
        var source = Read("src", "PodWin.App", "ImageRowText.cs");
        Assert.Contains("ownerRunning ? \"ImagesLoadOpenAvailableTooltip\" : \"EnvironmentCapabilityReasonOwner\"",
            source, StringComparison.Ordinal);
        foreach (var locale in locales)
        {
            var strings = Strings(locale);
            Assert.False(string.IsNullOrWhiteSpace(strings["ImagesLoadOpenAvailableTooltip"]));
            Assert.False(string.IsNullOrWhiteSpace(strings["EnvironmentCapabilityReasonOwner"]));
        }
    }

    public static TheoryData<ArchiveStageFailure> StageFailures() =>
        new(Enum.GetValues<ArchiveStageFailure>().Where(f => f != ArchiveStageFailure.None));

    [Theory]
    [MemberData(nameof(StageFailures))]
    public void FailureKeysMapEveryStageFailureAndRefusal(ArchiveStageFailure failure)
    {
        var expected = failure switch
        {
            ArchiveStageFailure.Missing or ArchiveStageFailure.AccessDenied or ArchiveStageFailure.SharingViolation
                => "ImageLoadSourceUnreadable",
            ArchiveStageFailure.InvalidPath or ArchiveStageFailure.ReparsePoint or ArchiveStageFailure.NotFile
                or ArchiveStageFailure.NotDisk => "ImageLoadSourceRejected",
            ArchiveStageFailure.TooLarge => "ImageLoadTooLarge",
            ArchiveStageFailure.UnsupportedFormat => "ImageLoadUnsupportedFormat",
            ArchiveStageFailure.Canceled => "ImageLoadCanceledBeforeDispatch",
            _ => "ImageLoadFailed",
        };
        Assert.Equal(expected, ImageLoadViewModel.FailureMessageKey(
            Result(ImageLoadOutcome.Failed, failure: failure)));
        Assert.Equal("ImageLoadRefusedBusy", ImageLoadViewModel.FailureMessageKey(
            Result(ImageLoadOutcome.Refused, ImageLoadRefusal.OwnerBusy)));
        Assert.Equal("ImageLoadRefusedStale", ImageLoadViewModel.FailureMessageKey(
            Result(ImageLoadOutcome.Refused, ImageLoadRefusal.StalePlan)));
        Assert.Equal("ImageLoadUnavailable", ImageLoadViewModel.FailureMessageKey(
            Result(ImageLoadOutcome.Refused, ImageLoadRefusal.Unavailable)));
    }

    [Theory]
    [InlineData(ImageLoadOutcome.Succeeded, ImageLoadViewOutcome.Succeeded)]
    [InlineData(ImageLoadOutcome.Failed, ImageLoadViewOutcome.Failed)]
    [InlineData(ImageLoadOutcome.Canceled, ImageLoadViewOutcome.Canceled)]
    [InlineData(ImageLoadOutcome.Refused, ImageLoadViewOutcome.Failed)]
    public async Task CleanupFailureOpensBoundWarningWithoutChangingOutcome(
        ImageLoadOutcome outcome, ImageLoadViewOutcome expected)
    {
        var model = Create();
        var boundWarning = model.CleanupWarningVisible;
        model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is null or "" or nameof(model.CleanupWarningVisible))
                boundWarning = model.CleanupWarningVisible;
        };
        var refusal = outcome == ImageLoadOutcome.Refused ? ImageLoadRefusal.StalePlan : ImageLoadRefusal.None;
        await model.RunAsync((_, _) => Task.FromResult(Result(outcome, refusal, cleanup: ArchiveCleanupState.Failed)), default);

        Assert.Equal(expected, model.Outcome);
        Assert.True(boundWarning);
        model.DismissOutcome();
        Assert.False(boundWarning);
    }

    [Fact]
    public async Task LateProgressAndCancelDoNotChangeSettledLoadOutcome()
    {
        var model = Create();
        await model.RunAsync((_, _) => Task.FromResult(Result(ImageLoadOutcome.Succeeded)), default);

        // A later inventory refresh is a separate operation; progress sampling and cancel must not rewrite the result.
        model.UpdateProgress();
        model.CancelCommand.Execute(null);

        Assert.Equal(ImageLoadViewOutcome.Succeeded, model.Outcome);
        Assert.Equal(Strings("en-US")["ImageLoadSucceeded"], model.Status);
    }

    [Fact]
    public async Task UnexpectedLoadFailureShowsOnlyLocalizedTextAndHResult()
    {
        var model = Create();
        var error = new IOException("private archive details", unchecked((int)0x80070005));
        await model.RunAsync((_, _) => throw error, default);

        Assert.Equal(ImageLoadViewOutcome.Failed, model.Outcome);
        Assert.Equal(string.Format(System.Globalization.CultureInfo.CurrentCulture,
            Strings("en-US")["ImageLoadFailed"], "0x80070005"), model.Status);
    }

    [Fact]
    public async Task LifetimeCancellationPropagatesAfterUpdatingStatus()
    {
        using var lifetime = new CancellationTokenSource();
        var model = Create();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => model.RunAsync((_, token) =>
        {
            lifetime.Cancel();
            return Task.FromCanceled<ImageLoadResult>(token);
        }, lifetime.Token));
        Assert.Equal(ImageLoadViewOutcome.Canceled, model.Outcome);
        Assert.True(model.IsIdle);
    }

    [Fact]
    public async Task CancelCommandOnlyEnabledWhileLoading()
    {
        var model = Create();
        Assert.False(model.CanCancel);
        var gate = new TaskCompletionSource<ImageLoadResult>();
        CancellationToken seen = default;
        var run = model.RunAsync((_, token) => { seen = token; return gate.Task; }, default);

        Assert.True(model.CanCancel);
        model.CancelCommand.Execute(null);
        Assert.False(model.CanCancel);
        Assert.True(seen.IsCancellationRequested);

        gate.SetResult(Result(ImageLoadOutcome.Canceled));
        await run;
        Assert.False(model.CanCancel);
        Assert.Equal(ImageLoadViewOutcome.Canceled, model.Outcome);
    }

    [Fact]
    public async Task CancelingStatusStaysUntilTheOperationSettles()
    {
        var model = Create();
        var gate = new TaskCompletionSource<ImageLoadResult>();
        IProgress<ImageLoadProgress>? reporter = null;
        var run = model.RunAsync((progress, _) => { reporter = progress; return gate.Task; }, default);
        model.CancelCommand.Execute(null);
        Assert.NotNull(reporter);
        reporter.Report(new(ImageLoadPhase.Loading, 1024, 1024, null));
        model.UpdateProgress();
        Assert.True(model.IsLoading);
        Assert.Equal(Strings("en-US")["ImageLoadCanceling"], model.Status);
        gate.SetResult(Result(ImageLoadOutcome.Canceled) with { Dispatched = true });
        await run;
        Assert.Equal(Strings("en-US")["ImageLoadCanceled"], model.Status);
    }

    [Fact]
    public async Task StagingCancellationDoesNotSuggestAnImageWasAdded()
    {
        var model = Create();
        await model.RunAsync((_, _) => Task.FromResult(
            Result(ImageLoadOutcome.Canceled, failure: ArchiveStageFailure.Canceled)), default);
        Assert.False(model.DispatchSettled);
        Assert.Equal(Strings("en-US")["ImageLoadCanceledBeforeDispatch"], model.Status);
        Assert.DoesNotContain("added", model.Status, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void RefusalReplacesInventoryStatusUntilDisconnect()
    {
        var images = new ImagesViewModel(LocalizationTests.English);
        images.Apply([new ImageSummary("id", "example/web", "latest", "2 MB")]);
        Assert.True(images.IsToolbarStatusVisible);
        images.Load.ShowRefusal(images.Load.TooLargeMessage);
        Assert.Equal(Strings("en-US")["ImageLoadTooLarge"], images.Load.Status);
        Assert.True(images.Load.IsOutcomeBannerVisible);
        Assert.False(images.IsToolbarStatusVisible);
        images.Apply(null);
        Assert.False(images.Load.IsActivityVisible);
    }

    [Fact]
    public void ImagesPageLoadEntryCollapsedWhenGateOff()
    {
        var xaml = Flat(Read("src", "PodWin.App", "ImagesPage.xaml"));
        Assert.Contains(
            "<Button Grid.Column=\"4\" x:Name=\"ImagesLoadOpenButton\" x:Uid=\"ImagesLoadOpenButton\" VerticalAlignment=\"Center\" " +
            "IsEnabled=\"{x:Bind local:ImagesPage.Both(ViewModel.CanRefresh, ViewModel.Load.IsIdle), Mode=OneWay}\" " +
            "Visibility=\"{x:Bind local:ImagesPage.ImagePullOpenVisibility(ViewModel.IsImageLoadAvailable, ViewModel.EmptyStateAction), Mode=OneWay}\" " +
            "ToolTipService.ToolTip=\"{x:Bind local:ImageRowText.LoadOpenTooltip(ViewModel.Pull.IsOwnerRunning), Mode=OneWay}\" " +
            "AutomationProperties.HelpText=\"{x:Bind local:ImageRowText.LoadOpenTooltip(ViewModel.Pull.IsOwnerRunning), Mode=OneWay}\" " +
            "AutomationProperties.AutomationId=\"ImagesLoadOpenButton\" Click=\"Load_Click\" />",
            xaml, StringComparison.Ordinal);
        Assert.Contains(
            "ShowsImageLoad = pages.ChannelCapabilities.ShowsImageLoad;",
            Read("src", "PodWin.App", "ImagesPage.xaml.cs"), StringComparison.Ordinal);
        Assert.Contains(
            "private async void Load_Click(object sender, RoutedEventArgs e) { if (!ShowsImageLoad || !ViewModel.IsImageLoadAvailable) return;",
            Flat(Read("src", "PodWin.App", "ImagesPage.xaml.cs")), StringComparison.Ordinal);
        var shell = Flat(Read("src", "PodWin.App", "MainWindow.xaml.cs"));
        Assert.Contains("viewModel.Images.IsImageLoadAvailable = ImageLoadAvailable();", shell, StringComparison.Ordinal);
        Assert.Contains("return channelCapabilities.ShowsImageLoad && " +
            "RuntimeCapabilities.Evaluate(ContainerCapabilityContext(), RuntimeOperation.LoadImage).IsAvailable;",
            shell, StringComparison.Ordinal);
    }

    [Fact]
    public void ConsentDialogDefaultsToClose()
    {
        var source = Flat(Read("src", "PodWin.App", "MainWindow.xaml.cs"));
        Assert.Contains(
            "Content = model.ConfirmationMessage(pick, target), PrimaryButtonText = model.ConfirmButton, " +
            "CloseButtonText = model.CancelButton, DefaultButton = ContentDialogButton.Close };",
            source, StringComparison.Ordinal);
    }

    [Fact]
    public void LoadRereadsLifecycleAfterConsent()
    {
        var source = Flat(Assert.Single(Regex.Matches(Read("src", "PodWin.App", "MainWindow.xaml.cs"),
            @"(?ms)^    private async Task LoadImageAsync\(\).*?^    \}")).Value);
        string[] steps =
        [
            "if (!ImageLoadAvailable() || imageLoadStaging is null || picker is null) return;",
            "var lifecycle = ownedSession.Lifecycle; " +
            "if (lifecycle?.State != SessionState.Running || lifecycle.Target != connectedSession) " +
            "{ model.ShowRefusal(model.UnavailableMessage); return; }",
            "var target = lifecycle.Target;",
            "if (await picker.PickAsync(token) is not { } pick) return;",
            "if (pick.Length <= 0) { model.ShowRefusal(strings.GetString(\"ImageLoadSourceRejected\")); return; }",
            "if (pick.Length > ImageLoadLimits.MaximumArchiveBytes) { model.ShowRefusal(model.TooLargeMessage); return; }",
            "var dialog = new ContentDialog",
            "if (await ContentDialogPresenter.ShowAsync(dialog, token) != ContentDialogResult.Primary) return; " +
            "token.ThrowIfCancellationRequested();",
            "if (ownedSession.Lifecycle is not { State: SessionState.Running } confirmed || " +
            "!ReferenceEquals(confirmed, lifecycle) || confirmed.Target != target || target != connectedSession || !ImageLoadAvailable()) " +
            "{ model.ShowRefusal(model.StaleMessage); return; }",
            "var before = viewModel.Containers.InventoryState == ContainerInventoryState.Ready ? inventory : null;",
            "await model.RunAsync((progress, cancellation) => ownedSession.LoadImageAsync(request, request, target, imageLoadStaging, progress, cancellation), token); " +
            "if (!model.DispatchSettled || connectedSession != target || !ReferenceEquals(confirmed, ownedSession.Lifecycle)) return; " +
            "viewModel.Containers.Invalidate(InventoryStaleReason.ImageLoad);",
            "await RefreshAfterLoadAsync(model, confirmed, target, before, token); }, validation: false);"
        ];
        AssertInOrder(source, steps);
        Assert.Equal(Strings("en-US")["ImageLoadRefusedStale"], Create().StaleMessage);
        Assert.Equal(Strings("en-US")["ImageLoadUnavailable"], Create().UnavailableMessage);
    }

    [Fact]
    public void RealPickerIsExcludedFromNativeSmoke()
    {
        var lines = Read("src", "PodWin.App", "PodWin.App.csproj").ReplaceLineEndings("\n").Split('\n')
            .Select(l => l.Trim()).ToList();
        var index = lines.IndexOf("<Compile Remove=\"WindowImageArchivePicker.cs\" />");
        Assert.True(index >= 0, "The real picker must be removed from the NativeSmoke compile set.");
        Assert.Contains("NativeSmoke", string.Join('\n', lines.Take(index).TakeLast(6)), StringComparison.Ordinal);
        var picker = Read("src", "PodWin.App", "WindowImageArchivePicker.cs");
        AssertInOrder(picker, ["new FileOpenPicker(windowId())", "picker.FileTypeFilter.Add(\".tar\");",
            "await picker.PickSingleFileAsync()", "if (string.IsNullOrEmpty(result?.Path))",
            "if (!StoreImageLoadStaging.IsLocalTarPath(result.Path))", "new FileInfo(result.Path)"]);
    }

    [Fact]
    public void EveryImageLoadKeyHasTextInEveryLocale()
    {
        var english = Strings("en-US").Keys.Where(k => k.StartsWith("ImageLoad", StringComparison.Ordinal) ||
            k.StartsWith("ImagesLoad", StringComparison.Ordinal) ||
            k is "ImagesStaleAfterLoad" or "ShellSnapshotStaleAfterLoad" or "ContainersStaleSnapshotAfterLoad").ToArray();
        Assert.NotEmpty(english);
        foreach (var locale in locales)
        {
            var table = Strings(locale);
            foreach (var key in english)
                Assert.True(table.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value),
                    $"{locale} lacks text for {key}.");
        }
        foreach (var locale in locales)
            Assert.All(placeholders, p =>
                Assert.Contains(p, Strings(locale)["ImageLoadConfirmMessage"], StringComparison.Ordinal));
    }

    [Fact]
    public void NativeSmokeImageLoadJourneyIsPinned()
    {
        var script = HarnessSource.ReadSource().ReplaceLineEndings("\n");
        Assert.Contains("[switch] $ImageLoad,", script, StringComparison.Ordinal);
        Assert.Contains(
            "if ($resolvedScenario -eq 'ImageLoad') { $startInfo.Arguments = '--native-smoke-image-load' }",
            script, StringComparison.Ordinal);
        Assert.Contains(
            "if ($resolvedScenario -eq 'ImageLoad') {\n        $phase = 'owned image load journey'\n        Assert-ImageLoadJourney\n        return\n    }",
            script, StringComparison.Ordinal);
        var body = Regex.Match(script, @"(?ms)^function Assert-ImageLoadJourney\b.*?^}").Value;
        Assert.NotEmpty(body);
        string[] steps =
        [
            "Wait-ForUi { By-Id 'ImagesEmptyStateTitle' }",
            "Open-ImageLoadConsent 'smoke-load-ok.tar'\n    Invoke-Button 'CloseButton'",
            "Open-ImageLoadConsent 'smoke-load-fail.tar'\n    Invoke-Button 'PrimaryButton'",
            "Open-ImageLoadConsent 'smoke-load-cancel.tar'\n    Invoke-Button 'PrimaryButton'",
            "Invoke-Button 'ImageLoadCancel'",
            "Open-ImageLoadConsent 'smoke-load-ok.tar'\n    Invoke-Button 'PrimaryButton'",
            "(Get-ExpectedUiText (Get-ResourceValue 'ImageLoadSucceeded')) + ' ' +",
            "(Get-ResourceValue 'ImageLoadRefreshedChanged')) -f 1)",
            "Assert-ImageLoadTraceDelta 'owned:images' $imageReads 1 'successful load refresh'",
            "$repository = 'example.invalid/podwin/pulled'",
            "$imageList = Assert-InventoryViewport 'ImageInventory'",
            "$element = By-Name $repository",
            "Assert-VisibleBounds $row $imageList.Current.BoundingRectangle 'loaded image row'",
            "Open-ImageLoadConsent 'smoke-load-readfail.tar'\n    Invoke-Button 'PrimaryButton'",
            "(Get-ResourceValue 'ImageLoadRefreshFailed')",
            "Assert-ImageLoadTraceDelta 'owned:images-fail' 0 1 'read-failure load'",
        ];
        AssertInOrder(body, steps);
        Assert.Equal(5, Regex.Count(body, @"Assert-ImageLoadTraceDelta 'owned:image-load-cleanup'"));
        Assert.DoesNotContain("Invoke-Button 'ImagesRefreshButton'", body, StringComparison.Ordinal);
    }

    private static void AssertInOrder(string body, string[] steps)
    {
        var position = -1;
        foreach (var step in steps)
        {
            var next = body.IndexOf(step, position + 1, StringComparison.Ordinal);
            Assert.True(next > position, $"Missing or misordered step: {step}");
            position = next;
        }
    }

    [Fact]
    public void WorkflowRunsImageLoadBeforeContainerRun()
    {
        var workflow = Read(".github", "workflows", "build-and-test.yml").ReplaceLineEndings("\n");
        Assert.Contains("'-SandboxDestinations'\n              '-ImageLoad'\n              '-ContainerRun'", workflow, StringComparison.Ordinal);
        Assert.Equal(1, Regex.Count(workflow, "'-ImageLoad'"));
    }
}

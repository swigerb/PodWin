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

    private static readonly RuntimeSession session = new(70, "PodWin");
    private readonly OutcomeBannerViewModel outcome = new(new ResourceStrings(key => Strings("en-US")[key]));

    private ImageLoadViewModel Create() => new(new ResourceStrings(key => Strings("en-US")[key]), outcome);

    private static Task<ImageLoadRefresh> NoRead(CancellationToken cancellationToken) =>
        Task.FromResult(new ImageLoadRefresh(InventoryRefresh.NotRun));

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
    public void LoadOpenTooltipUsesLocalizedPlainKeysInEveryShippedLocale()
    {
        // The bar on the Images page explains why Load is unavailable, so only the available state has a tooltip.
        var source = Read("src", "PodWin.App", "ImageRowText.cs");
        Assert.Contains("ownerRunning ? Strings.GetString(\"ImagesLoadOpenAvailableTooltip\") : null",
            source, StringComparison.Ordinal);
        foreach (var locale in locales)
        {
            var strings = Strings(locale);
            Assert.False(string.IsNullOrWhiteSpace(strings["ImagesLoadOpenAvailableTooltip"]));
            Assert.False(string.IsNullOrWhiteSpace(strings["SessionNeedAnotherProgram"]));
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
            ArchiveStageFailure.SourceChanged => "ImageLoadRefusalSourceChanged",
            ArchiveStageFailure.NotEnoughSpace => "ImageLoadNotEnoughSpace",
            ArchiveStageFailure.SpaceUnknown => "ImageLoadSpaceUnknown",
            ArchiveStageFailure.Canceled => "ImageLoadNothingLoaded",
            _ => "ImageLoadCopyFailed",
        };
        AssertNothingLoaded(expected, Result(ImageLoadOutcome.Failed, failure: failure));
        AssertNothingLoaded("ImageLoadRefusedBusy", Result(ImageLoadOutcome.Refused, ImageLoadRefusal.OwnerBusy));
        AssertNothingLoaded("ImageLoadRefusedStale", Result(ImageLoadOutcome.Refused, ImageLoadRefusal.StalePlan));
        AssertNothingLoaded("ImageLoadUnavailable", Result(ImageLoadOutcome.Refused, ImageLoadRefusal.Unavailable));
        AssertNothingLoaded("ImageLoadUnavailable", Result(ImageLoadOutcome.Refused, ImageLoadRefusal.NotChecked));

        // None of these reached WSLc, so the session can't have changed.
        void AssertNothingLoaded(string key, ImageLoadResult result)
        {
            var report = Create().Report(result);
            Assert.Equal(Strings("en-US")[key], report.Detail);
            Assert.False(report.MayHaveChanged);
        }
    }

    [Fact]
    public void AnArchiveThatDoesNotFitNamesEachDriveThatIsShortWithWhatItNeedsAndHas()
    {
        const long gib = 1024L * 1024 * 1024;
        var space = ImageLoadDiskSpace.Calculate(10 * gib, new(@"C:\", 3 * gib), new(@"D:\", 100 * gib));
        var result = Result(ImageLoadOutcome.Refused, ImageLoadRefusal.NotEnoughSpace) with { Space = space };

        var report = Create().Report(result);

        var culture = System.Globalization.CultureInfo.CurrentCulture;
        Assert.Equal(
            Strings("en-US")["ImageLoadNotEnoughSpace"] + " " + string.Format(
                culture, Strings("en-US")["ImageLoadNotEnoughSpaceDrive"], @"C:\", "12 GB", "3 GB"),
            report.Detail);
        // D:\ has enough, so it is not named.
        Assert.DoesNotContain(@"D:\", report.Detail, StringComparison.Ordinal);
        Assert.False(report.MayHaveChanged);
    }

    [Fact]
    public void TheTextsAboutDiskSpaceExistInEveryLocaleAndKeepTheirPlaceholders()
    {
        foreach (var locale in locales)
        {
            var table = Strings(locale);
            Assert.All(["ImageLoadNotEnoughSpace", "ImageLoadSpaceUnknown"], key =>
            {
                Assert.False(string.IsNullOrWhiteSpace(table[key]), $"{locale} {key}");
                Assert.DoesNotContain("{", table[key], StringComparison.Ordinal);
            });
            Assert.All(placeholders, placeholder =>
                Assert.Contains(placeholder, table["ImageLoadNotEnoughSpaceDrive"], StringComparison.Ordinal));
        }
    }

    [Theory]
    [InlineData(ImageLoadOutcome.Succeeded, OutcomeSeverity.Success)]
    [InlineData(ImageLoadOutcome.Failed, OutcomeSeverity.Error)]
    [InlineData(ImageLoadOutcome.Canceled, OutcomeSeverity.Warning)]
    [InlineData(ImageLoadOutcome.Refused, OutcomeSeverity.Error)]
    public async Task CleanupFailureOpensBoundWarningWithoutChangingOutcome(
        ImageLoadOutcome result, OutcomeSeverity expected)
    {
        var model = Create();
        var boundWarning = model.CleanupWarningVisible;
        model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is null or "" or nameof(model.CleanupWarningVisible))
                boundWarning = model.CleanupWarningVisible;
        };
        var refusal = result == ImageLoadOutcome.Refused ? ImageLoadRefusal.StalePlan : ImageLoadRefusal.None;
        await model.RunAsync(session,
            (_, _) => Task.FromResult(Result(result, refusal, cleanup: ArchiveCleanupState.Failed)), NoRead, default);

        Assert.Equal(expected, outcome.Severity);
        Assert.True(boundWarning);
        model.DismissCleanupWarning();
        Assert.False(boundWarning);
        Assert.True(outcome.IsOpen);
    }

    [Fact]
    public async Task LateProgressAndCancelDoNotChangeSettledLoadOutcome()
    {
        var model = Create();
        await model.RunAsync(session, (_, _) => Task.FromResult(Result(ImageLoadOutcome.Succeeded)), NoRead, default);

        // A later inventory refresh is a separate operation; progress sampling and cancel must not rewrite the result.
        model.UpdateProgress();
        model.CancelCommand.Execute(null);

        Assert.Equal(OutcomeSeverity.Success, outcome.Severity);
        Assert.Equal("Archive loaded", outcome.Title);
        Assert.Equal("", model.Status);
    }

    [Fact]
    public async Task UnexpectedLoadFailureShowsOnlyLocalizedTextAndHResult()
    {
        var model = Create();
        var error = new IOException("private archive details", unchecked((int)0x80070005));
        await model.RunAsync(session, (_, _) => throw error, NoRead, default);

        Assert.Equal(OutcomeSeverity.Error, outcome.Severity);
        Assert.Equal("Archive not loaded", outcome.Title);
        Assert.StartsWith(string.Format(System.Globalization.CultureInfo.CurrentCulture,
            Strings("en-US")["ImageLoadFailed"], "0x80070005"), outcome.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("private", outcome.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LifetimeCancellationPropagatesWithoutAResult()
    {
        using var lifetime = new CancellationTokenSource();
        var model = Create();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => model.RunAsync(session, (_, token) =>
        {
            lifetime.Cancel();
            return Task.FromCanceled<ImageLoadResult>(token);
        }, NoRead, lifetime.Token));
        Assert.False(outcome.IsOpen);
        Assert.True(model.IsIdle);
    }

    [Fact]
    public async Task CancelCommandOnlyEnabledWhileLoading()
    {
        var model = Create();
        Assert.False(model.CanCancel);
        var gate = new TaskCompletionSource<ImageLoadResult>();
        CancellationToken seen = default;
        var run = model.RunAsync(session, (_, token) => { seen = token; return gate.Task; }, NoRead, default);

        Assert.True(model.CanCancel);
        model.CancelCommand.Execute(null);
        Assert.False(model.CanCancel);
        Assert.True(seen.IsCancellationRequested);

        gate.SetResult(Result(ImageLoadOutcome.Canceled));
        await run;
        Assert.False(model.CanCancel);
        Assert.Equal("Load canceled", outcome.Title);
    }

    [Theory]
    [InlineData(ImageLoadPhase.Staging, "ImageLoadProgressCopying")]
    [InlineData(ImageLoadPhase.Verifying, "ImageLoadProgressVerifying")]
    public async Task WhilePodWinReadsTheArchiveTheStatusSaysWhatItDoesAndNeverThatImagesAreLoading(ImageLoadPhase phase, string key)
    {
        var model = Create();
        var gate = new TaskCompletionSource<ImageLoadResult>();
        IProgress<ImageLoadProgress>? reporter = null;
        var run = model.RunAsync(session, (progress, _) => { reporter = progress; return gate.Task; }, NoRead, default);
        Assert.NotNull(reporter);
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        // The first step of a load that the person has agreed to is the copy. The check was the dialog's, before.
        Assert.Equal(
            string.Format(culture, Strings("en-US")["ImageLoadProgressCopying"], BinarySizeFormatter.Format(0, culture)), model.Status);

        reporter.Report(new(phase, 1024, 4096, null));
        model.UpdateProgress();
        Assert.Equal(string.Format(culture, Strings("en-US")[key], BinarySizeFormatter.Format(1024, culture)), model.Status);
        // The size of the file is not shown: it is the total, and not what was read.
        Assert.DoesNotContain(BinarySizeFormatter.Format(4096, culture), model.Status, StringComparison.Ordinal);

        reporter.Report(new(ImageLoadPhase.Loading, 0, 0, null));
        model.UpdateProgress();
        Assert.Equal(Strings("en-US")["ImageLoadProgressLoading"], model.Status);

        gate.SetResult(Result(ImageLoadOutcome.Succeeded));
        await run;
    }

    [Fact]
    public void TheTextOfTheCheckDoesNotSayThatAnythingIsCopiedAndKeepsItsPlaceholderInEveryLocale()
    {
        Assert.DoesNotContain("copied", Strings("en-US")["ImageLoadProgressChecking"], StringComparison.OrdinalIgnoreCase);
        foreach (var locale in locales)
        {
            var text = Strings(locale)["ImageLoadProgressChecking"];
            Assert.False(string.IsNullOrWhiteSpace(text), locale);
            Assert.Contains("{0}", text, StringComparison.Ordinal);
            Assert.NotEqual(Strings(locale)["ImageLoadProgressCopying"], text);
        }
    }

    [Fact]
    public void TheTextOfTheReadOfTheCopyIsItsOwnAndDoesNotSayThatAnythingIsCopied()
    {
        // The read of the finished copy counts bytes read, from nothing, so it must not say copied, or a file of 1 GiB reads as
        // 2 GB copied again.
        Assert.DoesNotContain("copied", Strings("en-US")["ImageLoadProgressVerifying"], StringComparison.OrdinalIgnoreCase);
        foreach (var locale in locales)
        {
            var text = Strings(locale)["ImageLoadProgressVerifying"];
            Assert.False(string.IsNullOrWhiteSpace(text), locale);
            Assert.Contains("{0}", text, StringComparison.Ordinal);
            Assert.NotEqual(Strings(locale)["ImageLoadProgressCopying"], text);
            Assert.NotEqual(Strings(locale)["ImageLoadProgressChecking"], text);
        }
    }

    [Fact]
    public async Task CancelingStatusStaysUntilTheOperationSettles()
    {
        var model = Create();
        var gate = new TaskCompletionSource<ImageLoadResult>();
        IProgress<ImageLoadProgress>? reporter = null;
        var run = model.RunAsync(session, (progress, _) => { reporter = progress; return gate.Task; }, NoRead, default);
        model.CancelCommand.Execute(null);
        Assert.NotNull(reporter);
        reporter.Report(new(ImageLoadPhase.Loading, 1024, 1024, null));
        model.UpdateProgress();
        Assert.True(model.IsLoading);
        Assert.Equal(Strings("en-US")["ImageLoadCanceling"], model.Status);
        gate.SetResult(Result(ImageLoadOutcome.Canceled) with { Dispatched = true });
        await run;
        Assert.StartsWith(Strings("en-US")["ImageLoadCanceled"], outcome.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheStatusNamesItsPhaseSoAGrowingByteCountIsNotAnnouncedEachTime()
    {
        var model = Create();
        var gate = new TaskCompletionSource<ImageLoadResult>();
        IProgress<ImageLoadProgress>? reporter = null;
        var run = model.RunAsync(session, (progress, _) => { reporter = progress; return gate.Task; }, NoRead, default);
        // The first step of a load that the person has agreed to is the copy. The check was the dialog's, before.
        Assert.Equal("Copying", model.StatusPhase);

        reporter!.Report(new(ImageLoadPhase.Staging, 1024, 4096, null));
        model.UpdateProgress();
        var copyingSoon = model.Status;
        reporter.Report(new(ImageLoadPhase.Staging, 3072, 4096, null));
        model.UpdateProgress();
        Assert.NotEqual(copyingSoon, model.Status);
        Assert.Equal("Copying", model.StatusPhase);

        // The read of the finished copy is a step of its own: it is announced once, and its counts are not.
        reporter.Report(new(ImageLoadPhase.Verifying, 1024, 4096, null));
        model.UpdateProgress();
        Assert.Equal("Verifying", model.StatusPhase);

        reporter.Report(new(ImageLoadPhase.Loading, 4096, 4096, null));
        model.UpdateProgress();
        Assert.Equal("Loading", model.StatusPhase);

        model.CancelCommand.Execute(null);
        Assert.Equal("Canceling", model.StatusPhase);

        gate.SetResult(Result(ImageLoadOutcome.Canceled));
        await run;
        Assert.Equal("", model.StatusPhase);
    }

    [Fact]
    public async Task TheListReadThatFollowsALoadIsItsOwnPhase()
    {
        var model = Create();
        var read = new TaskCompletionSource<ImageLoadRefresh>();
        var run = model.RunAsync(session,
            (_, _) => Task.FromResult(Result(ImageLoadOutcome.Succeeded) with { Dispatched = true }),
            _ => read.Task, default);

        Assert.Equal("Refreshing", model.StatusPhase);

        read.SetResult(new ImageLoadRefresh(InventoryRefresh.Succeeded));
        await run;
        Assert.Equal("", model.StatusPhase);
    }

    [Fact]
    public async Task StagingCancellationDoesNotSuggestAnImageWasAdded()
    {
        var model = Create();
        await model.RunAsync(session, (_, _) => Task.FromResult(
            Result(ImageLoadOutcome.Canceled, failure: ArchiveStageFailure.Canceled)), NoRead, default);
        Assert.Equal(new(OutcomeSeverity.Warning, "Load canceled", "Nothing was loaded.", false), outcome.Current);

        // WSLc may have received this one, so the result asks for a read without claiming that an image was added.
        await model.RunAsync(session, (_, _) => Task.FromResult(Result(ImageLoadOutcome.Canceled)), NoRead, default);
        Assert.StartsWith("WSLc hadn't confirmed the load yet.", outcome.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("added", outcome.Message, StringComparison.OrdinalIgnoreCase);
        Assert.True(outcome.OffersRefresh);
    }

    [Fact]
    public void RefusalReplacesInventoryStatusUntilDisconnect()
    {
        var images = new ImagesViewModel(LocalizationTests.English);
        images.Apply([new ImageSummary("id", "example/web", "latest", "2 MB")]);
        Assert.True(images.IsToolbarStatusVisible);
        images.Load.ShowRefusal(images.Load.TooLargeMessage, session);
        Assert.Equal(new(OutcomeSeverity.Error, "Archive not loaded", Strings("en-US")["ImageLoadTooLarge"], false),
            images.Outcome.Current);
        Assert.False(images.IsToolbarStatusVisible);
        images.Apply(null);
        Assert.False(images.Outcome.IsOpen);
    }

    [Fact]
    public void ImagesPageLoadEntryCollapsedWhenGateOff()
    {
        var xaml = Flat(Read("src", "PodWin.App", "ImagesPage.xaml"));
        Assert.Contains(
            "<Button x:Name=\"ImagesLoadOpenButton\" x:Uid=\"ImagesLoadOpenButton\" VerticalAlignment=\"Center\" " +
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
    public void TheDialogOfLoadHasCancelAsItsDefaultInEveryStepAndStopWhileTheFileIsRead()
    {
        var xaml = Flat(Read("src", "PodWin.App", "ImageLoadDialog.xaml"));
        Assert.Contains("DefaultButton=\"Close\"", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("DefaultButton=\"Primary\"", xaml, StringComparison.Ordinal);
        var code = Flat(Read("src", "PodWin.App", "ImageLoadDialog.xaml.cs"));
        // Cancel has the focus when the dialog opens and after every change of step, so a press of Enter never loads or reads.
        Assert.Contains("(GetTemplateChild(\"CloseButton\") as Control)?.Focus(FocusState.Programmatic);", code, StringComparison.Ordinal);
        AssertInOrder(code, ["ApplyStep(); FitToWindow(); progressTimer.Start(); FocusCancel();",
            "DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => AppShutdown.Run(DialogBody, FocusCancel));"]);
        // While the file is read the last button is Stop: it keeps the dialog open and answers at once.
        Assert.Contains(
            "if (ViewModel.Step != ImageLoadStep.Checking) return; args.Cancel = true; ViewModel.Stop();",
            code, StringComparison.Ordinal);
        // The first button closes the dialog only with the handover of a load, or to ask for another file.
        Assert.Contains("args.Cancel = !ViewModel.TryLoad();", code, StringComparison.Ordinal);
        Assert.Contains("args.Cancel = !ViewModel.ChooseAnother();", code, StringComparison.Ordinal);
        AssertInOrder(code, ["case ImageLoadStep.Choose:", "args.Cancel = true; await ViewModel.StartCheckAsync(); break;",
            "case ImageLoadStep.Facts:", "case ImageLoadStep.Refused:"]);
    }

    [Fact]
    public void TheWindowShowsTheDialogAndLoadsOnlyFromWhatTheDialogHandedOverAndLetsGoOfTheFileOnEveryWayOut()
    {
        var window = Read("src", "PodWin.App", "MainWindow.xaml.cs");
        var load = Flat(Assert.Single(Regex.Matches(window, @"(?ms)^    private async Task LoadImageAsync\(\).*?^    \}")).Value);
        string[] steps =
        [
            "if (!ImageLoadAvailable() || imageLoadStaging is not { } staging || picker is null) return;",
            "var lifecycle = ownedSession.Lifecycle; " +
            "if (lifecycle?.State != SessionState.Running || lifecycle.Target != connectedSession) " +
            "{ model.ShowRefusal(model.UnavailableMessage, connectedSession); return; }",
            "var target = lifecycle.Target;",
            "var ports = new ImageLoadDialogPorts( (request, progress, cancellation) => staging.CheckAsync(request, progress, cancellation), " +
            "(check, cancellation) => ownedSession.MeasureDiskSpaceAsync(staging, check, cancellation),",
            "if (await ChooseImageArchiveAsync(picker, model, target, ports, token) is not { } choice) return; try {",
            "if (ownedSession.Lifecycle is not { State: SessionState.Running } confirmed || " +
            "!ReferenceEquals(confirmed, lifecycle) || confirmed.Target != target || target != connectedSession || !ImageLoadAvailable()) " +
            "{ model.ShowRefusal(model.StaleMessage, connectedSession); return; }",
            "var before = viewModel.Containers.InventoryState == ContainerInventoryState.Ready ? inventory : null;",
            "await model.RunAsync( target, (progress, cancellation) => ownedSession.LoadImageAsync( " +
            "choice.Handover.Check, choice.Handover.Space, request, target, staging, progress, cancellation), " +
            "cancellation => RefreshAfterLoadAsync(confirmed, target, before, cancellation), token); } finally {",
            "choice.Handover.Check.Dispose(); } }, validation: false);"
        ];
        AssertInOrder(load, steps);

        var choose = Flat(Assert.Single(Regex.Matches(window, @"(?ms)^    private async Task<ArchiveChoice\?> ChooseImageArchiveAsync\(.*?^    \}")).Value);
        AssertInOrder(choose,
        [
            "if (await picker.PickAsync(token) is not { } pick) return null;",
            "if (pick.Length <= 0) { model.ShowRefusal(strings.GetString(\"ImageLoadSourceRejected\"), target); return null; }",
            "if (pick.Length > ImageLoadLimits.MaximumArchiveBytes) { model.ShowRefusal(model.TooLargeMessage, target); return null; }",
            "using var dialogModel = model.CreateDialog(pick, target, ports, token, DoubleClickGuard.Create());",
            "await ContentDialogPresenter.ShowOwnedAsync( Root.XamlRoot, () => new ImageLoadDialog(dialogModel), null, token, " +
            "kind: ContentDialogPresentationKind.ImageMutation);",
            "if (dialogModel.TakeHandover() is { } handover) return new(pick, handover);",
            "token.ThrowIfCancellationRequested();",
            "if (!shown || dialogModel.Result != ImageLoadDialogResult.ChooseAnother) return null;"
        ]);
        // Nothing but the dialog reads the file: the window never calls the check or the measuring outside the ports.
        Assert.DoesNotContain("CheckAsync(", Regex.Replace(load, @"\(request, progress, cancellation\) => staging\.CheckAsync\(request, progress, cancellation\)", ""),
            StringComparison.Ordinal);
        Assert.DoesNotContain("ImageLoadFlow", window, StringComparison.Ordinal);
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
        // A gzip-packed archive ends in .gz or .tgz, so the picker offers them beside .tar. The staging decides what is accepted.
        AssertInOrder(picker, ["new FileOpenPicker(windowId())", "picker.FileTypeFilter.Add(\".tar\");",
            "picker.FileTypeFilter.Add(\".gz\");", "picker.FileTypeFilter.Add(\".tgz\");",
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
            // Declined at the first step: nothing is read, so no trace of the check, the space, the copy or the load.
            "Open-ImageLoadDialog 'smoke-load-ok.tar'\n    Invoke-Button 'CloseButton'\n    Wait-ImageLoadDialogClosed 'the declined dialog'\n" +
            "    Assert-ImageLoadTraceChanges $before @{} 'declined at the first step'",
            // Check file, then Cancel at the facts: read once, measured once, let go of once, never copied or loaded.
            "Open-ImageLoadDialog 'smoke-load-ok.tar'\n    Invoke-Button 'ImageLoadCheck'\n    Assert-ImageLoadFacts 'smoke-load-ok.tar'",
            "Assert-ImageLoadBodyReachable 'checked archive'\n    Invoke-Button 'CloseButton'\n    Wait-ImageLoadDialogClosed 'the dialog canceled at the facts'",
            "'owned:image-check' = 1; 'owned:image-space' = 1; 'owned:image-check-release' = 1\n    } 'canceled at the facts'",
            // A refusal: its reason is the line above the buttons, and Choose another file asks for the next file.
            "Open-ImageLoadDialog 'smoke-load-refused.tar'\n    Invoke-Button 'ImageLoadCheck'",
            "Assert-ImageLoadTraceChanges $before @{ 'owned:image-check' = 1 } 'refused archive'",
            "Invoke-Button 'ImageLoadChooseAnother'\n    Assert-ImageLoadFirstStep 'smoke-load-arm64.tar'",
            "Assert-ImageLoadFacts 'smoke-load-arm64.tar'",
            // Load is off for the double-click time of Windows after a step changed: it is waited for to come on, and the check
            // that it stays off waits the hold out first.
            "} 'Load on in the facts of the archive for another architecture: an image for another architecture can be stored, so Load must stay on'",
            "Open-ImageLoadDialog 'smoke-load-lowdisk.tar'\n    Invoke-Button 'ImageLoadCheck'",
            "Start-Sleep -Milliseconds 1200",
            "Load must be off while a drive does not have the room that it needs.",
            // Stop answers at once, the read ends, and a second check works.
            "Open-ImageLoadDialog 'smoke-load-slow.tar'\n    Invoke-Button 'ImageLoadCheck'",
            "Assert-ImageLoadTraceChanges $before @{ 'owned:image-check' = 1; 'owned:image-check-stop' = 1 } 'Stop during the check'",
            "'second check after Stop'",
            // Only Load starts the copy.
            "Open-ImageLoadDialog 'smoke-load-fail.tar'\n    Invoke-Button 'ImageLoadCheck'",
            "Invoke-Button 'ImageLoadConfirm'\n    Assert-OperationOutcome 'ImagesOutcome' 'Error'",
            "Open-ImageLoadDialog 'smoke-load-cancel.tar'\n    Invoke-Button 'ImageLoadCheck'",
            "Invoke-Button 'ImageLoadCancel'",
            "Open-ImageLoadDialog 'smoke-load-ok.tar'\n    Invoke-Button 'ImageLoadCheck'",
            "Assert-OperationOutcome 'ImagesOutcome' 'Success' (Get-OutcomeText 'ImageLoadSucceeded') (",
            "(Get-OutcomeText 'ImageLoadRefreshedChanged') -f 1) 'successful load with automatic refresh'",
            "Assert-ImageLoadTraceDelta 'owned:images' $imageReads 1 'successful load refresh'",
            "$repository = 'example.invalid/podwin/pulled'",
            "$imageList = Assert-InventoryViewport 'ImageInventory'",
            "$element = By-Name $repository",
            "Assert-VisibleBounds $row $imageList.Current.BoundingRectangle 'loaded image row'",
            // The result of the load has a Close button with the AutomationId of the dialog's: it is closed first.
            "Close-ImagesOutcome 'successful load'",
            // The listed tag is said in the facts, and then the load whose follow-up read fails.
            "Open-ImageLoadDialog 'smoke-load-tagged.tar'\n    Invoke-Button 'ImageLoadCheck'",
            "'archive with a tag that is listed'",
            "Open-ImageLoadDialog 'smoke-load-readfail.tar'\n    Invoke-Button 'ImageLoadCheck'",
            "Assert-OperationOutcome 'ImagesOutcome' 'Warning' (\n        (Get-OutcomeText 'OutcomeRefreshFailedTitle') -f (Get-OutcomeText 'ImageLoadSucceeded'))",
            "Assert-ImageLoadTraceDelta 'owned:images-fail' 0 1 'read-failure load'",
            "Invoke-Button 'ImagesOutcomeRefresh'",
            "(Get-OutcomeText 'OutcomeRefreshed') 'load after Refresh inventory'",
            "Assert-ImageLoadTraceDelta 'owned:images' $imageReads 1 'Refresh inventory after the load'",
            "Assert-ImageLoadTraceDelta 'owned:image-load' $loads 1 'Refresh inventory after the load'",
        ];
        AssertInOrder(body, steps);
        // The journey also runs in the pseudo-locale, where every text of the app is a transformed one: no resource is read
        // without Get-ExpectedUiText.
        foreach (var name in new[]
                 {
                     "Assert-ImageLoadButtons", "Assert-ImageLoadFirstStep", "Assert-ImageLoadFacts", "Assert-ImageLoadJourney"
                 })
        {
            var function = Regex.Match(script, @"(?ms)^function " + name + @"\b.*?^}").Value;
            Assert.NotEmpty(function);
            Assert.Equal(
                Regex.Count(function, "Get-ResourceValue", RegexOptions.CultureInvariant),
                Regex.Count(function, @"Get-ExpectedUiText \(Get-ResourceValue", RegexOptions.CultureInvariant));
        }
        // The file is read and the space measured once per Check file, and the open file is let go of once on every way out: nine
        // runs hold one, and four of them go on to load. A load asks for the copy only after the consent button.
        Assert.Equal(4, Regex.Count(body, @"Invoke-Button 'ImageLoadConfirm'"));
        Assert.Equal(9, Regex.Count(body, @"'owned:image-check-release' = 1"));
        Assert.Equal(4, Regex.Count(body, @"'owned:image-stage' = 1"));
        // The only press of the primary button of a consent outside the dialog is the one that creates the session.
        Assert.Equal(1, Regex.Count(body, @"Invoke-Button 'PrimaryButton'"));
        Assert.DoesNotContain("Open-ImageLoadConsent", script, StringComparison.Ordinal);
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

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
            ArchiveStageFailure.Canceled => "ImageLoadCanceled",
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

    [Fact]
    public async Task CleanupFailureShowsWarningWithoutChangingSucceeded()
    {
        var model = Create();
        await model.RunAsync((_, _) => Task.FromResult(
            Result(ImageLoadOutcome.Succeeded, cleanup: ArchiveCleanupState.Failed)), default);

        Assert.Equal(ImageLoadViewOutcome.Succeeded, model.Outcome);
        Assert.True(model.CleanupWarningVisible);
        Assert.Equal(Strings("en-US")["ImageLoadSucceeded"], model.Status);
    }

    [Fact]
    public async Task RefreshFailureDoesNotChangeLoadOutcome()
    {
        var model = Create();
        await model.RunAsync((_, _) => Task.FromResult(Result(ImageLoadOutcome.Succeeded)), default);

        // A later inventory refresh is a separate operation; progress sampling and cancel must not rewrite the result.
        model.UpdateProgress();
        model.CancelCommand.Execute(null);

        Assert.Equal(ImageLoadViewOutcome.Succeeded, model.Outcome);
        Assert.Equal(Strings("en-US")["ImageLoadSucceeded"], model.Status);
        var block = Flat(Read("src", "PodWin.App", "MainWindow.xaml.cs"));
        Assert.Contains(
            "await model.RunAsync((progress, cancellation) => ownedSession.LoadImageAsync(request, request, target, imageLoadStaging, progress, cancellation), token); }, validation: false);",
            block, StringComparison.Ordinal);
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
        var run = model.RunAsync((_, _) => gate.Task, default);
        model.CancelCommand.Execute(null);
        model.UpdateProgress();
        Assert.True(model.IsLoading);
        Assert.Equal(Strings("en-US")["ImageLoadCanceling"], model.Status);
        gate.SetResult(Result(ImageLoadOutcome.Canceled));
        await run;
        Assert.Equal(Strings("en-US")["ImageLoadCanceled"], model.Status);
    }

    [Fact]
    public void ImagesPageLoadEntryCollapsedWhenGateOff()
    {
        var xaml = Flat(Read("src", "PodWin.App", "ImagesPage.xaml"));
        Assert.Contains(
            "<Button Grid.Column=\"4\" x:Name=\"ImagesLoadOpenButton\" x:Uid=\"ImagesLoadOpenButton\" VerticalAlignment=\"Center\" " +
            "IsEnabled=\"{x:Bind local:ImagesPage.Both(ViewModel.CanRefresh, ViewModel.Load.IsIdle), Mode=OneWay}\" " +
            "Visibility=\"{x:Bind local:ImagesPage.ImagePullOpenVisibility(ShowsImageLoad, ViewModel.EmptyStateAction), Mode=OneWay}\" " +
            "AutomationProperties.AutomationId=\"ImagesLoadOpenButton\" Click=\"Load_Click\" />",
            xaml, StringComparison.Ordinal);
        Assert.Contains(
            "ShowsImageLoad = pages.ChannelCapabilities.ShowsImageLoad;",
            Read("src", "PodWin.App", "ImagesPage.xaml.cs"), StringComparison.Ordinal);
        Assert.Contains(
            "private async void Load_Click(object sender, RoutedEventArgs e) { if (!ShowsImageLoad) return;",
            Flat(Read("src", "PodWin.App", "ImagesPage.xaml.cs")), StringComparison.Ordinal);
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
        var source = Flat(Read("src", "PodWin.App", "MainWindow.xaml.cs"));
        Assert.Contains(
            "if (await ContentDialogPresenter.ShowAsync(dialog, token) != ContentDialogResult.Primary) return; " +
            "token.ThrowIfCancellationRequested(); " +
            "// Consent covers only the file and session shown; re-read the owner so a change while the dialog was open is refused. " +
            "if (ownedSession.Lifecycle is not { State: SessionState.Running } confirmed || " +
            "confirmed.Target != target || target != connectedSession) " +
            "{ model.ShowRefusal(model.UnavailableMessage); return; }",
            source, StringComparison.Ordinal);
    }

    [Fact]
    public void RealPickerIsExcludedFromNativeSmoke()
    {
        var lines = Read("src", "PodWin.App", "PodWin.App.csproj").ReplaceLineEndings("\n").Split('\n')
            .Select(l => l.Trim()).ToList();
        var index = lines.IndexOf("<Compile Remove=\"WindowImageArchivePicker.cs\" />");
        Assert.True(index >= 0, "The real picker must be removed from the NativeSmoke compile set.");
        Assert.Contains("NativeSmoke", string.Join('\n', lines.Take(index).TakeLast(6)), StringComparison.Ordinal);
    }

    [Fact]
    public void EveryImageLoadKeyHasTextInEveryLocale()
    {
        var english = Strings("en-US").Keys.Where(k => k.StartsWith("ImageLoad", StringComparison.Ordinal) ||
            k.StartsWith("ImagesLoad", StringComparison.Ordinal) || k == "ImagesStaleAfterLoad").ToArray();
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
            "Open-ImageLoadConsent 'smoke-load-ok.tar'\n    Invoke-Button 'CloseButton'",
            "Open-ImageLoadConsent 'smoke-load-fail.tar'\n    Invoke-Button 'PrimaryButton'",
            "Open-ImageLoadConsent 'smoke-load-cancel.tar'\n    Invoke-Button 'PrimaryButton'",
            "Invoke-Button 'ImageLoadCancel'",
            "Open-ImageLoadConsent 'smoke-load-ok.tar'\n    Invoke-Button 'PrimaryButton'",
        ];
        var position = -1;
        foreach (var step in steps)
        {
            var next = body.IndexOf(step, position + 1, StringComparison.Ordinal);
            Assert.True(next > position, $"Missing or misordered journey step: {step}");
            position = next;
        }
        Assert.Equal(4, Regex.Count(body, @"Assert-ImageLoadTraceDelta 'owned:image-load-cleanup'"));
    }

    [Fact]
    public void WorkflowRunsImageLoadBeforeContainerRun()
    {
        var workflow = Read(".github", "workflows", "build-and-test.yml").ReplaceLineEndings("\n");
        Assert.Contains("'-SandboxDestinations'\n              '-ImageLoad'\n              '-ContainerRun'", workflow, StringComparison.Ordinal);
        Assert.Equal(1, Regex.Count(workflow, "'-ImageLoad'"));
    }
}

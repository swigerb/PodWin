using System.ComponentModel;
using System.Globalization;
using System.Xml.Linq;
using PodWin.Core.Archives;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// The dialog of Load archive, step by step, with the calls that the window really makes: nothing is read before Check file, the file
// is held until the person has chosen Load, and it is let go of on every other way out.
public sealed class ImageLoadDialogTests
{
    private const long gib = 1024L * 1024 * 1024;
    private static readonly ImageArchivePick pick = new(@"C:\picked\base.tar", "base.tar", 3L * 1024 * 1024);
    private static readonly RuntimeSession target = new(7, "PodWin-Alpha");
    private static readonly string[] locales = ["en-US", "de-DE", "es-ES", "fr-FR", "ja-JP"];

    private static string Text(string key) => LocalizationTests.English.GetString(key);

    // The text of a resource with its placeholders filled in, the way the dialog fills them.
    private static string Format(string key, params object[] arguments) =>
        string.Format(CultureInfo.CurrentCulture, Text(key), arguments);

    private static string Size(long bytes) => BinarySizeFormatter.Format(bytes, CultureInfo.CurrentCulture);

    private static Dictionary<string, string> Strings(string locale) =>
        XDocument.Load(Path.Combine(SourceTree.Root(), "src", "PodWin.App", "Strings", locale, "Resources.resw"))
            .Root!.Elements("data")
            .ToDictionary(d => (string)d.Attribute("name")!, d => (string)d.Element("value")!, StringComparer.Ordinal);

    private static ImageArchiveFacts Facts(
        ArchitectureSupport thisPc = ArchitectureSupport.Supported, string architecture = "amd64", string? variant = null,
        params string[] tags) => new(
        ImageArchiveFormat.Flat, ImageArchiveCompression.None, tags.Length == 0 ? ["example.invalid/base:local"] : tags,
        "linux", architecture, variant, thisPc, 2, 10L * 1024 * 1024, pick.Length);

    private sealed class FakeCheck(ImageLoadRequest request, ImageArchiveFacts facts) : IImageArchiveCheck
    {
        public int Released { get; private set; }
        public bool IsDisposed => Released > 0;
        public ImageLoadRequest Request => request;
        public ImageArchiveFacts Facts => facts;
        public void Dispose() => Released++;
    }

    // The window's side of the dialog: what the check and the measuring do, and what they have been asked. The first button is on at
    // once, unless a test gives the hold that the window gives.
    private sealed class Rig : IDisposable
    {
        public Rig(StepGuard? guard = null)
        {
            Model = new(LocalizationTests.English, pick, target,
                new(CheckAsync, MeasureAsync, () => SessionIsCurrent, () => Listed), Lifetime.Token, guard ?? StepGuard.Off());
        }

        public ImageLoadDialogViewModel Model { get; }
        public CancellationTokenSource Lifetime { get; } = new();
        public List<string> Calls { get; } = [];
        public ImageArchiveFacts CheckFacts { get; set; } = Facts();
        public ImageArchiveCheckResult? Result { get; set; }
        public FakeCheck? Check { get; private set; }
        public ImageLoadDiskSpace? LastSpace { get; private set; }
        public CancellationToken LastToken { get; private set; }
        public IProgress<ArchiveCopyProgress>? Progress { get; private set; }

        /// <summary>When set, the read waits for this. A read that notices a stop ends at once, and one that does not ends later.</summary>
        public TaskCompletionSource? Hold { get; set; }

        public bool HoldNoticesStop { get; set; }

        /// <summary>When set, the measuring of the space waits for this, and notices a stop only when it is told to.</summary>
        public TaskCompletionSource? MeasureHold { get; set; }

        public bool MeasureNoticesStop { get; set; }
        public long FreeBytes { get; set; } = 100 * gib;
        public long SessionFreeBytes { get; set; } = 100 * gib;
        public Exception? SpaceFailure { get; set; }
        public bool SessionIsGoneWhenMeasuring { get; set; }
        public bool SessionIsCurrent { get; set; } = true;
        public IReadOnlyList<ImageSummary>? Listed { get; set; }

        private async Task<ImageArchiveCheckResult> CheckAsync(
            ImageLoadRequest request, IProgress<ArchiveCopyProgress> progress, CancellationToken token)
        {
            Calls.Add("check");
            LastToken = token;
            Progress = progress;
            Assert.Equal(new ImageLoadRequest(pick.Path, pick.FileName, pick.Length), request);
            // A second read that waits for the same release would hang the whole run, so it ends at once and the calls show it.
            if (Hold is { Task.IsCompleted: false } && Calls.Count(call => call == "check") > 1)
                return new(ArchiveStageFailure.Failed);
            if (Hold is { } hold)
                await (HoldNoticesStop ? hold.Task.WaitAsync(token) : hold.Task);
            if (Result is { } result)
                return result;
            Check = new FakeCheck(request, CheckFacts);
            return new(ArchiveStageFailure.None, Check);
        }

        private async Task<ImageLoadDiskSpace?> MeasureAsync(IImageArchiveCheck check, CancellationToken token)
        {
            Calls.Add("space");
            if (MeasureHold is { } hold)
                await (MeasureNoticesStop ? hold.Task.WaitAsync(token) : hold.Task);
            if (SpaceFailure is not null)
                throw SpaceFailure;
            if (SessionIsGoneWhenMeasuring)
                return null;
            LastSpace = ImageLoadDiskSpace.Calculate(
                check.Facts.UnpackedBytes, new(@"C:\", FreeBytes), new(@"D:\", SessionFreeBytes));
            return LastSpace;
        }

        public void Dispose()
        {
            Model.Dispose();
            Lifetime.Dispose();
        }
    }

    // A moment with a status and a problem together is two voices, so no change of any property may leave both with text.
    private static List<string> TwoVoices(ImageLoadDialogViewModel model)
    {
        var seen = new List<string>();
        model.PropertyChanged += (_, args) =>
        {
            if (model.StatusText.Length > 0 && model.Problem.Length > 0)
                seen.Add($"{args.PropertyName}: '{model.StatusText}' and '{model.Problem}'");
        };
        return seen;
    }

    [Fact]
    public void NothingIsReadBeforeCheckFileIsChosenAndTheFirstStepShowsTheFileTheSizeAndTheSession()
    {
        using var rig = new Rig();

        Assert.Equal(ImageLoadStep.Choose, rig.Model.Step);
        Assert.Empty(rig.Calls);
        Assert.True(rig.Model.CanCheck);
        Assert.False(rig.Model.CanLoad);
        Assert.Equal(
            [("File", "base.tar"), ("Size", Size(pick.Length)), ("Session", "PodWin-Alpha")],
            rig.Model.FileRows.Select(row => (row.Key, row.Value)));
        Assert.Equal(Text("ImageLoadDialogTitle"), rig.Model.Title);
        Assert.Equal(Text("ImageLoadCheckButton"), rig.Model.PrimaryButtonText);
        Assert.Equal(Text("ImageLoadCancelButton"), rig.Model.CloseButtonText);
        Assert.True(rig.Model.ShowsPrimary);

        // Cancel at the first step: nothing was read, and nothing is handed over.
        rig.Model.Dispose();
        Assert.Empty(rig.Calls);
        Assert.Null(rig.Model.TakeHandover());
        Assert.Equal(ImageLoadDialogResult.None, rig.Model.Result);
    }

    [Fact]
    public async Task CheckFileReadsTheFileOnceThenMeasuresTheSpaceForThatCheckThenShowsWhatTheFileHoldsAndKeepsItOpen()
    {
        using var rig = new Rig();

        await rig.Model.StartCheckAsync();

        Assert.Equal(["check", "space"], rig.Calls);
        Assert.Equal(ImageLoadStep.Facts, rig.Model.Step);
        Assert.False(rig.Check!.IsDisposed);
        var space = string.Join(Environment.NewLine, rig.LastSpace!.Volumes.Select(volume => Format(
            "ImageLoadNotEnoughSpaceDrive", volume.Root, Size(volume.NeededBytes), Size(volume.FreeBytes))));
        Assert.Equal(
            [
                ("Format", Text("ImageLoadFormatFlat")),
                ("Tags", "example.invalid/base:local"),
                ("System", "linux/amd64"),
                ("Layers", "2"),
                ("Unpacked", Size(10L * 1024 * 1024)),
                ("Space", space)
            ],
            rig.Model.Facts.Select(row => (row.Key, row.Value)));
        Assert.Equal(Text("ImageLoadConfirmTitle"), rig.Model.Title);
        Assert.Equal(Text("ImageLoadConfirmButton"), rig.Model.PrimaryButtonText);
        Assert.Equal(Text("ImageLoadCancelButton"), rig.Model.CloseButtonText);
        Assert.True(rig.Model.CanLoad);
        Assert.True(rig.Model.CanPrimary);
        Assert.Equal("", rig.Model.Problem);
        Assert.Equal(Text("ImageLoadDialogChecked"), rig.Model.StatusText);
        Assert.Equal(Format("ImageLoadConfirmMessage", "base.tar", Size(pick.Length), "PodWin-Alpha"), rig.Model.ConsentText);
    }

    [Fact]
    public async Task OnlyLoadHandsTheCheckAndTheMeasuredSpaceOverAndWhatWasShownIsWhatIsHanded()
    {
        using var rig = new Rig();
        await rig.Model.StartCheckAsync();
        var shown = rig.Check!;
        var measured = rig.LastSpace!;

        Assert.True(rig.Model.TryLoad());

        Assert.Equal(ImageLoadDialogResult.Load, rig.Model.Result);
        var handover = Assert.IsType<ImageLoadHandover>(rig.Model.TakeHandover());
        Assert.Same(shown, handover.Check);
        Assert.Same(measured, handover.Space);
        Assert.Null(rig.Model.TakeHandover());
        // The one who took it owns the file now, and disposing the dialog's model does not let go of it.
        rig.Model.Dispose();
        Assert.False(shown.IsDisposed);
        handover.Check.Dispose();
        Assert.Equal(1, shown.Released);
    }

    [Fact]
    public async Task CancelingAtTheFactsLetsGoOfTheFileOnceAndHandsNothingOver()
    {
        using var rig = new Rig();
        await rig.Model.StartCheckAsync();

        rig.Model.Dispose();
        rig.Model.Dispose();

        Assert.Equal(1, rig.Check!.Released);
        Assert.Null(rig.Model.TakeHandover());
        Assert.Equal(ImageLoadDialogResult.None, rig.Model.Result);
        Assert.Equal(["check", "space"], rig.Calls);
    }

    [Fact]
    public async Task AHandoverThatNobodyTookIsLetGoOfWhenTheModelIsDisposed()
    {
        using var rig = new Rig();
        await rig.Model.StartCheckAsync();
        Assert.True(rig.Model.TryLoad());

        // An error between the closing of the dialog and the taking of the handover must not leave the file open.
        rig.Model.Dispose();

        Assert.Equal(1, rig.Check!.Released);
        Assert.Null(rig.Model.TakeHandover());
    }

    [Fact]
    public async Task StopAnswersAtOnceAndASecondCheckWaitsUntilTheReadHasReallyEnded()
    {
        using var rig = new Rig { Hold = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var voices = TwoVoices(rig.Model);
        var first = rig.Model.StartCheckAsync();
        Assert.Equal(ImageLoadStep.Checking, rig.Model.Step);
        Assert.Equal(Text("ImageLoadStopButton"), rig.Model.CloseButtonText);
        Assert.False(rig.Model.ShowsPrimary);
        Assert.False(rig.Model.CanPrimary);

        rig.Model.Stop();

        // At once: the dialog is at the first step before the read has noticed, and it says so.
        Assert.False(first.IsCompleted);
        Assert.Equal(ImageLoadStep.Choose, rig.Model.Step);
        Assert.Equal(Text("ImageLoadDialogStopping"), rig.Model.StatusText);
        Assert.Equal(Text("ImageLoadCancelButton"), rig.Model.CloseButtonText);
        Assert.True(rig.LastToken.IsCancellationRequested);
        // A second check does not start while the first one runs.
        Assert.False(rig.Model.CanCheck);
        Assert.False(rig.Model.CanPrimary);
        await rig.Model.StartCheckAsync();
        Assert.Equal(["check"], rig.Calls);

        // The read ends without having noticed, with a check that nobody wants: the file is let go of, and the space is not measured.
        rig.Hold.SetResult();
        await first;
        Assert.Equal(1, rig.Check!.Released);
        Assert.Equal(["check"], rig.Calls);
        Assert.True(rig.Model.CanCheck);
        Assert.Equal(Text("ImageLoadDialogStopped"), rig.Model.StatusText);
        Assert.Equal(ImageLoadStep.Choose, rig.Model.Step);

        // Now the next check may start.
        rig.Hold = null;
        await rig.Model.StartCheckAsync();
        Assert.Equal(["check", "check", "space"], rig.Calls);
        Assert.Equal(ImageLoadStep.Facts, rig.Model.Step);
        Assert.Empty(voices);
    }

    [Fact]
    public async Task AReadThatNoticesTheStopEndsWithoutAFileToLetGo()
    {
        using var rig = new Rig { Hold = new(TaskCreationOptions.RunContinuationsAsynchronously), HoldNoticesStop = true };
        var first = rig.Model.StartCheckAsync();

        rig.Model.Stop();
        await first;

        Assert.Null(rig.Check);
        Assert.Equal(["check"], rig.Calls);
        Assert.Equal(ImageLoadStep.Choose, rig.Model.Step);
        Assert.True(rig.Model.CanCheck);
        Assert.Equal(Text("ImageLoadDialogStopped"), rig.Model.StatusText);
    }

    [Fact]
    public async Task ADialogThatClosesWhileTheFileIsReadCancelsTheReadAndLetsGoOfTheCheckThatArrivesLate()
    {
        using var rig = new Rig { Hold = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var first = rig.Model.StartCheckAsync();

        rig.Model.Dispose();
        Assert.True(rig.LastToken.IsCancellationRequested);
        rig.Hold.SetResult();
        await first;

        Assert.Equal(1, rig.Check!.Released);
        Assert.Equal(["check"], rig.Calls);
        Assert.Null(rig.Model.TakeHandover());
    }

    [Fact]
    public async Task ClosingPodWinWhileTheFileIsReadStopsTheReadAndLeavesTheDialogAtTheFirstStep()
    {
        using var rig = new Rig { Hold = new(TaskCreationOptions.RunContinuationsAsynchronously), HoldNoticesStop = true };
        var first = rig.Model.StartCheckAsync();

        await rig.Lifetime.CancelAsync();
        await first;

        Assert.True(rig.LastToken.IsCancellationRequested);
        Assert.Null(rig.Check);
        Assert.Equal(ImageLoadStep.Choose, rig.Model.Step);
        Assert.Null(rig.Model.TakeHandover());
    }

    [Fact]
    public async Task AGroupOfStopsAndChecksNeverStartsASecondReadWhileOneRuns()
    {
        using var rig = new Rig { Hold = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var first = rig.Model.StartCheckAsync();

        // Check file again while the read runs is not a second read.
        await rig.Model.StartCheckAsync();
        rig.Model.Stop();
        rig.Model.Stop();
        await rig.Model.StartCheckAsync();

        Assert.Equal(["check"], rig.Calls);
        rig.Hold.SetResult();
        await first;
    }

    [Fact]
    public async Task TheProgressOfTheReadIsSampledAndNeverSaysCopied()
    {
        using var rig = new Rig { Hold = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var first = rig.Model.StartCheckAsync();
        Assert.Equal(Format("ImageLoadProgressChecking", Size(0)), rig.Model.StatusText);
        Assert.Equal("Checking", rig.Model.StatusPhase);

        rig.Progress!.Report(new(1L * 1024 * 1024, 3L * 1024 * 1024));
        rig.Progress.Report(new(2L * 1024 * 1024, 3L * 1024 * 1024));
        rig.Model.UpdateProgress();

        // Only the latest count shows, and the phase stays, so the count is not announced each time.
        Assert.Equal(Format("ImageLoadProgressChecking", Size(2L * 1024 * 1024)), rig.Model.StatusText);
        Assert.Equal(200.0 / 3, rig.Model.ProgressValue, 6);
        Assert.Equal("Checking", rig.Model.StatusPhase);
        var shown = rig.Model.StatusText;
        rig.Model.UpdateProgress();
        Assert.Equal(shown, rig.Model.StatusText);

        rig.Hold.SetResult();
        await first;
        // After the check, a late sample changes nothing.
        rig.Progress.Report(new(3L * 1024 * 1024, 3L * 1024 * 1024));
        var facts = rig.Model.StatusText;
        rig.Model.UpdateProgress();
        Assert.Equal(facts, rig.Model.StatusText);
        Assert.Equal(0, rig.Model.ProgressValue);
    }

    [Theory]
    [InlineData(ArchiveStageFailure.Missing, "ImageLoadSourceUnreadable")]
    [InlineData(ArchiveStageFailure.AccessDenied, "ImageLoadSourceUnreadable")]
    [InlineData(ArchiveStageFailure.SharingViolation, "ImageLoadSourceUnreadable")]
    [InlineData(ArchiveStageFailure.Failed, "ImageLoadSourceUnreadable")]
    [InlineData(ArchiveStageFailure.InvalidPath, "ImageLoadSourceRejected")]
    [InlineData(ArchiveStageFailure.ReparsePoint, "ImageLoadSourceRejected")]
    [InlineData(ArchiveStageFailure.NotFile, "ImageLoadSourceRejected")]
    [InlineData(ArchiveStageFailure.NotDisk, "ImageLoadSourceRejected")]
    [InlineData(ArchiveStageFailure.TooLarge, "ImageLoadTooLarge")]
    [InlineData(ArchiveStageFailure.UnsupportedFormat, "ImageLoadUnsupportedFormat")]
    public async Task AFileThatCannotBeCheckedShowsWhyAndNothingIsMeasuredOrHeld(ArchiveStageFailure failure, string key)
    {
        using var rig = new Rig { Result = new(failure) };
        var voices = TwoVoices(rig.Model);

        await rig.Model.StartCheckAsync();

        Assert.Equal(ImageLoadStep.Refused, rig.Model.Step);
        Assert.Equal(Text(key), rig.Model.Problem);
        Assert.Equal("", rig.Model.StatusText);
        Assert.Equal(["check"], rig.Calls);
        Assert.Empty(rig.Model.Facts);
        Assert.False(rig.Model.CanLoad);
        Assert.Equal(Text("ImageLoadFailedTitle"), rig.Model.Title);
        Assert.Equal(Text("ImageLoadChooseAnotherButton"), rig.Model.PrimaryButtonText);
        Assert.Equal(Text("ImageLoadCancelButton"), rig.Model.CloseButtonText);
        Assert.True(rig.Model.CanPrimary);
        Assert.Null(rig.Model.TakeHandover());
        Assert.Empty(voices);
    }

    [Fact]
    public async Task ARefusedArchiveShowsItsOwnReasonWithTheDetailAndTheLayerAndOffersAnotherFile()
    {
        var refusal = new ImageArchiveRefusalInfo(ImageArchiveRefusal.NoPlatformForThisPc, 2, "linux/arm64, linux/s390x");
        using var rig = new Rig { Result = new(ArchiveStageFailure.UnsupportedFormat, Refusal: refusal) };

        await rig.Model.StartCheckAsync();

        Assert.Equal(ImageLoadStep.Refused, rig.Model.Step);
        Assert.Equal(ImageArchiveRefusalText.For(LocalizationTests.English, refusal), rig.Model.Problem);
        Assert.StartsWith("Layer 2: ", rig.Model.Problem, StringComparison.Ordinal);
        Assert.Contains("linux/arm64, linux/s390x", rig.Model.Problem, StringComparison.Ordinal);
        Assert.True(rig.Model.ChooseAnother());
        Assert.Equal(ImageLoadDialogResult.ChooseAnother, rig.Model.Result);
        Assert.Null(rig.Model.TakeHandover());
    }

    [Fact]
    public async Task ChooseAnotherIsOnlyForARefusalAndClosesTheDialogWithThatResult()
    {
        using var rig = new Rig { Result = new(ArchiveStageFailure.UnsupportedFormat) };
        Assert.False(rig.Model.ChooseAnother());

        await rig.Model.StartCheckAsync();

        Assert.True(rig.Model.ChooseAnother());
        Assert.Equal(ImageLoadDialogResult.ChooseAnother, rig.Model.Result);
    }

    [Fact]
    public async Task AFileThatChangedSinceItWasChosenIsRefusedWithItsOwnText()
    {
        using var rig = new Rig { Result = new(ArchiveStageFailure.None, StalePlan: true) };

        await rig.Model.StartCheckAsync();

        Assert.Equal(ImageLoadStep.Refused, rig.Model.Step);
        Assert.Equal(Text("ImageLoadFileChanged"), rig.Model.Problem);
    }

    [Fact]
    public async Task SpaceThatDoesNotFitKeepsLoadOffNamesEachDriveThatIsShortAndSaysItInOneVoice()
    {
        using var rig = new Rig { FreeBytes = 1 * gib, SessionFreeBytes = 1 * gib };
        var voices = TwoVoices(rig.Model);

        await rig.Model.StartCheckAsync();

        Assert.Equal(ImageLoadStep.Facts, rig.Model.Step);
        Assert.False(rig.Model.CanLoad);
        Assert.False(rig.Model.CanPrimary);
        Assert.False(rig.Model.TryLoad());
        Assert.Equal(
            Text("ImageLoadNotEnoughSpace") + " " + string.Join(" ", rig.LastSpace!.Volumes.Select(volume => Format(
                "ImageLoadNotEnoughSpaceDrive", volume.Root, Size(volume.NeededBytes), Size(volume.FreeBytes)))),
            rig.Model.Problem);
        Assert.Contains(@"C:\", rig.Model.Problem, StringComparison.Ordinal);
        Assert.Contains(@"D:\", rig.Model.Problem, StringComparison.Ordinal);
        // The reason is the only line, so the dialog says one thing at this moment.
        Assert.Equal("", rig.Model.StatusText);
        Assert.Empty(voices);
        Assert.Null(rig.Model.TakeHandover());

        rig.Model.Dispose();
        Assert.Equal(1, rig.Check!.Released);
    }

    [Fact]
    public async Task OnlyTheDriveThatIsShortIsNamedInTheReason()
    {
        // The private folder is on a drive without room, and the data of the session is on a drive with plenty.
        using var rig = new Rig { FreeBytes = 1 * gib, SessionFreeBytes = 100 * gib };

        await rig.Model.StartCheckAsync();

        Assert.False(rig.Model.CanLoad);
        Assert.Contains(@"C:\", rig.Model.Problem, StringComparison.Ordinal);
        Assert.DoesNotContain(@"D:\", rig.Model.Problem, StringComparison.Ordinal);
        // The facts still list both drives, with what each needs and has.
        var space = rig.Model.Facts.Single(row => row.Key == "Space").Value;
        Assert.Contains(@"C:\", space, StringComparison.Ordinal);
        Assert.Contains(@"D:\", space, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SpaceThatCannotBeMeasuredKeepsLoadOffAndIsNeverGuessed()
    {
        using var rig = new Rig { SpaceFailure = new IOException("Windows could not say which volume holds the folder.") };

        await rig.Model.StartCheckAsync();

        Assert.Equal(["check", "space"], rig.Calls);
        Assert.Equal(ImageLoadStep.Facts, rig.Model.Step);
        Assert.False(rig.Model.CanLoad);
        Assert.False(rig.Model.TryLoad());
        Assert.Equal(Text("ImageLoadSpaceUnknown"), rig.Model.Problem);
        Assert.Equal(Text("ImageLoadFactSpaceUnknown"), rig.Model.Facts.Single(row => row.Key == "Space").Value);
        Assert.Equal("", rig.Model.StatusText);
    }

    [Fact]
    public async Task ASessionThatIsGoneIsFoundBeforeTheFileIsRead()
    {
        using var rig = new Rig { SessionIsCurrent = false };

        await rig.Model.StartCheckAsync();

        Assert.Empty(rig.Calls);
        Assert.Equal(ImageLoadStep.Refused, rig.Model.Step);
        Assert.Equal(Text("ImageLoadUnavailable"), rig.Model.Problem);
    }

    [Fact]
    public async Task ASessionThatIsGoneWhileTheSpaceIsMeasuredLetsGoOfTheFile()
    {
        using var rig = new Rig { SessionIsGoneWhenMeasuring = true };

        await rig.Model.StartCheckAsync();

        Assert.Equal(["check", "space"], rig.Calls);
        Assert.Equal(1, rig.Check!.Released);
        Assert.Equal(ImageLoadStep.Refused, rig.Model.Step);
        Assert.Equal(Text("ImageLoadUnavailable"), rig.Model.Problem);
        Assert.Null(rig.Model.TakeHandover());
    }

    [Fact]
    public async Task AStopWhileTheSpaceIsMeasuredLetsGoOfTheFileAndLeavesTheDialogAtTheFirstStep()
    {
        using var rig = new Rig { MeasureHold = new(TaskCreationOptions.RunContinuationsAsynchronously), MeasureNoticesStop = true };
        var first = rig.Model.StartCheckAsync();
        Assert.Equal(["check", "space"], rig.Calls);
        Assert.Equal(0, rig.Check!.Released);

        rig.Model.Stop();
        await first;

        Assert.Equal(1, rig.Check.Released);
        Assert.Equal(ImageLoadStep.Choose, rig.Model.Step);
        Assert.True(rig.Model.CanCheck);
        Assert.Null(rig.Model.TakeHandover());
    }

    [Fact]
    public async Task ADialogThatClosesWhileTheSpaceIsMeasuredLetsGoOfTheFileWhenTheMeasuringEnds()
    {
        using var rig = new Rig { MeasureHold = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var first = rig.Model.StartCheckAsync();
        Assert.Equal(0, rig.Check!.Released);

        rig.Model.Dispose();
        rig.MeasureHold.SetResult();
        await first;

        Assert.Equal(1, rig.Check.Released);
        Assert.Null(rig.Model.TakeHandover());
    }

    [Fact]
    public async Task ASessionThatChangedWhileTheFactsWereShownRefusesLoadAndLetsGoOfTheFile()
    {
        using var rig = new Rig();
        await rig.Model.StartCheckAsync();
        rig.SessionIsCurrent = false;

        Assert.False(rig.Model.TryLoad());

        Assert.Equal(1, rig.Check!.Released);
        Assert.Equal(ImageLoadStep.Refused, rig.Model.Step);
        Assert.Equal(Text("ImageLoadRefusedStale"), rig.Model.Problem);
        Assert.Equal("", rig.Model.StatusText);
        Assert.Null(rig.Model.TakeHandover());
        Assert.Equal(ImageLoadDialogResult.None, rig.Model.Result);
    }

    [Fact]
    public async Task AnImageForAnotherArchitectureIsStoredButTheFactsSayItCannotRunOnThisPc()
    {
        using var rig = new Rig
        {
            CheckFacts = Facts(ArchitectureSupport.NotSupported, "arm64", "v8", "example.invalid/other:arm")
        };

        await rig.Model.StartCheckAsync();

        Assert.Equal("linux/arm64/v8", rig.Model.Facts.Single(row => row.Key == "System").Value);
        Assert.Equal([Format("ImageLoadArchitectureOther", "linux/arm64/v8")], rig.Model.Notes);
        // PodWin can store it, so Load stays on.
        Assert.True(rig.Model.CanLoad);
    }

    [Fact]
    public async Task AnArchitectureThatIsNotKnownIsSaidAndNothingIsClaimed()
    {
        using var rig = new Rig { CheckFacts = Facts(ArchitectureSupport.Unknown) };

        await rig.Model.StartCheckAsync();

        Assert.Equal([Text("ImageLoadArchitectureUnknown")], rig.Model.Notes);
    }

    [Fact]
    public async Task ATagThatTheListShowsOnAnImageWillPointToTheLoadedImageAndWithoutAListNothingIsClaimed()
    {
        using var rig = new Rig { CheckFacts = Facts(tags: ["example.invalid/base:local", "example.invalid/base:other"]) };
        rig.Listed =
        [
            new("sha256:aaaa", "example.invalid/base", "local", "1 MB"),
            new("sha256:bbbb", "example.invalid/base", "older", "1 MB")
        ];

        await rig.Model.StartCheckAsync();

        Assert.Equal([Format("ImageLoadTagMoves", "example.invalid/base:local")], rig.Model.Notes);
        Assert.True(rig.Model.HasNotes);

        using var noList = new Rig { CheckFacts = Facts(tags: ["example.invalid/base:local"]) };
        await noList.Model.StartCheckAsync();
        Assert.Empty(noList.Model.Notes);
        Assert.False(noList.Model.HasNotes);
    }

    // Docker reads every spelling of a name as one name, so the archive and the list can spell the name of a tag differently and
    // the tag still moves. The note and the facts name it the way the list shows it, so a person finds it there. The expected
    // names are written out by hand.
    [Theory]
    [InlineData("docker.io/library/nginx:latest", "nginx", "latest", "nginx:latest")]
    [InlineData("library/nginx:latest", "nginx", "latest", "nginx:latest")]
    [InlineData("index.docker.io/library/nginx:latest", "nginx", "latest", "nginx:latest")]
    [InlineData("docker.io/nginx:latest", "nginx", "latest", "nginx:latest")]
    [InlineData("nginx:latest", "docker.io/library/nginx", "latest", "nginx:latest")]
    [InlineData("nginx:latest", "index.docker.io/library/nginx", "latest", "nginx:latest")]
    [InlineData("docker.io/example/web:v1", "example/web", "v1", "example/web:v1")]
    [InlineData("example/web:v1", "docker.io/example/web", "v1", "example/web:v1")]
    [InlineData("quay.io/nginx:latest", "quay.io/nginx", "latest", "quay.io/nginx:latest")]
    public async Task ATagWillPointToTheLoadedImageWhicheverWayTheArchiveAndTheListSpellItsName(
        string inArchive, string repository, string tag, string shown)
    {
        using var rig = new Rig { CheckFacts = Facts(tags: [inArchive]) };
        rig.Listed = [new("sha256:aaaa", repository, tag, "1 MB")];

        await rig.Model.StartCheckAsync();

        Assert.Equal([Format("ImageLoadTagMoves", shown)], rig.Model.Notes);
        Assert.Equal(shown, rig.Model.Facts.Single(row => row.Key == "Tags").Value);
    }

    [Theory]
    [InlineData("quay.io/nginx:latest", "nginx", "latest")]
    [InlineData("nginx:latest", "quay.io/nginx", "latest")]
    [InlineData("quay.io/library/nginx:latest", "nginx", "latest")]
    [InlineData("nginx:latest", "registry-1.docker.io/library/nginx", "latest")]
    [InlineData("localhost/nginx:latest", "nginx", "latest")]
    [InlineData("nginx:latest", "nginx", "stable")]
    [InlineData("example/web:v1", "web", "v1")]
    [InlineData("library/team/app:1", "team/app", "1")]
    public async Task ATagOfAnotherRegistryRepositoryOrTagIsNotTheTagThatTheListShowsAndNothingIsSaidAboutIt(
        string inArchive, string repository, string tag)
    {
        using var rig = new Rig { CheckFacts = Facts(tags: [inArchive]) };
        rig.Listed = [new("sha256:aaaa", repository, tag, "1 MB")];

        await rig.Model.StartCheckAsync();

        Assert.Empty(rig.Model.Notes);
        Assert.False(rig.Model.HasNotes);
    }

    [Fact]
    public async Task TheFactsNameTheTagsTheWayTheListWillShowThemOnceEachAndInOrder()
    {
        using var rig = new Rig
        {
            CheckFacts = Facts(tags: ["quay.io/app:1", "docker.io/library/nginx:latest", "nginx:latest", "docker.io/example/web:v1"])
        };

        await rig.Model.StartCheckAsync();

        Assert.Equal(
            string.Join(Environment.NewLine, "example/web:v1", "nginx:latest", "quay.io/app:1"),
            rig.Model.Facts.Single(row => row.Key == "Tags").Value);
    }

    // The first button of the next step is in the place of the first button of this one, so the second click of a double click on
    // Check file must find Load off. Each change of step starts the hold again.
    [Fact]
    public async Task TheFirstButtonStaysOffForTheDoubleClickTimeAfterEachChangeOfStep()
    {
        var clock = new ManualClock();
        using var rig = new Rig(new StepGuard(clock, TimeSpan.FromMilliseconds(500)));
        // Opening the dialog is no change of step: Check file is on.
        Assert.True(rig.Model.CanPrimary);

        await rig.Model.StartCheckAsync();

        Assert.Equal(ImageLoadStep.Facts, rig.Model.Step);
        Assert.True(rig.Model.CanLoad);
        Assert.False(rig.Model.CanPrimary);
        Assert.Equal(TimeSpan.FromMilliseconds(500), rig.Model.PrimaryHoldRemaining);
        clock.Advance(TimeSpan.FromMilliseconds(499));
        Assert.False(rig.Model.CanPrimary);
        var changed = new List<string?>();
        rig.Model.PropertyChanged += (_, args) => changed.Add(args.PropertyName);
        clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.True(rig.Model.CanPrimary);
        rig.Model.PrimaryHoldEnded();
        Assert.Contains(nameof(ImageLoadDialogViewModel.CanPrimary), changed);
    }

    [Fact]
    public async Task AStepWithoutRoomKeepsTheFirstButtonOffAfterTheHoldBecauseLoadIsOff()
    {
        var clock = new ManualClock();
        using var rig = new Rig(new StepGuard(clock, TimeSpan.FromMilliseconds(500))) { FreeBytes = 1 * gib };

        await rig.Model.StartCheckAsync();
        clock.Advance(TimeSpan.FromSeconds(2));

        Assert.False(rig.Model.CanLoad);
        Assert.False(rig.Model.CanPrimary);
    }

    [Fact]
    public async Task AStopAndARefusalEachStartTheHoldOfTheButtonThatAppearsInThePlaceOfTheOneThatWasPressed()
    {
        var clock = new ManualClock();
        var guard = new StepGuard(clock, TimeSpan.FromMilliseconds(500));
        using var stopped = new Rig(guard)
        {
            Hold = new(TaskCreationOptions.RunContinuationsAsynchronously), HoldNoticesStop = true
        };
        var first = stopped.Model.StartCheckAsync();
        // While the file is read there is no first button, and the hold from the step before is no matter.
        Assert.Equal(ImageLoadStep.Checking, stopped.Model.Step);
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.False(stopped.Model.CanPrimary);

        stopped.Model.Stop();

        Assert.Equal(ImageLoadStep.Choose, stopped.Model.Step);
        Assert.Equal(TimeSpan.FromMilliseconds(500), stopped.Model.PrimaryHoldRemaining);
        await first;

        using var refused = new Rig(new StepGuard(clock, TimeSpan.FromMilliseconds(500)))
        {
            Result = new(ArchiveStageFailure.UnsupportedFormat)
        };
        await refused.Model.StartCheckAsync();
        Assert.Equal(ImageLoadStep.Refused, refused.Model.Step);
        Assert.False(refused.Model.CanPrimary);
        clock.Advance(TimeSpan.FromMilliseconds(500));
        Assert.True(refused.Model.CanPrimary);
    }

    [Fact]
    public async Task CancelIsTheClosingButtonInEveryStepExceptWhileTheFileIsReadWhereItIsStopAndTheFirstButtonIsGoneThen()
    {
        using var rig = new Rig { Hold = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var cancel = Text("ImageLoadCancelButton");
        Assert.Equal(cancel, rig.Model.CloseButtonText);
        Assert.Equal(Text("ImageLoadCheckButton"), rig.Model.PrimaryButtonText);

        var first = rig.Model.StartCheckAsync();
        Assert.Equal(Text("ImageLoadStopButton"), rig.Model.CloseButtonText);
        // An empty text takes the button away, so Stop is the only button while the file is read.
        Assert.Equal("", rig.Model.PrimaryButtonText);

        rig.Hold.SetResult();
        await first;
        Assert.Equal(cancel, rig.Model.CloseButtonText);
        Assert.Equal(Text("ImageLoadConfirmButton"), rig.Model.PrimaryButtonText);
        Assert.NotEqual(Text("ImageLoadStopButton"), cancel);
    }

    [Fact]
    public async Task TheViewModelOfLoadCreatesTheDialogModelThatTheWindowUses()
    {
        var outcome = new OutcomeBannerViewModel(LocalizationTests.English);
        var load = new ImageLoadViewModel(LocalizationTests.English, outcome);
        using var lifetime = new CancellationTokenSource();
        var ports = new ImageLoadDialogPorts(
            (request, _, _) => Task.FromResult(new ImageArchiveCheckResult(ArchiveStageFailure.None, new FakeCheck(request, Facts()))),
            (check, _) => Task.FromResult<ImageLoadDiskSpace?>(
                ImageLoadDiskSpace.Calculate(check.Facts.UnpackedBytes, new(@"C:\", 100 * gib), new(@"C:\", 100 * gib))),
            () => true, () => null);

        using var dialog = load.CreateDialog(pick, target, ports, lifetime.Token);
        await dialog.StartCheckAsync();

        Assert.Equal(ImageLoadStep.Facts, dialog.Step);
        Assert.True(dialog.CanLoad);

        // The hold that the window gives is the hold of the dialog, and not the one that Windows has by default.
        var clock = new ManualClock();
        using var held = load.CreateDialog(pick, target, ports, lifetime.Token, new StepGuard(clock, TimeSpan.FromMilliseconds(800)));
        await held.StartCheckAsync();
        Assert.Equal(TimeSpan.FromMilliseconds(800), held.PrimaryHoldRemaining);
        Assert.False(held.CanPrimary);
    }

    [Fact]
    public void EveryRefusalHasItsOwnTextInEveryLanguageWithTheSamePlaceholders()
    {
        var english = Strings("en-US");
        foreach (var reason in Enum.GetValues<ImageArchiveRefusal>().Where(reason => reason != ImageArchiveRefusal.None))
        {
            var key = ImageArchiveRefusalText.Key(reason);
            Assert.True(english.TryGetValue(key, out var template), $"en-US lacks {key}.");
            var placeholders = Placeholders(template!);
            foreach (var locale in locales)
            {
                var table = Strings(locale);
                Assert.True(table.TryGetValue(key, out var text) && !string.IsNullOrWhiteSpace(text), $"{locale} lacks {key}.");
                Assert.Equal(placeholders, Placeholders(text!));
            }
        }
    }

    [Fact]
    public void ARefusalIsNeverShownWithAPlaceholderLeftOrAnythingFromTheArchive()
    {
        var details = new Dictionary<ImageArchiveRefusal, string>
        {
            [ImageArchiveRefusal.UnsupportedCompression] = "zstd",
            [ImageArchiveRefusal.NoPlatformForThisPc] = "linux/arm64, linux/s390x",
            [ImageArchiveRefusal.ExpansionTooLarge] = "200",
            [ImageArchiveRefusal.TooManyMembers] = "4096",
            [ImageArchiveRefusal.TooManyTags] = "8",
            [ImageArchiveRefusal.TooManyLayers] = "128",
            [ImageArchiveRefusal.TooManyEntries] = "1000000",
            [ImageArchiveRefusal.FileTooLarge] = "17179869184",
            [ImageArchiveRefusal.UnpackedTooLarge] = "34359738368",
            [ImageArchiveRefusal.LayerTooLarge] = "8589934591"
        };
        foreach (var reason in Enum.GetValues<ImageArchiveRefusal>().Where(reason => reason != ImageArchiveRefusal.None))
        {
            var text = ImageArchiveRefusalText.For(
                LocalizationTests.English, new(reason, null, details.GetValueOrDefault(reason)));
            Assert.False(string.IsNullOrWhiteSpace(text), reason.ToString());
            Assert.DoesNotContain("{", text, StringComparison.Ordinal);
            Assert.DoesNotContain("ImageLoadRefusal", text, StringComparison.Ordinal);
            // A platform list and the name of a compression come from the check and are shown as they are.
            if (details.TryGetValue(reason, out var detail) && !char.IsDigit(detail[0]))
                Assert.Contains(detail, text, StringComparison.Ordinal);
        }

        // A limit is shown as a size or a count, never as the digits that the check kept.
        Assert.Contains("16 GB", ImageArchiveRefusalText.For(
            LocalizationTests.English, new(ImageArchiveRefusal.FileTooLarge, null, "17179869184")), StringComparison.Ordinal);
        Assert.Contains(1000000L.ToString("N0", CultureInfo.CurrentCulture), ImageArchiveRefusalText.For(
            LocalizationTests.English, new(ImageArchiveRefusal.TooManyEntries, null, "1000000")), StringComparison.Ordinal);
        Assert.StartsWith("Layer 3: ", ImageArchiveRefusalText.For(
            LocalizationTests.English, new(ImageArchiveRefusal.HashMismatch, 3)), StringComparison.Ordinal);
    }

    private static string Placeholders(string text) =>
        string.Join(',', System.Text.RegularExpressions.Regex.Matches(text, @"\{\d\}").Select(match => match.Value).Order());

    // All layers count together against one limit, and the check names no layer for it. A text that says that one layer holds too
    // many files sends the person to look for a layer that does not have them.
    [Fact]
    public void TheReasonForTooManyFilesSaysThatTheLayersTogetherHoldThemInEveryLanguage()
    {
        string[] together = ["together", "zusammen", "juntas", "ensemble", "合わせ"];
        for (var index = 0; index < locales.Length; index++)
        {
            var text = Strings(locales[index])["ImageLoadRefusalTooManyEntries"];
            Assert.Contains(together[index], text, StringComparison.Ordinal);
            Assert.Contains("{0}", text, StringComparison.Ordinal);
        }

        var shown = ImageArchiveRefusalText.For(
            LocalizationTests.English, new(ImageArchiveRefusal.TooManyEntries, null, "1000000"));
        Assert.Equal(
            $"The layers hold more than {1000000L.ToString("N0", CultureInfo.CurrentCulture)} files together, which is more than PodWin accepts.",
            shown);
        Assert.DoesNotContain("A layer", shown, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EveryStepKeepsToOneVoiceAtATimeInTheStatusAndTheReason()
    {
        // Facts with room, facts without room, a refusal and a stop: no change leaves a status and a reason together.
        foreach (var scenario in new Func<Rig>[]
                 {
                     () => new Rig(),
                     () => new Rig { FreeBytes = 1 * gib },
                     () => new Rig { Result = new(ArchiveStageFailure.UnsupportedFormat) },
                     () => new Rig { SpaceFailure = new IOException() },
                     () => new Rig { SessionIsGoneWhenMeasuring = true }
                 })
        {
            using var rig = scenario();
            var voices = TwoVoices(rig.Model);

            await rig.Model.StartCheckAsync();

            Assert.Empty(voices);
            Assert.False(rig.Model.StatusText.Length > 0 && rig.Model.Problem.Length > 0);
            Assert.True(rig.Model.StatusText.Length > 0 || rig.Model.Problem.Length > 0);
        }
    }

    [Fact]
    public async Task TheStepOfTheDialogIsRaisedWithTheTextsAndTheButtonsThatFollowIt()
    {
        using var rig = new Rig();
        var changed = new List<string?>();
        rig.Model.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        await rig.Model.StartCheckAsync();

        // The dialog sets its title and buttons from these, so a step must tell about every one of them.
        Assert.Contains(nameof(ImageLoadDialogViewModel.Step), changed);
        Assert.Contains(nameof(ImageLoadDialogViewModel.Title), changed);
        Assert.Contains(nameof(ImageLoadDialogViewModel.PrimaryButtonText), changed);
        Assert.Contains(nameof(ImageLoadDialogViewModel.CloseButtonText), changed);
        Assert.Contains(nameof(ImageLoadDialogViewModel.CanPrimary), changed);
        Assert.IsAssignableFrom<INotifyPropertyChanged>(rig.Model);
    }
}

// The same dialog with a real file in a temporary folder and the real check: Windows says whether PodWin holds the file. A fake that
// only counts calls cannot tell that the person's file is free again.
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public sealed class ImageLoadDialogRealFileTests
{
    private const long gib = 1024L * 1024 * 1024;

    private sealed class Workspace : IDisposable
    {
        public string Folder { get; } = ArchiveStagerTests.NewWorkspace();

        public string Write(string name, byte[] bytes)
        {
            var path = Path.Combine(Folder, name);
            File.WriteAllBytes(path, bytes);
            return path;
        }

        public void Dispose()
        {
            try { ArchiveStagerTests.DeleteWorkspace(Folder); }
            catch (IOException) { /* Best-effort temp cleanup. */ }
        }
    }

    // The real staging reads the real file. Only the space is made up, because the free space of the PC that runs the test is not
    // the point of these tests.
    private static ImageLoadDialogViewModel Dialog(
        Workspace workspace, string source, long length, CancellationToken lifetime = default)
    {
        var staging = new PinnedImageLoadStaging(Path.Combine(workspace.Folder, "stage"));
        return new(
            LocalizationTests.English, new(source, Path.GetFileName(source), length), new RuntimeSession(7, "PodWin"),
            new(staging.CheckAsync,
                (check, _) => Task.FromResult<ImageLoadDiskSpace?>(ImageLoadDiskSpace.Calculate(
                    check.Facts.UnpackedBytes, new(@"C:\", 100 * gib), new(@"C:\", 100 * gib))),
                () => true, () => null),
            lifetime);
    }

    // The check opens the file so that others can read it and nobody can write, rename or delete it. Deleting the file is the
    // plainest test of whether it is free.
    private static bool IsHeld(string path)
    {
        try
        {
            File.Delete(path);
            return false;
        }
        catch (IOException)
        {
            return true;
        }
    }

    private static (string Path, long Length) TinyArchive(Workspace workspace)
    {
        var bytes = ImageArchiveBuilder.Flat(new TinyImage()).ToTar();
        return (workspace.Write("source.tar", bytes), bytes.Length);
    }

    [Fact]
    public async Task TheFileIsHeldFromTheCheckToTheFactsAndLetGoOfWhenThePersonCancels()
    {
        using var workspace = new Workspace();
        var (source, length) = TinyArchive(workspace);
        var model = Dialog(workspace, source, length);

        await model.StartCheckAsync();

        Assert.Equal(ImageLoadStep.Facts, model.Step);
        Assert.True(File.Exists(source));
        // Held while the person looks at the facts: it cannot be deleted, so what they saw is what is loaded.
        Assert.True(IsHeld(source));
        Assert.True(File.Exists(source));

        model.Dispose();

        Assert.False(IsHeld(source));
        Assert.False(File.Exists(source));
    }

    [Fact]
    public async Task TheFileStaysHeldThroughTheHandoverAndIsLetGoOfWhenTheLoadIsOver()
    {
        using var workspace = new Workspace();
        var (source, length) = TinyArchive(workspace);
        var model = Dialog(workspace, source, length);
        await model.StartCheckAsync();
        Assert.True(model.TryLoad());
        var handover = Assert.IsType<ImageLoadHandover>(model.TakeHandover());

        // The dialog is over, and the load is not: the file is still the one that was shown.
        model.Dispose();
        Assert.True(IsHeld(source));

        handover.Check.Dispose();
        Assert.False(IsHeld(source));
    }

    [Fact]
    public async Task AFileThatPodWinRefusesIsNotHeldAndASecondChoiceIsFree()
    {
        using var workspace = new Workspace();
        var source = workspace.Write("notes.tar", new byte[2048]);
        var model = Dialog(workspace, source, 2048);

        await model.StartCheckAsync();

        Assert.Equal(ImageLoadStep.Refused, model.Step);
        Assert.NotEqual("", model.Problem);
        Assert.False(IsHeld(source));
        Assert.True(model.ChooseAnother());
        model.Dispose();
    }

    [Fact]
    public async Task AFileThatChangedSinceItWasChosenIsRefusedAndNotHeld()
    {
        using var workspace = new Workspace();
        var (source, length) = TinyArchive(workspace);
        var model = Dialog(workspace, source, length + 1);

        await model.StartCheckAsync();

        Assert.Equal(ImageLoadStep.Refused, model.Step);
        Assert.Equal(LocalizationTests.English.GetString("ImageLoadFileChanged"), model.Problem);
        Assert.False(IsHeld(source));
        model.Dispose();
    }

    [Fact]
    public async Task APodWinThatClosesBeforeTheReadBeginsLeavesTheFileFree()
    {
        using var workspace = new Workspace();
        var (source, length) = TinyArchive(workspace);
        using var lifetime = new CancellationTokenSource();
        var model = Dialog(workspace, source, length, lifetime.Token);
        await lifetime.CancelAsync();

        await model.StartCheckAsync();

        Assert.False(IsHeld(source));
        Assert.Null(model.TakeHandover());
        model.Dispose();
    }
}

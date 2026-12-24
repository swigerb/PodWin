using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using PodWin.Core;
using PodWin.Core.Archives;

namespace PodWin.Presentation;

/// <summary>The steps of the dialog of Load archive.</summary>
public enum ImageLoadStep
{
    /// <summary>The file, its size and the session. Nothing has been read.</summary>
    Choose,

    /// <summary>The file is read, with progress in bytes and a Stop that answers at once.</summary>
    Checking,

    /// <summary>What the file holds, the space that loading needs, and the consent to load it.</summary>
    Facts,

    /// <summary>PodWin does not load this file, and says why.</summary>
    Refused
}

/// <summary>How the dialog ended. Nothing is loaded unless it ended with <see cref="Load"/>.</summary>
public enum ImageLoadDialogResult { None, Load, ChooseAnother }

/// <summary>
/// What the dialog asks of the window, as calls, so that a test gives it the order of calls that the app really has.
/// </summary>
/// <param name="Check">Reads the file once, in full. An accepted file stays open until its check is disposed.</param>
/// <param name="MeasureSpace">Measures the drives for the checked file, or gives null when the session is gone.</param>
/// <param name="SessionIsCurrent">Whether the session that the person chose is still the running one.</param>
/// <param name="ListedImages">The images of the last list that the window read, or null when it has none.</param>
public sealed record ImageLoadDialogPorts(
    Func<ImageLoadRequest, IProgress<ArchiveCopyProgress>, CancellationToken, Task<ImageArchiveCheckResult>> Check,
    Func<IImageArchiveCheck, CancellationToken, Task<ImageLoadDiskSpace?>> MeasureSpace,
    Func<bool> SessionIsCurrent,
    Func<IReadOnlyList<ImageSummary>?> ListedImages);

/// <summary>
/// What the person agreed to load: the check, which holds the file open, and the space that was measured for it. The one who takes
/// it is the one who disposes the check, when the load is over.
/// </summary>
public sealed record ImageLoadHandover(IImageArchiveCheck Check, ImageLoadDiskSpace Space);

/// <summary>
/// The two steps of Load archive in one dialog: nothing is read before the person chooses Check file, and nothing is copied or
/// loaded before they have seen what the file holds and the space that it needs and chosen Load. This model owns the check, and
/// with it the open file, from the first read to the end: it lets go of it when the person stops, cancels, chooses another file,
/// or PodWin closes, and it gives it away only with Load. What the person saw is what is handed over. The window creates the model
/// and disposes it after the dialog has closed, so every way out ends in <see cref="Dispose"/>.
/// </summary>
/// <param name="stepGuard">
/// How long the first button stays off after a change of step. The window gives the double-click time of Windows. Without one,
/// the double-click time that Windows has by default holds the button.
/// </param>
public sealed partial class ImageLoadDialogViewModel(
    IUiStrings strings, ImageArchivePick pick, RuntimeSession target, ImageLoadDialogPorts ports, CancellationToken lifetime,
    StepGuard? stepGuard = null)
    : ObservableObject, IDisposable
{
    private const string checkingPhase = "Checking";
    private const string stoppingPhase = "Stopping";
    private const string stoppedPhase = "Stopped";
    private const string checkedPhase = "Checked";

    private readonly Lock gate = new();
    private readonly StepGuard guard = stepGuard ?? StepGuard.Standard();
    private CancellationTokenSource? scan;
    private IImageArchiveCheck? check;
    private ImageLoadDiskSpace? space;
    private ImageLoadHandover? handover;
    private ArchiveCopyProgress? latestProgress;
    private int generation;
    private bool disposed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsChoose))]
    [NotifyPropertyChangedFor(nameof(IsChecking))]
    [NotifyPropertyChangedFor(nameof(IsFacts))]
    [NotifyPropertyChangedFor(nameof(IsRefused))]
    [NotifyPropertyChangedFor(nameof(ShowsFile))]
    [NotifyPropertyChangedFor(nameof(Title))]
    [NotifyPropertyChangedFor(nameof(PrimaryButtonText))]
    [NotifyPropertyChangedFor(nameof(CloseButtonText))]
    [NotifyPropertyChangedFor(nameof(CanCheck))]
    [NotifyPropertyChangedFor(nameof(CanLoad))]
    [NotifyPropertyChangedFor(nameof(CanPrimary))]
    [NotifyPropertyChangedFor(nameof(ShowsPrimary))]
    public partial ImageLoadStep Step { get; private set; }

    /// <summary>
    /// The progress while the file is read, and what the dialog says about a check that was stopped or finished. Of this and
    /// <see cref="Problem"/> at most one has text at a time, so a moment has one voice.
    /// </summary>
    [ObservableProperty]
    public partial string StatusText { get; private set; } = "";

    // The status carries a byte count that keeps changing, so assistive technology is told when the step changes and not for
    // every count.
    [ObservableProperty]
    public partial string StatusPhase { get; private set; } = "";

    [ObservableProperty]
    public partial double ProgressValue { get; private set; }

    /// <summary>
    /// Why the file is not loaded, or why Load is off. It stays in the line above the buttons that it explains, so it does not
    /// scroll out of view.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem))]
    public partial string Problem { get; private set; } = "";

    /// <summary>What the file holds and the space that loading it needs, once it is checked.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<PropertyRow> Facts { get; private set; } = [];

    /// <summary>The warnings about this file: another architecture, and the tags that the list shows on an image already.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotes))]
    public partial IReadOnlyList<string> Notes { get; private set; } = [];

    // A check that was stopped still runs until it notices. The next one does not start before the first has ended.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCheck))]
    [NotifyPropertyChangedFor(nameof(CanPrimary))]
    public partial bool IsScanRunning { get; private set; }

    public ImageLoadDialogResult Result { get; private set; }

    public string FileName => pick.FileName;
    public string FileSize => BinarySizeFormatter.Format(pick.Length, CultureInfo.CurrentCulture);
    public string SessionName => target.Name;
    public string ChooseNote => strings.GetString("ImageLoadDialogChooseNote");

    /// <summary>The file and the session, which the steps before the facts show. They are what the person chose.</summary>
    public IReadOnlyList<PropertyRow> FileRows =>
    [
        new("File", strings.GetString("ImageLoadRowFile"), FileName),
        new("Size", strings.GetString("ImageLoadRowSize"), FileSize),
        new("Session", strings.GetString("ImageLoadRowSession"), SessionName)
    ];

    /// <summary>The consent: the exact file, its size and the session, and what loading does to the session.</summary>
    public string ConsentText => string.Format(
        CultureInfo.CurrentCulture, strings.GetString("ImageLoadConfirmMessage"), FileName, FileSize, SessionName);

    public bool IsChoose => Step == ImageLoadStep.Choose;
    public bool IsChecking => Step == ImageLoadStep.Checking;
    public bool IsFacts => Step == ImageLoadStep.Facts;
    public bool IsRefused => Step == ImageLoadStep.Refused;

    /// <summary>The file and the session show in every step but the facts, whose consent names them in a sentence.</summary>
    public bool ShowsFile => Step != ImageLoadStep.Facts;
    public bool HasProblem => Problem.Length > 0;
    public bool HasNotes => Notes.Count > 0;

    public string Title => strings.GetString(Step switch
    {
        ImageLoadStep.Facts => "ImageLoadConfirmTitle",
        ImageLoadStep.Refused => "ImageLoadFailedTitle",
        _ => "ImageLoadDialogTitle"
    });

    /// <summary>
    /// The text of the first button. While the file is read it is empty, and an empty text takes the button away, so that Stop is
    /// the only one.
    /// </summary>
    public string PrimaryButtonText => Step switch
    {
        ImageLoadStep.Choose => strings.GetString("ImageLoadCheckButton"),
        ImageLoadStep.Facts => strings.GetString("ImageLoadConfirmButton"),
        ImageLoadStep.Refused => strings.GetString("ImageLoadChooseAnotherButton"),
        _ => ""
    };

    /// <summary>Cancel in every step but one: while the file is read, the same button is Stop.</summary>
    public string CloseButtonText => strings.GetString(IsChecking ? "ImageLoadStopButton" : "ImageLoadCancelButton");

    /// <summary>The first button is there in the steps that have a next thing to do, and not while the file is read.</summary>
    public bool ShowsPrimary => PrimaryButtonText.Length > 0;

    public bool CanCheck => Step == ImageLoadStep.Choose && !IsScanRunning && !disposed;

    // Load is on only for a result that says that every drive has what it needs. A space that is unknown is never guessed.
    public bool CanLoad => Step == ImageLoadStep.Facts && check is not null && space is { IsEnough: true };

    /// <summary>
    /// The first button is on when its step has something to do, and a moment after the step changed. The button of the next step
    /// is in the same place as this one, so a double click on Check file must not reach Load: the second click finds the button
    /// off, and nothing is read or loaded by it.
    /// </summary>
    public bool CanPrimary => !guard.IsHolding && Step switch
    {
        ImageLoadStep.Choose => CanCheck,
        ImageLoadStep.Facts => CanLoad,
        ImageLoadStep.Refused => true,
        _ => false
    };

    /// <summary>How long the first button stays off, from now. The dialog turns it on again after this.</summary>
    public TimeSpan PrimaryHoldRemaining => guard.Remaining;

    /// <summary>The hold ran out, so the first button is asked again whether it is on.</summary>
    public void PrimaryHoldEnded() => OnPropertyChanged(nameof(CanPrimary));

    /// <summary>
    /// The guard of the first button. The dialog tells it when a pointer presses that button, and asks it before a click acts, so
    /// that the second click of a double click does not reach Load also when this thread handles it after the hold.
    /// </summary>
    public StepGuard Guard => guard;

    partial void OnStepChanged(ImageLoadStep value) => guard.Start();

    /// <summary>
    /// Reads the file. Nothing was read before this. Stop answers at once, and a second check does not start while the
    /// first one still runs.
    /// </summary>
    public async Task StartCheckAsync()
    {
        CancellationTokenSource source;
        int mine;
        lock (gate)
        {
            if (disposed || !CanCheck)
                return;
            if (!ports.SessionIsCurrent())
            {
                Refuse(strings.GetString("ImageLoadUnavailable"));
                return;
            }
            source = scan = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
            mine = ++generation;
            Interlocked.Exchange(ref latestProgress, null);
            IsScanRunning = true;
            Problem = "";
            ProgressValue = 0;
            StatusText = CheckingText(0);
            StatusPhase = checkingPhase;
            Step = ImageLoadStep.Checking;
        }

        ImageArchiveCheckResult result;
        try
        {
            result = await ports.Check(
                new(pick.Path, pick.FileName, pick.Length),
                new LatestProgress(value => Interlocked.Exchange(ref latestProgress, value)), source.Token);
        }
        catch (OperationCanceledException)
        {
            result = new(ArchiveStageFailure.Canceled);
        }
        catch (Exception)
        {
            result = new(ArchiveStageFailure.Failed);
        }

        if (!IsCurrent(mine))
        {
            // Stopped, or the dialog went away while the file was read: nobody wants the check, and the file is let go.
            result.Check?.Dispose();
            EndScan(mine);
            return;
        }
        if (result.Check is not { } accepted)
        {
            lock (gate)
                ShowCheckFailure(result);
            EndScan(mine);
            return;
        }

        ImageLoadDiskSpace? measured = null;
        var spaceKnown = false;
        var sessionGone = false;
        try
        {
            measured = await ports.MeasureSpace(accepted, source.Token);
            spaceKnown = measured is not null;
            sessionGone = measured is null;
        }
        catch (OperationCanceledException)
        {
            accepted.Dispose();
            lock (gate)
            {
                if (IsCurrentLocked(mine))
                    ShowCheckFailure(new(ArchiveStageFailure.Canceled));
            }
            EndScan(mine);
            return;
        }
        catch (Exception)
        {
            // Without the numbers nothing is guessed: the facts show and Load stays off.
        }

        lock (gate)
        {
            if (!IsCurrentLocked(mine))
            {
                accepted.Dispose();
            }
            else if (sessionGone)
            {
                accepted.Dispose();
                Refuse(strings.GetString("ImageLoadUnavailable"));
            }
            else
            {
                check = accepted;
                space = spaceKnown ? measured : null;
                ShowFacts(accepted.Facts, space);
                Step = ImageLoadStep.Facts;
            }
        }
        EndScan(mine);
    }

    /// <summary>
    /// Stops the check at once. The dialog is back at the first step the moment this returns, and the file is let go as soon as
    /// the read notices.
    /// </summary>
    public void Stop()
    {
        CancellationTokenSource? source;
        lock (gate)
        {
            if (disposed || Step != ImageLoadStep.Checking)
                return;
            source = scan;
            Step = ImageLoadStep.Choose;
            ProgressValue = 0;
            StatusText = strings.GetString("ImageLoadDialogStopping");
            StatusPhase = stoppingPhase;
        }
        // The dialog is back at the first step before the read is told, so a read that ends the moment it is told ends into the
        // step that the person already sees. Canceling can run the end of the read on this thread, so it is done outside the gate.
        source?.Cancel();
    }

    /// <summary>Samples the progress of the read. The window calls it on a timer, so that a fast reader cannot flood the screen.</summary>
    public void UpdateProgress()
    {
        if (Step != ImageLoadStep.Checking || Interlocked.Exchange(ref latestProgress, null) is not { } update)
            return;
        StatusText = CheckingText(update.BytesCopied);
        ProgressValue = update.TotalBytes > 0 ? Math.Clamp(100.0 * update.BytesCopied / update.TotalBytes, 0, 100) : 0;
    }

    /// <summary>
    /// Chooses Load: the facts that were shown and the space that was measured for them are handed over, and the dialog lets go of
    /// the check. Nothing is read again from the file name.
    /// </summary>
    /// <returns>True when the dialog closes with the handover. False when it stays: the session changed, or Load is off.</returns>
    public bool TryLoad()
    {
        lock (gate)
        {
            if (disposed || !CanLoad)
                return false;
            if (!ports.SessionIsCurrent())
            {
                check!.Dispose();
                check = null;
                space = null;
                Refuse(strings.GetString("ImageLoadRefusedStale"));
                return false;
            }
            handover = new(check!, space!);
            check = null;
            space = null;
            Result = ImageLoadDialogResult.Load;
            return true;
        }
    }

    /// <summary>Chooses another file after a refusal: the dialog closes, and the window asks for a file again.</summary>
    public bool ChooseAnother()
    {
        lock (gate)
        {
            if (disposed || Step != ImageLoadStep.Refused)
                return false;
            Result = ImageLoadDialogResult.ChooseAnother;
            return true;
        }
    }

    /// <summary>The handover of a Load, once. Whoever takes it disposes its check when the load is over.</summary>
    public ImageLoadHandover? TakeHandover()
    {
        lock (gate)
        {
            var taken = handover;
            handover = null;
            return taken;
        }
    }

    /// <summary>
    /// Lets go of the file on every way out: cancels a read that runs, and disposes a check that was not handed over. A handover
    /// that nobody took is a way out too, so its check is let go of here. The one who takes a handover takes it before this.
    /// </summary>
    public void Dispose()
    {
        CancellationTokenSource? source;
        lock (gate)
        {
            if (disposed)
                return;
            disposed = true;
            source = scan;
            check?.Dispose();
            check = null;
            space = null;
            handover?.Check.Dispose();
            handover = null;
        }
        // The model is disposed first, so a read that ends the moment that it is told finds nobody who wants its check.
        source?.Cancel();
    }

    private bool IsCurrent(int mine)
    {
        lock (gate)
            return IsCurrentLocked(mine);
    }

    // The gate is held.
    private bool IsCurrentLocked(int mine) => !disposed && mine == generation && Step == ImageLoadStep.Checking;

    // The read has really ended, which is when the next check may start and the source of its cancellation can go.
    private void EndScan(int mine)
    {
        lock (gate)
        {
            if (mine != generation)
                return;
            scan?.Dispose();
            scan = null;
            IsScanRunning = false;
            if (Step == ImageLoadStep.Choose && !disposed)
            {
                StatusText = strings.GetString("ImageLoadDialogStopped");
                StatusPhase = stoppedPhase;
            }
        }
    }

    // The gate is held. The status goes before the reason comes, so that no moment has both.
    private void Refuse(string reason)
    {
        StatusText = "";
        StatusPhase = "";
        Problem = reason;
        Facts = [];
        Notes = [];
        Step = ImageLoadStep.Refused;
    }

    // The gate is held.
    private void ShowCheckFailure(ImageArchiveCheckResult result)
    {
        if (result.StalePlan)
        {
            Refuse(strings.GetString("ImageLoadFileChanged"));
            return;
        }
        if (result.Failure == ArchiveStageFailure.Canceled)
        {
            // Stopped by a window that closes. Nothing to say.
            StatusText = "";
            StatusPhase = "";
            Step = ImageLoadStep.Choose;
            return;
        }
        Refuse(result switch
        {
            { Refusal: { } refusal } => ImageArchiveRefusalText.For(strings, refusal),
            { Failure: ArchiveStageFailure.TooLarge } => strings.GetString("ImageLoadTooLarge"),
            { Failure: ArchiveStageFailure.InvalidPath or ArchiveStageFailure.ReparsePoint or ArchiveStageFailure.NotFile or
                ArchiveStageFailure.NotDisk } => strings.GetString("ImageLoadSourceRejected"),
            { Failure: ArchiveStageFailure.UnsupportedFormat } => strings.GetString("ImageLoadUnsupportedFormat"),
            _ => strings.GetString("ImageLoadSourceUnreadable")
        });
    }

    // The gate is held.
    private void ShowFacts(ImageArchiveFacts facts, ImageLoadDiskSpace? measured)
    {
        var culture = CultureInfo.CurrentCulture;
        var drives = measured is null
            ? strings.GetString("ImageLoadFactSpaceUnknown")
            : string.Join(Environment.NewLine, measured.Volumes.Select(volume => ImageLoadSpaceText.Drive(strings, volume)));
        // The tags are shown the way the list will show them after the load, because Docker reads every spelling of a name as
        // one name: docker.io/library/nginx:latest in the archive is nginx:latest in the list, and the dialog says nginx:latest.
        var names = facts.Tags
            .Select(tag => ImageReferenceName.Listed(tag))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
        Facts =
        [
            new("Format", strings.GetString("ImageLoadFactFormat"), FormatText(facts)),
            new("Tags", strings.GetString("ImageLoadFactTags"), string.Join(Environment.NewLine, names), IsMonospace: true),
            new("System", strings.GetString("ImageLoadFactSystem"), Platform(facts)),
            new("Layers", strings.GetString("ImageLoadFactLayers"), facts.LayerCount.ToString("N0", culture)),
            new("Unpacked", strings.GetString("ImageLoadFactUnpacked"),
                BinarySizeFormatter.Format(facts.UnpackedBytes, culture)),
            new("Space", strings.GetString("ImageLoadFactSpace"), drives)
        ];

        var notes = new List<string>();
        if (facts.ThisPc == ArchitectureSupport.NotSupported)
            notes.Add(string.Format(culture, strings.GetString("ImageLoadArchitectureOther"), Platform(facts)));
        else if (facts.ThisPc == ArchitectureSupport.Unknown)
            notes.Add(strings.GetString("ImageLoadArchitectureUnknown"));
        // A tag that the last list shows on an image will point to the loaded image, whichever way the archive spells it and the
        // list shows it. Without a list, nothing is claimed.
        if (ports.ListedImages() is { } listed)
        {
            var onImages = listed.Select(image => ImageReferenceName.Listed(image)).OfType<string>().ToHashSet(StringComparer.Ordinal);
            notes.AddRange(names
                .Where(onImages.Contains)
                .Select(name => string.Format(culture, strings.GetString("ImageLoadTagMoves"), name)));
        }
        Notes = notes;

        // One voice: a reason that keeps Load off is the line, and without one the line says that the check is done. The status
        // is set first, so that no moment has both.
        var problem = measured switch
        {
            null => strings.GetString("ImageLoadSpaceUnknown"),
            { IsEnough: false } => ImageLoadSpaceText.NotEnough(strings, measured),
            _ => ""
        };
        ProgressValue = 0;
        (StatusText, StatusPhase) = problem.Length > 0 ? ("", "") : (strings.GetString("ImageLoadDialogChecked"), checkedPhase);
        Problem = problem;
    }

    private string FormatText(ImageArchiveFacts facts)
    {
        var format = strings.GetString(facts.Format switch
        {
            ImageArchiveFormat.Flat => "ImageLoadFormatFlat",
            ImageArchiveFormat.DockerBlobs => "ImageLoadFormatDockerBlobs",
            ImageArchiveFormat.DockerLegacy => "ImageLoadFormatDockerLegacy",
            _ => "ImageLoadFormatOciLayout"
        });
        List<string> parts = [format];
        if (facts.Compression.HasFlag(ImageArchiveCompression.Archive))
            parts.Add(strings.GetString("ImageLoadCompressionArchive"));
        if (facts.Compression.HasFlag(ImageArchiveCompression.Layers))
            parts.Add(strings.GetString("ImageLoadCompressionLayers"));
        return string.Join(" · ", parts);
    }

    private static string Platform(ImageArchiveFacts facts) =>
        facts.Variant is { Length: > 0 } variant
            ? $"{facts.System}/{facts.Architecture}/{variant}"
            : $"{facts.System}/{facts.Architecture}";

    private string CheckingText(long read) =>
        string.Format(CultureInfo.CurrentCulture, strings.GetString("ImageLoadProgressChecking"),
            BinarySizeFormatter.Format(read, CultureInfo.CurrentCulture));

    private sealed class LatestProgress(Action<ArchiveCopyProgress> report) : IProgress<ArchiveCopyProgress>
    {
        public void Report(ArchiveCopyProgress value) => report(value);
    }
}

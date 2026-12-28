using System.ComponentModel;
using System.Globalization;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class VolumeCreateViewModelTests
{
    private static readonly RuntimeSession session = new(69, "UI smoke");
    private static readonly RuntimeCapabilityContext capable = new(
        "3.1.0", "3.1.0", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);
    private static readonly RuntimeCapabilityContext older = new(
        "3.0.4", null, null, 26100, RuntimeArchitecture.X64, RuntimeChannel.Direct);

    [Fact]
    public void AFreshFormAsksForANameAndSaysNothingBesideUntouchedFields()
    {
        var form = Form("alpha");

        Assert.False(form.IsReviewEnabled);
        Assert.Equal("Enter a volume name.", form.ReviewHint);
        Assert.Equal(new VolumeCreateMessages(), form.Messages);
        Assert.Equal(new("", VolumeType.Guest, 0), form.Request);
        Assert.Equal(10, form.SizeGigabytes);
        Assert.Null(form.ReviewContent);
        Assert.Equal(["Enter a volume name."], form.CurrentMessages);
        Assert.Equal(FormField.Name, form.Review.Field);
        Assert.Equal("Go to field: Volume name", form.Review.LinkName);
    }

    [Fact]
    public void ANameThatWslcAcceptsEnablesReviewOfAGuestVolumeWithoutASize()
    {
        var form = Form("alpha");

        form.Name = "data-1.v2_x";

        Assert.True(form.IsReviewEnabled);
        Assert.Equal("", form.ReviewHint);
        Assert.Equal(new("data-1.v2_x", VolumeType.Guest, 0), form.Request);
        var review = Assert.IsType<ConsentContent>(form.ReviewContent);
        Assert.Equal("Create volume data-1.v2_x?", review.Title);
    }

    [Theory]
    [InlineData("-data")]
    [InlineData(".data")]
    [InlineData("_data")]
    [InlineData("da ta")]
    [InlineData("data/x")]
    [InlineData("daté")]
    [InlineData("data\n")]
    public void ANameThatWslcRefusesIsExplainedBesideTheNameField(string name)
    {
        var form = Form("alpha");

        form.Name = name;

        const string message = "Start the name with a letter or digit. Use only the letters a to z and A to Z, digits, underscores (_), periods (.) or hyphens (-).";
        Assert.False(form.IsReviewEnabled);
        Assert.Equal(message, form.Messages.Name);
        Assert.Equal("To continue, check this field: Volume name", form.ReviewHint);
        Assert.Equal(FormField.Name, form.Review.Field);
        // The reason is said once: beside the field, and not again beside Review.
        Assert.Single(form.CurrentMessages, line => line == message);
        Assert.Equal("", form.Messages.Size);
        Assert.Null(form.ReviewContent);
    }

    [Fact]
    public void ANameOver255CharactersAndAnExistingNameAreRefusedWithTheirOwnMessages()
    {
        var form = Form("alpha", "Beta");

        form.Name = new string('a', 256);
        Assert.Equal("Use at most 255 characters.", form.Messages.Name);
        form.Name = new string('a', 255);
        Assert.True(form.IsReviewEnabled);

        form.Name = "alpha";
        Assert.False(form.IsReviewEnabled);
        Assert.Equal("A volume named alpha already exists. Choose another name.", form.Messages.Name);

        form.Name = "beta";
        Assert.False(form.IsReviewEnabled);
        Assert.Equal(
            "A volume with this name in other capitalization already exists. Choose another name.",
            form.Messages.Name);
    }

    [Fact]
    public void AVhdVolumeNeedsAWholeSizeFrom1To1024AndAGuestVolumeIgnoresTheBox()
    {
        var form = Form("alpha");
        form.Name = "data";

        form.TypeIndex = 1;
        Assert.True(form.IsVhd);
        Assert.True(form.IsReviewEnabled);
        Assert.Equal(new("data", VolumeType.Vhd, 10), form.Request);

        form.SizeGigabytes = null;
        Assert.False(form.IsReviewEnabled);
        Assert.Equal("Enter a whole number from 1 to 1,024.", form.Messages.Size);
        Assert.Equal("To continue, check this field: Maximum size (GB)", form.ReviewHint);
        Assert.Equal(FormField.Size, form.Review.Field);
        Assert.Equal("", form.Messages.Name);

        form.SizeGigabytes = 1024;
        Assert.True(form.IsReviewEnabled);
        Assert.Equal(new("data", VolumeType.Vhd, 1024), form.Request);

        form.SizeGigabytes = null;
        form.TypeIndex = 0;
        Assert.True(form.IsReviewEnabled);
        Assert.Equal(new("data", VolumeType.Guest, 0), form.Request);
        Assert.Equal("", form.Messages.Size);
    }

    [Fact]
    public void ChangingTheTypeChangesTheExplanationAndTellsTheBindings()
    {
        var form = Form("alpha");
        var changed = new List<string?>();
        ((INotifyPropertyChanged)form).PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        Assert.Equal("Data lives inside the session's disk.", form.TypeExplanation);
        form.TypeIndex = 1;

        Assert.Equal("A separate virtual disk on this PC with a fixed maximum size.", form.TypeExplanation);
        Assert.Contains(nameof(VolumeCreateViewModel.IsVhd), changed);
        Assert.Contains(nameof(VolumeCreateViewModel.TypeExplanation), changed);
        Assert.Contains(nameof(VolumeCreateViewModel.IsReviewEnabled), changed);
    }

    [Fact]
    public void AnOlderClientSaysItOnceForTheWholeFormAndBlocksReview()
    {
        var form = new VolumeCreateViewModel(LocalizationTests.English, Inventory("alpha"), older, null);

        form.Name = "data";

        Assert.False(form.IsReviewEnabled);
        Assert.Equal("", form.Messages.General);
        Assert.Equal(["Creating volumes needs WSLc 3.1.0 or later."], form.CurrentMessages);
        Assert.False(form.Review.HasLink);
        Assert.Equal("", form.Messages.Name);
        Assert.Equal("Creating volumes needs WSLc 3.1.0 or later.", form.ReviewHint);
    }

    [Fact]
    public void TheReviewNamesTheSessionTheExactNameTheTypeAndEveryOptionThatIsSent()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            var form = FormWithFree(100L << 30, "alpha");
            form.Name = "data";

            var guest = Assert.IsType<ConsentContent>(form.ReviewContent);
            Assert.Equal(
                [new("Session", "UI smoke"), new("Volume", "data"), new("Type", "Guest volume")],
                guest.Fields.ToArray());
            Assert.Equal(ConsentTone.Informational, guest.Tone);

            form.TypeIndex = 1;
            form.SizeGigabytes = 10;
            var vhd = Assert.IsType<ConsentContent>(form.ReviewContent);
            Assert.Equal(
                [
                    new("Session", "UI smoke"), new("Volume", "data"), new("Type", "VHD volume"),
                    new("Maximum size", "10 GB (10,737,418,240 bytes)"),
                    new("Free space on the session's drive", "100 GB")
                ],
                vhd.Fields.ToArray());
            Assert.Equal(ConsentTone.Informational, vhd.Tone);
            Assert.DoesNotContain("larger than the free space", vhd.Explanation, StringComparison.Ordinal);
            Assert.Equal("Create volume", vhd.PrimaryButton);
            Assert.Equal("Cancel", vhd.CloseButton);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Theory]
    [InlineData(8L << 30, ConsentTone.Caution, "8 GB")]
    [InlineData(10L << 30, ConsentTone.Informational, "10 GB")]
    [InlineData(null, ConsentTone.Informational, "Not known")]
    public void OnlyAVhdLargerThanTheFreeSpaceWarnsAndAnUnknownFreeSpaceIsSaidSo(
        long? freeBytes, ConsentTone tone, string freeText)
    {
        var form = FormWithFree(freeBytes, "alpha");
        form.Name = "data";
        form.TypeIndex = 1;
        form.SizeGigabytes = 10;

        var review = Assert.IsType<ConsentContent>(form.ReviewContent);

        Assert.Equal(tone, review.Tone);
        Assert.Equal(freeText, review.Fields.Single(field => field.Label == "Free space on the session's drive").Value);
        Assert.Equal(tone == ConsentTone.Caution,
            review.Explanation.Contains("larger than the free space", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(1d, 1)]
    [InlineData(10d, 10)]
    [InlineData(1024d, 1024)]
    [InlineData(0d, null)]
    [InlineData(1025d, null)]
    [InlineData(-3d, null)]
    [InlineData(2.5d, null)]
    [InlineData(double.NaN, null)]
    [InlineData(double.PositiveInfinity, null)]
    public void TheNumberBoxNeverTruncatesASizeSilently(double value, int? expected) =>
        Assert.Equal(expected, VolumeSizeInput.FromNumberBox(value));

    [Fact]
    public void TheMessagesFollowTheOrderOfTheForm()
    {
        var messages = new VolumeCreateMessages(General: "g", Name: "n1\nn2", Size: "s");

        Assert.Equal(["g", "n1", "n2", "s"], messages.ToLines().ToArray());
    }

    [Fact]
    public void CanCreateFollowsTheCurrentListTheCapabilityAndWhatPodWinIsRunning()
    {
        var model = new VolumesViewModel(LocalizationTests.English);
        model.CanRefresh = true;
        Assert.False(model.CanCreate);
        Assert.Equal("", model.CreateUnavailableReason);

        model.SetSessionConnected(true, session);
        model.IsOwnedSession = true;
        Assert.False(model.CanCreate);
        Assert.Equal("Read the volume inventory first, so PodWin can check the name.", model.CreateUnavailableReason);
        Assert.Null(model.CreateForm());

        model.Apply(Inventory("alpha"), capable);
        Assert.True(model.CanCreate);
        Assert.Equal("", model.CreateUnavailableReason);
        Assert.Equal(session, Assert.IsType<VolumeCreateViewModel>(model.CreateForm()).Session);

        var changed = new List<string?>();
        ((INotifyPropertyChanged)model).PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        model.CanRefresh = false;
        Assert.False(model.CanCreate);
        Assert.Equal("", model.CreateUnavailableReason);
        Assert.Contains(nameof(VolumesViewModel.CanCreate), changed);
        Assert.Contains(nameof(VolumesViewModel.CreateUnavailableReason), changed);
        Assert.Null(model.CreateForm());
        model.CanRefresh = true;

        model.Apply(Inventory("alpha"), older);
        Assert.False(model.CanCreate);
        Assert.Equal("Creating volumes needs WSLc 3.1.0 or later.", model.CreateUnavailableReason);

        model.Apply(Inventory("alpha"), capable);
        model.SetSessionConnected(false);
        Assert.False(model.CanCreate);
        Assert.Equal("", model.CreateUnavailableReason);
    }

    [Fact]
    public async Task AStaleListTurnsCreateOffWithAReasonAndAReadTurnsItBackOn()
    {
        var model = ReadyModel("alpha");
        var changed = new List<string?>();
        ((INotifyPropertyChanged)model).PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        await Assert.ThrowsAsync<IOException>(() => RunOperationAsync(model, () => model.ReadMutationInventoryAsync(
            _ => Task.FromException<VolumeInventory>(new IOException()), capable, default)));

        Assert.False(model.CanCreate);
        Assert.Equal("Read the volume inventory first, so PodWin can check the name.", model.CreateUnavailableReason);
        Assert.Contains(nameof(VolumesViewModel.CanCreate), changed);

        await RunOperationAsync(model, () => model.ReadMutationInventoryAsync(
            _ => Task.FromResult(Inventory("alpha")), capable, default));
        Assert.True(model.CanCreate);
    }

    [Fact]
    public async Task OnlyTheSessionThatPodWinCreatedCanCreateAVolumeAndTheReasonIsSaidAsTextOnThePage()
    {
        var model = new VolumesViewModel(LocalizationTests.English);
        model.CanRefresh = true;
        model.SetSessionConnected(true, session);
        model.Apply(Inventory("alpha"), capable);
        const string owner = "Creating a volume needs a running session that PodWin created. Create or connect it in session controls.";

        // Any other session: the list is current and the client is new enough, and the button stays off. Reading again
        // can't change that, so the page says it at once.
        Assert.False(model.CanCreate);
        Assert.Equal(owner, model.CreateUnavailableReason);
        Assert.Equal(owner, model.CreateNotice);
        Assert.True(model.IsCreateNoticeVisible);
        Assert.Null(model.CreateForm());

        // A call that doesn't come from the button plans nothing, asks nothing and runs nothing.
        var created = await RunOperationAsync(model, () => model.CreateAsync(
            new("beta"),
            (_, _) => throw new InvalidOperationException("The review must not open."),
            (_, _, _) => throw new InvalidOperationException("Nothing may run."),
            _ => throw new InvalidOperationException("Nothing may be read."),
            capable, default));
        Assert.False(created);
        Assert.Equal(new(OutcomeSeverity.Informational, "Volume not created", owner + " Nothing was changed.", false),
            model.Outcome.Current);

        // The session that PodWin created: the form opens, and the text is gone.
        var changed = new List<string?>();
        ((INotifyPropertyChanged)model).PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        model.IsOwnedSession = true;
        Assert.True(model.CanCreate);
        Assert.Equal("", model.CreateUnavailableReason);
        Assert.Equal("", model.CreateNotice);
        Assert.False(model.IsCreateNoticeVisible);
        Assert.NotNull(model.CreateForm());
        foreach (var property in new[]
            { nameof(VolumesViewModel.CanCreate), nameof(VolumesViewModel.CreateUnavailableReason),
                nameof(VolumesViewModel.CreateNotice), nameof(VolumesViewModel.IsCreateNoticeVisible) })
            Assert.Contains(property, changed);

        // Another session is not the owner until the window says so, and a disconnect leaves nothing behind.
        model.SetSessionConnected(true, new RuntimeSession(70, "Other"));
        Assert.False(model.IsOwnedSession);
        Assert.False(model.CanCreate);
        model.IsOwnedSession = true;
        model.SetSessionConnected(false);
        Assert.False(model.IsOwnedSession);
        Assert.Equal("", model.CreateNotice);
    }

    [Fact]
    public async Task AnOwnerThatStopsAfterTheReviewStopsTheCommand()
    {
        var model = ReadyModel("alpha");

        var created = await RunOperationAsync(model, () => model.CreateAsync(
            new("beta"),
            (_, _) =>
            {
                model.IsOwnedSession = false;
                return Task.FromResult(true);
            },
            (_, _, _) => throw new InvalidOperationException("A session that isn't the owner must not get the command."),
            _ => throw new InvalidOperationException("Nothing may be read."),
            capable, default));

        Assert.False(created);
        Assert.Equal("Volume not created", model.Outcome.Title);
        Assert.Equal(
            "Creating a volume needs a running session that PodWin created. Create or connect it in session controls. Nothing was changed.",
            model.Outcome.Message);
    }

    [Fact]
    public async Task ACreatedVolumeIsReviewedCreatedOnceAndTheListIsReadOnceThenSelected()
    {
        var model = ReadyModel("alpha");
        var events = new List<string>();
        VolumeCreatePlan? planned = null;
        VolumeCreateConsent? consented = null;
        ConsentContent? reviewed = null;
        model.CreatedRowSelected += (_, row) => events.Add("selected:" + row.Name);

        var created = await RunOperationAsync(model, () => model.CreateAsync(
            new("beta", VolumeType.Vhd, 5),
            (content, _) =>
            {
                events.Add("review");
                reviewed = content;
                return Task.FromResult(true);
            },
            (plan, consent, _) =>
            {
                events.Add("create");
                planned = plan;
                consented = consent;
                return Task.FromResult(new ResourceCreateExecutionResult(ResourceCreateStatus.Succeeded, false, "beta"));
            },
            _ =>
            {
                events.Add("read");
                return Task.FromResult(Inventory("alpha", "beta"));
            },
            capable, default));

        Assert.True(created);
        Assert.Equal(["review", "create", "read", "selected:beta"], events);
        Assert.Equal(session, planned!.Session);
        Assert.Equal(new("beta", VolumeType.Vhd, 5), consented!.Request);
        Assert.Equal(session, consented.Session);
        Assert.Equal("Create volume beta?", reviewed!.Title);
        Assert.Equal(new(OutcomeSeverity.Success, "Volume beta created", "Inventory refreshed.", false),
            model.Outcome.Current);
        Assert.Equal("beta", model.SelectedVolume?.Name);
        Assert.Equal(2, model.Items.Count);
    }

    [Fact]
    public async Task ACreatedVolumeThatAFilterHidesClearsTheFilterAndIsSelected()
    {
        var model = ReadyModel("alpha");
        model.SearchText = "alpha";
        Assert.Single(model.Items);

        var created = await RunOperationAsync(model, () => model.CreateAsync(
            new("beta"),
            (_, _) => Task.FromResult(true),
            (_, _, _) => Task.FromResult(new ResourceCreateExecutionResult(ResourceCreateStatus.Succeeded, false, "beta")),
            _ => Task.FromResult(Inventory("alpha", "beta")),
            capable, default));

        Assert.True(created);
        Assert.Equal("", model.SearchText);
        Assert.Equal(2, model.Items.Count);
        Assert.Equal("beta", model.SelectedVolume?.Name);
    }

    [Fact]
    public async Task CancelInTheReviewChangesNothingReadsNothingAndLeavesNoResult()
    {
        var model = ReadyModel("alpha");
        var reads = 0;

        var created = await RunOperationAsync(model, () => model.CreateAsync(
            new("beta"),
            (_, _) => Task.FromResult(false),
            (_, _, _) => throw new InvalidOperationException("Nothing may run after Cancel."),
            _ =>
            {
                reads++;
                return Task.FromResult(Inventory("alpha"));
            },
            capable, default));

        Assert.False(created);
        Assert.Equal(0, reads);
        Assert.False(model.Outcome.IsOpen);
        Assert.Null(model.SelectedVolume);
    }

    [Theory]
    [InlineData("alpha", "A volume named alpha already exists. PodWin changed nothing.")]
    [InlineData("ALPHA", "A volume with this name in other capitalization already exists. PodWin changed nothing.")]
    [InlineData("-bad", "Nothing was changed.")]
    public async Task ARequestThatTheListRefusesIsRefusedBeforeAnyReviewOrCommand(string name, string detail)
    {
        var model = ReadyModel("alpha");

        var created = await RunOperationAsync(model, () => model.CreateAsync(
            new(name),
            (_, _) => throw new InvalidOperationException("The review must not open."),
            (_, _, _) => throw new InvalidOperationException("Nothing may run."),
            _ => throw new InvalidOperationException("Nothing may be read."),
            capable, default));

        Assert.False(created);
        Assert.Equal(new(OutcomeSeverity.Informational, "Volume not created", detail, false), model.Outcome.Current);
    }

    [Fact]
    public async Task AnOlderClientIsRefusedBeforeAnyReviewOrCommand()
    {
        var model = ReadyModel("alpha");

        var created = await RunOperationAsync(model, () => model.CreateAsync(
            new("beta"),
            (_, _) => throw new InvalidOperationException("The review must not open."),
            (_, _, _) => throw new InvalidOperationException("Nothing may run."),
            _ => throw new InvalidOperationException("Nothing may be read."),
            older, default));

        Assert.False(created);
        Assert.Equal(new(OutcomeSeverity.Informational, "Volume not created",
            "Creating volumes needs WSLc 3.1.0 or later.", false), model.Outcome.Current);
    }

    [Fact]
    public async Task AStaleListIsRefusedBeforeAnyReviewOrCommand()
    {
        var model = ReadyModel("alpha");
        await Assert.ThrowsAsync<IOException>(() => RunOperationAsync(model, () => model.ReadMutationInventoryAsync(
            _ => Task.FromException<VolumeInventory>(new IOException()), capable, default)));

        var created = await RunOperationAsync(model, () => model.CreateAsync(
            new("beta"),
            (_, _) => throw new InvalidOperationException("The review must not open."),
            (_, _, _) => throw new InvalidOperationException("Nothing may run."),
            _ => throw new InvalidOperationException("Nothing may be read."),
            capable, default));

        Assert.False(created);
        Assert.Equal("Volume not created", model.Outcome.Title);
        Assert.Equal("The volume list isn't current. Nothing was changed.", model.Outcome.Message);
    }

    [Fact]
    public async Task ASessionSwitchedAfterTheReviewStopsTheCommand()
    {
        var model = ReadyModel("alpha");

        var created = await RunOperationAsync(model, () => model.CreateAsync(
            new("beta"),
            (_, _) =>
            {
                model.SetSessionConnected(true, new RuntimeSession(70, "Other"));
                return Task.FromResult(true);
            },
            (_, _, _) => throw new InvalidOperationException("The other session must not get the command."),
            _ => throw new InvalidOperationException("Nothing may be read."),
            capable, default));

        Assert.False(created);
        Assert.Equal("Volume not created", model.Outcome.Title);
        Assert.Equal("The volume list isn't current. Nothing was changed.", model.Outcome.Message);
    }

    [Fact]
    public async Task WslcSayingItExistsIsReportedAsNothingChangedAndNotAsSuccess()
    {
        var model = ReadyModel("alpha");
        var reads = 0;

        var created = await RunOperationAsync(model, () => model.CreateAsync(
            new("beta"),
            (_, _) => Task.FromResult(true),
            (_, _, _) => Task.FromResult(new ResourceCreateExecutionResult(ResourceCreateStatus.AlreadyExists, false, "")),
            _ =>
            {
                reads++;
                return Task.FromResult(Inventory("alpha", "beta"));
            },
            capable, default));

        Assert.False(created);
        Assert.Equal(1, reads);
        Assert.Equal(new(OutcomeSeverity.Error, "Volume not created",
            "A volume named beta already exists. PodWin changed nothing.", false), model.Outcome.Current);
        Assert.Null(model.SelectedVolume);
    }

    [Fact]
    public async Task AFailedCreateIsNeverReportedAsSuccess()
    {
        var model = ReadyModel("alpha");

        var created = await RunOperationAsync(model, () => model.CreateAsync(
            new("beta"),
            (_, _) => Task.FromResult(true),
            (_, _, _) => Task.FromResult(new ResourceCreateExecutionResult(ResourceCreateStatus.Failed, false, "")),
            _ => Task.FromResult(Inventory("alpha")),
            capable, default));

        Assert.False(created);
        Assert.Equal(new(OutcomeSeverity.Error, "Volume not created",
            "WSLc reported a failure for beta. Its state may have changed. Inventory refreshed.", false),
            model.Outcome.Current);
        Assert.Null(model.SelectedVolume);
    }

    [Fact]
    public async Task ACreateThatEndedBeforeItsCommandSaysNothingRanAndNeverBlamesWslc()
    {
        var model = ReadyModel("alpha");

        var created = await RunOperationAsync(model, () => model.CreateAsync(
            new("beta"),
            (_, _) => Task.FromResult(true),
            (_, _, _) => Task.FromResult(new ResourceCreateExecutionResult(ResourceCreateStatus.NotAttempted, false, "")),
            _ => Task.FromResult(Inventory("alpha")),
            capable, default));

        Assert.False(created);
        Assert.Equal("Volume not created", model.Outcome.Title);
        Assert.Equal("Nothing was changed.", model.Outcome.Message);
        Assert.DoesNotContain("WSLc reported", model.Outcome.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(CommandNotStartedReason.Connection,
        "PodWin ran no command, because the connection to the session changed. Nothing was changed.")]
    [InlineData(CommandNotStartedReason.Session,
        "PodWin ran no command, because the session changed or is gone. Nothing was changed. Choose Discover and connect to the exact session again.")]
    [InlineData(CommandNotStartedReason.Requirements,
        "PodWin ran no command, because this PC or WSLc no longer meets a requirement. Nothing was changed.")]
    [InlineData(CommandNotStartedReason.Unchecked,
        "PodWin ran no command, because it couldn't check the session first. Nothing was changed.")]
    public async Task ACheckThatStopsTheCreateBeforeItsCommandSaysThatNothingRanAndWhyAndReadsNothing(
        CommandNotStartedReason reason, string message)
    {
        var model = ReadyModel("alpha");

        var created = await RunOperationAsync(model, () => model.CreateAsync(
            new("beta"),
            (_, _) => Task.FromResult(true),
            (_, _, _) => throw new CommandNotStartedException(reason, new IOException()),
            _ => throw new InvalidOperationException("Nothing ran, so there is nothing to read again."),
            capable, default));

        Assert.False(created);
        Assert.Equal(new(OutcomeSeverity.Informational, "Volume not created", message, false), model.Outcome.Current);
        Assert.DoesNotContain(model.Items, row => row.Name == "beta");
    }

    [Fact]
    public async Task AnExecutorThatThrowsLeavesTheResultUnknownAfterTheListIsRead()
    {
        var model = ReadyModel("alpha");
        var reads = 0;

        var created = await RunOperationAsync(model, () => model.CreateAsync(
            new("beta"),
            (_, _) => Task.FromResult(true),
            (_, _, _) => throw new InvalidOperationException("Executor failed."),
            _ =>
            {
                reads++;
                return Task.FromResult(Inventory("alpha"));
            },
            capable, default));

        Assert.False(created);
        Assert.Equal(1, reads);
        Assert.Equal("Result unknown", model.Outcome.Title);
        Assert.DoesNotContain("Executor failed", model.Outcome.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACreateThatSucceededButWhoseListReadFailedNamesBothResultsAndSelectsNothing()
    {
        var model = ReadyModel("alpha");

        var created = await RunOperationAsync(model, () => model.CreateAsync(
            new("beta"),
            (_, _) => Task.FromResult(true),
            (_, _, _) => Task.FromResult(new ResourceCreateExecutionResult(ResourceCreateStatus.Succeeded, false, "beta")),
            _ => throw new IOException("Inventory refresh failed."),
            capable, default));

        Assert.False(created);
        Assert.Equal(new(OutcomeSeverity.Warning, "Volume beta created. Inventory refresh failed.",
            "Refresh inventory to see the current list.", true), model.Outcome.Current);
        Assert.Null(model.SelectedVolume);
        Assert.False(model.CanCreate);
    }

    [Fact]
    public async Task ACanceledRunIsNotReportedAsAResult()
    {
        var model = ReadyModel("alpha");
        using var source = new CancellationTokenSource();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => RunOperationAsync(model, () => model.CreateAsync(
            new("beta"),
            (_, _) => Task.FromResult(true),
            (_, _, token) =>
            {
                source.Cancel();
                token.ThrowIfCancellationRequested();
                return Task.FromResult(new ResourceCreateExecutionResult(ResourceCreateStatus.Succeeded, false, "beta"));
            },
            _ => Task.FromResult(Inventory("alpha", "beta")),
            capable, source.Token)));

        Assert.False(model.Outcome.IsOpen);
    }

    [Fact]
    public async Task StartingAnotherCreateClosesThePreviousResult()
    {
        var model = ReadyModel("alpha");
        await RunOperationAsync(model, () => model.CreateAsync(
            new("beta"),
            (_, _) => Task.FromResult(true),
            (_, _, _) => Task.FromResult(new ResourceCreateExecutionResult(ResourceCreateStatus.Succeeded, false, "beta")),
            _ => Task.FromResult(Inventory("alpha", "beta")),
            capable, default));
        Assert.True(model.Outcome.IsOpen);

        await RunOperationAsync(model, () => model.CreateAsync(
            new("gamma"),
            (_, _) => Task.FromResult(false),
            (_, _, _) => throw new InvalidOperationException("Nothing may run."),
            _ => throw new InvalidOperationException("Nothing may be read."),
            capable, default));

        Assert.False(model.Outcome.IsOpen);
    }

    [Fact]
    public void ACreateThatIsOffForGoodIsSaidAsTextOnThePageAndAReadOrAPauseIsNot()
    {
        var model = new VolumesViewModel(LocalizationTests.English);
        model.SetSessionConnected(true, session);
        model.IsOwnedSession = true;
        model.CanRefresh = true;
        Assert.Equal("", model.CreateNotice);
        Assert.False(model.IsCreateNoticeVisible);

        model.Apply(Inventory("alpha"), capable);
        Assert.Equal("", model.CreateNotice);
        model.CanRefresh = false;
        Assert.Equal("", model.CreateNotice);
        model.CanRefresh = true;

        var changed = new List<string?>();
        ((INotifyPropertyChanged)model).PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        model.Apply(Inventory("alpha"), older);
        Assert.Equal("Creating volumes needs WSLc 3.1.0 or later.", model.CreateNotice);
        Assert.True(model.IsCreateNoticeVisible);
        Assert.Contains(nameof(VolumesViewModel.CreateNotice), changed);
        Assert.Contains(nameof(VolumesViewModel.IsCreateNoticeVisible), changed);
        model.CanRefresh = false;
        Assert.Equal("Creating volumes needs WSLc 3.1.0 or later.", model.CreateNotice);
        model.CanRefresh = true;

        model.Apply(Inventory("alpha"), capable with { Architecture = RuntimeArchitecture.Unknown });
        Assert.Equal("Create is unavailable for the current device or WSLc capability.", model.CreateNotice);
    }

    [Fact]
    public async Task AVolumeThatWslcCreatedButTheListDoesNotShowYetIsNeverCalledPlainlyCreated()
    {
        var model = ReadyModel("alpha");

        var created = await RunOperationAsync(model, () => model.CreateAsync(
            new("beta"),
            (_, _) => Task.FromResult(true),
            (_, _, _) => Task.FromResult(new ResourceCreateExecutionResult(ResourceCreateStatus.Succeeded, false, "beta")),
            _ => Task.FromResult(Inventory("alpha")),
            capable, default));

        Assert.False(created);
        Assert.Null(model.SelectedVolume);
        Assert.Equal(new(OutcomeSeverity.Warning, "Volume beta created. The list doesn't show it yet.",
            "Refresh inventory to see the current list.", true), model.Outcome.Current);

        // The list catches up on the next read, and the result says so.
        await RunOperationAsync(model, () => model.ReadMutationInventoryAsync(
            _ => Task.FromResult(InventoryAt(Later, "alpha", "beta")), capable, default));
        Assert.Equal(new(OutcomeSeverity.Success, "Volume beta created", "Inventory refreshed.", false),
            model.Outcome.Current);
    }

    [Fact]
    public async Task AListThatStillLacksTheVolumeKeepsTheWarningAfterTheNextRead()
    {
        var model = ReadyModel("alpha");
        await RunOperationAsync(model, () => model.CreateAsync(
            new("beta"),
            (_, _) => Task.FromResult(true),
            (_, _, _) => Task.FromResult(new ResourceCreateExecutionResult(ResourceCreateStatus.Succeeded, false, "beta")),
            _ => Task.FromResult(Inventory("alpha")),
            capable, default));

        await RunOperationAsync(model, () => model.ReadMutationInventoryAsync(
            _ => Task.FromResult(InventoryAt(Later, "alpha")), capable, default));

        Assert.Equal(new(OutcomeSeverity.Warning, "Volume beta created. The list doesn't show it yet.",
            "Inventory refreshed.", false), model.Outcome.Current);
    }

    // The page scrolls to a new row only when it is told. A create whose list read worked at once tells it, and so does the
    // read that settles a create whose list read failed.
    [Fact]
    public async Task TheReadThatSettlesACreateWhoseListReadFailedSelectsTheNewRowOnce()
    {
        var model = ReadyModel("alpha");
        var selected = new List<string>();
        model.CreatedRowSelected += (_, row) => selected.Add(row.Name);
        await RunOperationAsync(model, () => model.CreateAsync(
            new("beta"),
            (_, _) => Task.FromResult(true),
            (_, _, _) => Task.FromResult(new ResourceCreateExecutionResult(ResourceCreateStatus.Succeeded, false, "beta")),
            _ => throw new IOException("The list could not be read."),
            capable, default));
        Assert.Empty(selected);
        Assert.Null(model.SelectedVolume);

        await RunOperationAsync(model, () => model.ReadMutationInventoryAsync(
            _ => Task.FromResult(InventoryAt(Later, "alpha", "beta")), capable, default));

        Assert.Equal(["beta"], selected);
        Assert.Equal("beta", model.SelectedVolume?.Name);
        Assert.Contains(model.SelectedVolume!, model.Items, ReferenceEqualityComparer.Instance);
        Assert.Equal(new(OutcomeSeverity.Success, "Volume beta created", "Inventory refreshed.", false),
            model.Outcome.Current);

        // A read after that is no news about the create.
        await RunOperationAsync(model, () => model.ReadMutationInventoryAsync(
            _ => Task.FromResult(InventoryAt(Later, "alpha", "beta")), capable, default));
        Assert.Equal(["beta"], selected);
    }

    // A filter that was already there when the result appeared is cleared, as it is when the list is read at once: the person
    // has not changed anything since, so the new row must not stay hidden.
    [Fact]
    public async Task TheReadThatSettlesACreateClearsAFilterThatWasThereBeforeTheResultAndHidesTheNewRow()
    {
        var model = ReadyModel("alpha");
        model.SearchText = "alpha";
        await RunOperationAsync(model, () => model.CreateAsync(
            new("beta"),
            (_, _) => Task.FromResult(true),
            (_, _, _) => Task.FromResult(new ResourceCreateExecutionResult(ResourceCreateStatus.Succeeded, false, "beta")),
            _ => throw new IOException("The list could not be read."),
            capable, default));

        await RunOperationAsync(model, () => model.ReadMutationInventoryAsync(
            _ => Task.FromResult(InventoryAt(Later, "alpha", "beta")), capable, default));

        Assert.Equal("", model.SearchText);
        Assert.Equal(2, model.Items.Count);
        Assert.Equal("beta", model.SelectedVolume?.Name);
    }

    [Fact]
    public async Task AReadThatDoesNotSettleACreateAsCreatedSelectsNoRow()
    {
        var model = ReadyModel("alpha");
        var selected = 0;
        model.CreatedRowSelected += (_, _) => selected++;

        // The list that lags still lacks the volume when it is read again.
        await RunOperationAsync(model, () => model.CreateAsync(
            new("beta"),
            (_, _) => Task.FromResult(true),
            (_, _, _) => Task.FromResult(new ResourceCreateExecutionResult(ResourceCreateStatus.Succeeded, false, "beta")),
            _ => Task.FromResult(Inventory("alpha")),
            capable, default));
        await RunOperationAsync(model, () => model.ReadMutationInventoryAsync(
            _ => Task.FromResult(InventoryAt(Later, "alpha")), capable, default));
        Assert.Equal(0, selected);

        // A result that WSLc left unknown is never called created, also when the list shows the volume.
        await RunOperationAsync(model, () => model.CreateAsync(
            new("gamma"),
            (_, _) => Task.FromResult(true),
            (_, _, _) => throw new TimeoutException(),
            _ => throw new IOException("The list could not be read."),
            capable, default));
        await RunOperationAsync(model, () => model.ReadMutationInventoryAsync(
            _ => Task.FromResult(InventoryAt(Later, "alpha", "gamma")), capable, default));
        Assert.Equal(0, selected);
        Assert.Null(model.SelectedVolume);
    }

    // After a late list the person may filter, sort or choose another volume before they press Refresh. The read that settles
    // the result then takes nothing back from them: it clears no filter, moves no list and takes no selection. The result
    // still says what the list shows.
    [Theory]
    [InlineData("filter")]
    [InlineData("sort")]
    [InlineData("selection")]
    [InlineData("neither")]
    public async Task APersonWhoFiltersSortsOrSelectsAfterALateListIsNotMovedByTheReadThatSettlesTheResult(string change)
    {
        var model = ReadyModel("alpha", "gamma");
        var selected = new List<string>();
        model.CreatedRowSelected += (_, row) => selected.Add(row.Name);
        await RunOperationAsync(model, () => model.CreateAsync(
            new("beta"),
            (_, _) => Task.FromResult(true),
            (_, _, _) => Task.FromResult(new ResourceCreateExecutionResult(ResourceCreateStatus.Succeeded, false, "beta")),
            _ => Task.FromResult(Inventory("alpha", "gamma")),
            capable, default));
        Assert.Equal("Volume beta created. The list doesn't show it yet.", model.Outcome.Title);
        if (change == "filter")
            model.SearchText = "alpha";
        else if (change == "sort")
            model.SortIndex = 1;
        else if (change == "selection")
        {
            model.SetSelection([Assert.Single(model.Items, row => row.Name == "gamma")]);
            Assert.Equal("gamma", model.SelectedVolume?.Name);
        }

        await RunOperationAsync(model, () => model.ReadMutationInventoryAsync(
            _ => Task.FromResult(InventoryAt(Later, "alpha", "beta", "gamma")), capable, default));

        Assert.Equal(new(OutcomeSeverity.Success, "Volume beta created", "Inventory refreshed.", false), model.Outcome.Current);
        if (change == "neither")
        {
            Assert.Equal(["beta"], selected);
            Assert.Equal("beta", model.SelectedVolume?.Name);
            return;
        }

        // The settling read selects nothing, and takes no selection. Whether the row that the person chose survives the new
        // list is the list's own business, so only the new row is ruled out.
        Assert.Empty(selected);
        Assert.NotEqual("beta", model.SelectedVolume?.Name);
        Assert.Equal(change == "filter" ? "alpha" : "", model.SearchText);
        Assert.Equal(change == "sort" ? 1 : 0, model.SortIndex);
        string[] visible = change switch
        {
            "filter" => ["alpha"],
            "sort" => ["gamma", "beta", "alpha"],
            _ => ["alpha", "beta", "gamma"]
        };
        Assert.Equal(visible, model.Items.Select(row => row.Name));
    }

    [Theory]
    [InlineData(true, "PodWin couldn't confirm whether WSLc created beta. The list shows it. Inventory refreshed.")]
    [InlineData(false, "PodWin couldn't confirm whether WSLc created beta. The list doesn't show it. Inventory refreshed.")]
    public async Task AnUnknownResultSaysWhatTheListShowedAndTheCommandRunsOnlyOnce(bool listed, string message)
    {
        var model = ReadyModel("alpha");
        var commands = 0;

        var created = await RunOperationAsync(model, () => model.CreateAsync(
            new("beta"),
            (_, _) => Task.FromResult(true),
            (_, _, _) =>
            {
                commands++;
                return Task.FromResult(new ResourceCreateExecutionResult(ResourceCreateStatus.Unknown, false, ""));
            },
            _ => Task.FromResult(listed ? Inventory("alpha", "beta") : Inventory("alpha")),
            capable, default));

        Assert.False(created);
        Assert.Equal(1, commands);
        Assert.Equal(new(OutcomeSeverity.Warning, "Result unknown", message, false), model.Outcome.Current);
        Assert.Null(model.SelectedVolume);
    }

    [Fact]
    public async Task AnUnknownResultWhoseListReadFailedSaysWhatTheNextReadFinds()
    {
        var model = ReadyModel("alpha");

        await RunOperationAsync(model, () => model.CreateAsync(
            new("beta"),
            (_, _) => Task.FromResult(true),
            (_, _, _) => throw new TimeoutException(),
            _ => throw new IOException("The list could not be read."),
            capable, default));

        Assert.Equal(new(OutcomeSeverity.Warning, "Result unknown",
            "PodWin couldn't confirm what happened to beta. Check the list before you continue. " +
            "Inventory refresh failed. Refresh inventory to see the current list.", true), model.Outcome.Current);

        await RunOperationAsync(model, () => model.ReadMutationInventoryAsync(
            _ => Task.FromResult(InventoryAt(Later, "alpha", "beta")), capable, default));

        Assert.Equal(new(OutcomeSeverity.Warning, "Result unknown",
            "PodWin couldn't confirm whether WSLc created beta. The list shows it. Inventory refreshed.", false),
            model.Outcome.Current);
    }

    [Fact]
    public async Task ADeleteAfterAnUnsettledCreateKeepsItsOwnResultOnTheNextRead()
    {
        var model = ReadyModel("alpha");
        await RunOperationAsync(model, () => model.CreateAsync(
            new("beta"),
            (_, _) => Task.FromResult(true),
            (_, _, _) => Task.FromResult(new ResourceCreateExecutionResult(ResourceCreateStatus.Succeeded, false, "beta")),
            _ => Task.FromResult(Inventory("alpha")),
            capable, default));

        await RunOperationAsync(model, () => model.DeleteAsync(
            Assert.Single(model.Items),
            (_, _) => Task.FromResult(true),
            (_, _, _) => Task.FromResult(new VolumeMutationExecutionResult(
                [new("alpha", VolumeMutationItemStatus.Succeeded, "removed")], false)),
            _ => throw new IOException("The list could not be read."),
            capable, default));
        Assert.Equal("Volume deleted. Inventory refresh failed.", model.Outcome.Title);

        await RunOperationAsync(model, () => model.ReadMutationInventoryAsync(
            _ => Task.FromResult(InventoryAt(Later, "beta")), capable, default));

        Assert.Equal(new(OutcomeSeverity.Success, "Volume deleted", "Inventory refreshed.", false), model.Outcome.Current);
    }

    private static DateTimeOffset Later => DateTimeOffset.UtcNow.AddMinutes(5);

    private static VolumeCreateViewModel Form(params string[] names) => FormWithFree(null, names);

    private static VolumeCreateViewModel FormWithFree(long? freeBytes, params string[] names) =>
        new(LocalizationTests.English, Inventory(names), capable, freeBytes);

    private static VolumesViewModel ReadyModel(params string[] names)
    {
        var model = new VolumesViewModel(LocalizationTests.English);
        model.SetSessionConnected(true, session);
        model.IsOwnedSession = true;
        model.Apply(Inventory(names), capable);
        model.CanRefresh = true;
        return model;
    }

    private static VolumeInventory Inventory(params string[] names) => InventoryAt(DateTimeOffset.UtcNow, names);

    // A read that happens later has a later capture time. The result banner only trusts a read that is newer than itself.
    private static VolumeInventory InventoryAt(DateTimeOffset capturedAt, params string[] names) =>
        new(session, names.Select(name => new VolumeInventoryItem(new VolumeSummary
        {
            Availability = "N/A", Driver = "guest", Group = "N/A", Labels = "", Links = "N/A", Mountpoint = "/data",
            Name = name, Scope = "local", Size = "1 GB", Status = "N/A"
        }, 0)).ToArray(), capturedAt, null);

    // The app turns CanRefresh off for the length of every read and create, so each flow runs the way the app runs it.
    private static async Task<T> RunOperationAsync<T>(VolumesViewModel model, Func<Task<T>> operation)
    {
        model.CanRefresh = false;
        try
        {
            return await operation();
        }
        finally
        {
            model.CanRefresh = true;
        }
    }
}

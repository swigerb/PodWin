using System.Globalization;
using PodWin.App;
using PodWin.Core.Cleanup;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// Clean up: what is offered, what is removed and what is said about it. Every runtime here is a fake.
public sealed class CleanupTests
{
    private static readonly RuntimeSession session = new(69, "UI smoke");
    private static readonly RuntimeCapabilityContext capabilities = new(
        "3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);
    private static readonly HashSet<string> nobody = [];

    private static string Id(char fill) => new(fill, 64);

    private static string Digest(char fill) => "sha256:" + Id(fill);

    private static ContainerSummary Container(char id, string name, string state = "exited", string image = "used:1") =>
        new(Id(id), name, image, state, "", "");

    private static ImageSummary Image(char id, string repository, string tag = "1", string size = "8 MB") =>
        new(Digest(id), repository, tag, size);

    private static VolumeInventoryItem Volume(string name, int? references = 0, string size = "N/A") => new(new VolumeSummary
    {
        Availability = "N/A", Driver = "guest", Group = "N/A", Labels = "", Links = "N/A", Mountpoint = "", Name = name,
        Scope = "local", Size = size, Status = "N/A"
    }, references);

    private static FakePort Port() => new()
    {
        Containers = [Container('a', "web", "running"), Container('b', "job-1"), Container('c', "job-2", "created")],
        Images = [Image('1', "used"), Image('2', "old"), Image('3', "spare"), Image('4', "<none>", "<none>", "")],
        Volumes = [Volume("data", 1), Volume("scratch"), Volume("uploads", 0, "12 MB")]
    };

    private static CleanupViewModel Model(ICleanupPort port, Func<IReadOnlySet<string>>? managed = null) =>
        new(LocalizationTests.English, port, session, _ => Task.FromResult(managed?.Invoke() ?? nobody), _ => "Plain reason.");

    private static CleanupRow Row(CleanupViewModel model, string name) => model.Sections.SelectMany(section => section.Rows)
        .Single(row => row.Name == name || row.Name.StartsWith(name + " (", StringComparison.Ordinal));

    private static async Task<CleanupViewModel> ReviewAsync(FakePort port, params string[] names)
    {
        var model = Model(port);
        await model.LoadAsync(default);
        foreach (var name in names)
            Row(model, name).IsSelected = true;
        model.Review();
        return model;
    }

    private static string Outcome(CleanupViewModel model, string name) => model.Results
        .Single(row => row.Name == name || row.Name.StartsWith(name + " (", StringComparison.Ordinal)).Outcome.ToString();

    [Fact]
    public async Task OnlyUnusedItemsAreOfferedAndNothingIsSelected()
    {
        var port = Port();
        var model = Model(port);
        Assert.True(model.IsReading);
        Assert.Empty(model.Sections);

        await model.LoadAsync(default);

        Assert.True(model.IsChoose);
        Assert.Equal(
            ["job-1 (bbbbbbbbbbbb)", "job-2 (cccccccccccc)", "Image without a name (444444444444)", "old:1 (222222222222)",
                "spare:1 (333333333333)", "scratch", "uploads"],
            model.Sections.SelectMany(section => section.Rows).Select(row => row.Name));
        Assert.All(model.Sections.SelectMany(section => section.Rows), row => Assert.False(row.IsSelected));
        Assert.Equal((0, "Selected: 0"), (model.SelectedCount, model.Status));
        // A size that WSLc doesn't give is unknown, never zero.
        Assert.Equal("Size: unknown", Row(model, "job-1").SizeText);
        Assert.Equal("Size: unknown", Row(model, "Image without a name").SizeText);
        Assert.Equal("Size: unknown", Row(model, "scratch").SizeText);
        Assert.Equal(("Size: 12 MB", "Size: 8 MB"), (Row(model, "uploads").SizeText, Row(model, "old:1").SizeText));
        Assert.True(model.Sections[2].WarnsAboutData);
        Assert.Equal([true, true, false], model.Sections.Select(section => section.CanSelectAll));
        Assert.Empty(port.Removals);
        model.Review();
        Assert.True(model.IsChoose);
    }

    [Fact]
    public async Task ContainersOfAgentSandboxesAreNeverOfferedOrRemoved()
    {
        var port = Port();
        HashSet<string> managed = [Id('b')];
        var model = Model(port, () => managed);
        await model.LoadAsync(default);
        Assert.Equal(["job-2 (cccccccccccc)"], model.Sections[0].Rows.Select(row => row.Name));

        Row(model, "job-2").IsSelected = true;
        model.Review();
        managed.Add(Id('c'));
        await model.RemoveAsync(default);
        Assert.Equal("InUse", Outcome(model, "job-2"));
        Assert.Empty(port.Removals);
    }

    // Without an answer about the sandboxes, no container is offered as unused, and none is removed.
    [Fact]
    public async Task ContainersStayWhenNobodyCanSayWhichOnesAreOfSandboxes()
    {
        var port = Port();
        var fails = true;
        Func<IReadOnlySet<string>> managed = () => fails ? throw new IOException("Synthetic failure.") : nobody;
        var model = Model(port, managed);
        await model.LoadAsync(default);
        Assert.True(model.Sections[0].HasError && !model.Sections[0].IsEmpty && !model.Sections[0].HasRows);
        Assert.True(model.Sections[1].HasRows && model.Sections[2].HasRows);

        fails = false;
        model = Model(port, managed);
        await model.LoadAsync(default);
        Row(model, "job-1").IsSelected = true;
        model.Review();
        fails = true;
        await model.RemoveAsync(default);
        Assert.Equal("NotChecked", Outcome(model, "job-1"));
        Assert.Empty(port.Removals);

        Assert.Contains("pages.AgentSandboxes.ReadContainerIdsAsync,",
            SourceTree.ReadCode(Path.Combine("src", "PodWin.App", "MainWindow.xaml.cs")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnImageWithTwoNamesNeedsForceSoItCantBeSelected()
    {
        var port = Port();
        port.Images.Add(Image('3', "again"));
        var model = Model(port);
        await model.LoadAsync(default);
        var row = Row(model, "again:1, spare:1");
        row.IsSelected = true;
        Assert.False(row.IsSelected || row.CanSelect);
        Assert.Equal("This image has more than one name. Remove it on the Images page.", row.Reason);
        model.SelectAll(model.Sections[1]);
        Assert.Equal(2, model.SelectedCount);
        await Assert.ThrowsAsync<ArgumentException>(() => new CleanupService(port).RemoveAsync([row.Item], (_, _) => Task.FromResult(false), null, default, default));
    }

    [Fact]
    public async Task OneListThatFailsShowsAnErrorAndNeverACleanState()
    {
        var port = Port();
        port.FailInventory = _ => true;
        var model = Model(port);
        await model.LoadAsync(default);
        Assert.All(model.Sections.Take(2), section =>
        {
            Assert.True(section.HasError);
            Assert.False(section.IsEmpty || section.HasRows);
            Assert.EndsWith("Plain reason.", section.ErrorText, StringComparison.Ordinal);
        });
        Assert.Equal(2, model.Sections[2].Rows.Count);

        port = Port();
        port.FailVolumes = _ => true;
        model = Model(port);
        await model.LoadAsync(default);
        Assert.True(model.Sections[2].HasError && !model.Sections[2].IsEmpty);
        Assert.True(model.Sections[0].HasRows && model.Sections[1].HasRows);
    }

    [Fact]
    public async Task UnknownUseIsAnErrorAndAnEmptyListSaysSo()
    {
        var port = Port();
        port.Containers.Add(Container('d', "stray", "running", "nobody-knows:1"));
        port.Volumes.Add(Volume("mystery", null));
        var model = Model(port);
        await model.LoadAsync(default);
        Assert.False(model.Sections[0].HasError);
        Assert.All(model.Sections.Skip(1), section => Assert.True(section.HasError && !section.IsEmpty && !section.HasRows));

        model = Model(new FakePort());
        await model.LoadAsync(default);
        Assert.All(model.Sections, section => Assert.True(section.IsEmpty && !section.HasError));
        Assert.Equal("", model.Status);
    }

    [Fact]
    public async Task TheReviewNamesEveryExactItemAndBackKeepsTheSelection()
    {
        var port = Port();
        var model = await ReviewAsync(port, "job-1", "old:1", "uploads");
        Assert.True(model.IsReview && model.ReviewHasVolumes);
        Assert.Equal(["job-1 (bbbbbbbbbbbb), Size: unknown", "old:1 (222222222222), Size: 8 MB", "uploads, Size: 12 MB"],
            model.ReviewGroups.SelectMany(group => group.Lines));
        Assert.Equal("Remove 3 items", model.RemoveText);
        Assert.Contains("UI smoke", model.ReviewText, StringComparison.Ordinal);
        Assert.Empty(port.Removals);

        model.Back();
        Assert.True(model.IsChoose);
        Assert.Equal(3, model.SelectedCount);
        Row(model, "uploads").IsSelected = false;
        model.Review();
        Assert.False(model.ReviewHasVolumes);
        await model.RemoveAsync(default);
        Assert.Equal([Id('b'), Digest('2')], port.Removals);
    }

    // Remove is where Review… was, so the second click of a double click would remove what nobody has read yet.
    [Fact]
    public async Task ADoubleClickOnReviewCantRemove()
    {
        var clock = new Clock();
        var model = new CleanupViewModel(LocalizationTests.English, Port(), session, _ => Task.FromResult<IReadOnlySet<string>>(nobody), _ => "Plain reason.",
            new StepGuard(clock, TimeSpan.FromMilliseconds(500)));
        await model.LoadAsync(default);
        clock.Milliseconds += 1000;
        Assert.False(model.CanPrimary);
        Row(model, "uploads").IsSelected = true;
        Assert.True(model.CanPrimary);

        model.Guard.NotePress(1_000_000);
        Assert.True(model.Guard.AcceptsClick());
        model.Review();
        Assert.False(model.CanPrimary);
        clock.Milliseconds += 200;
        model.Guard.NotePress(1_200_000);
        Assert.False(model.Guard.AcceptsClick());
        Assert.False(model.CanPrimary);

        clock.Milliseconds += 400;
        var asked = new List<string?>();
        model.PropertyChanged += (_, args) => asked.Add(args.PropertyName);
        model.PrimaryHoldEnded();
        Assert.Contains(nameof(CleanupViewModel.CanPrimary), asked);
        Assert.True(model.CanPrimary);

        var dialog = SourceTree.ReadCode(Path.Combine("src", "PodWin.App", "CleanupDialog.xaml.cs"));
        Assert.Contains("if (!ViewModel.Guard.AcceptsClick() || !ViewModel.CanPrimary)", dialog, StringComparison.Ordinal);
        Assert.Contains("holdTimer.Restart();", dialog, StringComparison.Ordinal);
        Assert.Contains("DoubleClickGuard.Create());\n            await ContentDialogPresenter.ShowOwnedAsync(\n                xamlRoot, () => new CleanupDialog",
            SourceTree.ReadCode(Path.Combine("src", "PodWin.App", "MainWindow.xaml.cs")).ReplaceLineEndings("\n"), StringComparison.Ordinal);
    }

    private sealed class Clock : TimeProvider
    {
        public long Milliseconds { get; set; }
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => Milliseconds;
    }

    [Fact]
    public async Task OnlyTheReviewedItemsAreRemovedAndOnlyOnce()
    {
        var port = Port();
        var model = await ReviewAsync(port, "scratch", "spare:1", "job-2");
        await model.RemoveAsync(default);
        Assert.Equal([Id('c'), Digest('3'), "scratch"], port.Removals);
        Assert.Equal("Removed: 3. Not removed: 0. Unknown: 0.", model.Status);
        Assert.True(model.MayHaveChanged);
        await model.RemoveAsync(default);
        Assert.Equal(3, port.Removals.Count);
    }

    [Fact]
    public async Task ItemsThatCameIntoUseAreGoneOrChangedAfterTheReviewAreSkipped()
    {
        var port = Port();
        var model = await ReviewAsync(port, "job-1", "job-2", "old:1", "spare:1", "Image without a name", "scratch", "uploads");
        port.Containers = [Container('a', "web", "running"), Container('b', "job-1", "running"), Container('e', "new", "exited", "old:1")];
        port.Images = [Image('1', "used"), Image('2', "old"), Image('3', "renamed")];
        port.Volumes = [Volume("scratch", 1)];

        await model.RemoveAsync(default);

        Assert.Equal("InUse", Outcome(model, "job-1"));
        Assert.Equal("AlreadyGone", Outcome(model, "job-2"));
        Assert.Equal("InUse", Outcome(model, "old:1"));
        Assert.Equal("Changed", Outcome(model, "spare:1"));
        Assert.Equal("AlreadyGone", Outcome(model, "Image without a name"));
        Assert.Equal("InUse", Outcome(model, "scratch"));
        Assert.Equal("AlreadyGone", Outcome(model, "uploads"));
        Assert.Empty(port.Removals);
        Assert.Equal("Removed: 0. Not removed: 7. Unknown: 0.", model.Status);
    }

    [Fact]
    public async Task OneFailureInTheMiddleDoesNotHideOrStopTheOthers()
    {
        var port = Port();
        port.Container = id => id == Id('b') ? ContainerLifecycleItemStatus.Failed : ContainerLifecycleItemStatus.Succeeded;
        port.Image = id => id == Digest('2') ? ImageMutationItemStatus.Unknown : ImageMutationItemStatus.Succeeded;
        var model = await ReviewAsync(port, "job-1", "job-2", "old:1", "spare:1", "uploads");
        // The check right before the fourth item fails. Nothing is sent for it, and nothing is tried again.
        var checks = 0;
        port.FailInventory = _ => ++checks == 4;

        await model.RemoveAsync(default);

        Assert.Equal(["Failed", "Removed", "Unknown", "NotChecked", "Removed"], model.Results.Select(row => row.Outcome.ToString()));
        Assert.Equal([Id('b'), Id('c'), Digest('2'), "uploads"], port.Removals);
        Assert.Equal("Removed: 2. Not removed: 2. Unknown: 1.", model.Status);
        Assert.Equal([true, false, true, true, false], model.Results.Select(row => row.NeedsAttention));
    }

    [Fact]
    public async Task StopEndsAfterTheItemThatRunsAndLeavesTheRest()
    {
        var port = Port();
        var model = await ReviewAsync(port, "job-1", "old:1", "uploads");
        port.Container = _ =>
        {
            model.Stop();
            Assert.Equal("Stopping after this item…", model.Status);
            return ContainerLifecycleItemStatus.Succeeded;
        };
        await model.RemoveAsync(default);
        Assert.Equal(["Removed", "NotAttempted", "NotAttempted"], model.Results.Select(row => row.Outcome.ToString()));
        Assert.Equal([Id('b')], port.Removals);
    }

    // A read that a stop interrupts can end with any error. What was already removed must still be shown.
    [Fact]
    public async Task AStopWhileACheckFailsKeepsTheResults()
    {
        var port = Port();
        var clock = new Clock();
        var model = new CleanupViewModel(LocalizationTests.English, port, session, _ => Task.FromResult<IReadOnlySet<string>>(nobody),
            _ => "Plain reason.", new StepGuard(clock, TimeSpan.FromMilliseconds(500)));
        await model.LoadAsync(default);
        foreach (var name in new[] { "job-1", "old:1", "uploads" })
            Row(model, name).IsSelected = true;
        model.Review();
        var checks = 0;
        port.FailInventory = _ =>
        {
            if (++checks < 2)
                return false;
            model.Stop();
            return true;
        };

        await model.RemoveAsync(default);

        Assert.Equal(["Removed", "NotAttempted", "NotAttempted"], model.Results.Select(row => row.Outcome.ToString()));
        Assert.True(model.IsResults && model.HoldsClose);
        clock.Milliseconds += 500;
        Assert.False(model.HoldsClose);
    }

    [Theory]
    [InlineData(null, "NotChecked")]
    [InlineData(1, "InUse")]
    [InlineData(-1, "AlreadyGone")]
    [InlineData(0, "Failed")]
    public async Task AVolumeThatTheRealServiceSkipsIsNeverCalledARefusalOfWslc(int? references, string outcome)
    {
        var port = Port();
        var runtime = new VolumePort(new(session,
            references < 0 ? [] : [Volume("uploads", references)], DateTimeOffset.UnixEpoch, null));
        port.Volume = (inventory, name, token) => new VolumeMutationService(runtime).ExecuteAsync(
            VolumeMutationPlanner.CreateRemovePlan(inventory, [name], capabilities), new(session, [name]), capabilities, token);
        var model = await ReviewAsync(port, "uploads");

        await model.RemoveAsync(default);

        Assert.Equal(outcome, Outcome(model, "uploads"));
        Assert.Equal(outcome == "Failed" ? 1 : 0, runtime.Removals);
    }

    // The list of the service has changed since the cleanup looked. WSLc refuses whatever is sent.
    private sealed class VolumePort(VolumeInventory fresh) : IVolumeMutationPort
    {
        public int Removals { get; private set; }

        public Task<VolumeInventory> ReadVolumeInventoryAsync(
            RuntimeSession session, RuntimeCapabilityContext context, CancellationToken cancellationToken) => Task.FromResult(fresh);

        public Task<bool> RemoveVolumeAsync(
            RuntimeSession session, string exactVolumeName, RuntimeCapabilityContext context, CancellationToken cancellationToken)
        {
            Removals++;
            return Task.FromResult(false);
        }

        public Task<ResourceCreatePortStatus> CreateVolumeAsync(
            RuntimeSession session, VolumeCreateRequest request, RuntimeCapabilityContext context, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    [Fact]
    public async Task ClosingTheDialogBeforeTheConfirmationRemovesNothing()
    {
        var port = Port();
        using var closed = new CancellationTokenSource();
        await closed.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Model(port).LoadAsync(closed.Token));
        var model = await ReviewAsync(port, "job-1");
        Assert.False(model.MayHaveChanged);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => model.RemoveAsync(closed.Token));
        Assert.Empty(port.Removals);
    }

    // The real services down to the arguments of WSLc, on the same fake as the UI journey.
    [Fact]
    public async Task TheSmokeScenarioSendsTheReviewedIdsWithoutForceOrPrune()
    {
        var fake = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.CleanupArgument]);
        var recorder = new Recorder(fake);
        var connection = new ConnectionService(new WslcClient(recorder), new Accept(), fake);
        Assert.NotNull(await connection.ConnectAsync(session, default));
        var model = Model(new ConnectionCleanupPort(connection, session, capabilities, capabilities));
        await model.LoadAsync(default);
        Assert.All(model.Sections, section => Assert.False(section.HasError, section.ErrorText));
        Assert.Equal(["import-job (bbbbbbbbbbbb)", "nightly-report (cccccccccccc)", "Image without a name (444444444444)",
                "busybox:latest (222222222222)", "cache:local, redis:7-alpine (333333333333)", "old-uploads"],
            model.Sections.SelectMany(section => section.Rows).Select(row => row.Name));
        model.SelectAll(model.Sections[0]);
        model.SelectAll(model.Sections[1]);
        Row(model, "old-uploads").IsSelected = true;
        Assert.Equal(5, model.SelectedCount);
        model.Review();
        var trace = fake.Trace;
        recorder.Calls.Clear();

        await model.RemoveAsync(default);

        Assert.Equal(["Removed", "InUse", "Failed", "Removed", "Removed"], model.Results.Select(row => row.Outcome.ToString()));
        Assert.Equal(
            [
                $"container rm {Id('b')}", $"image remove {Digest('4')} --no-prune", $"image remove {Digest('2')} --no-prune",
                "volume remove old-uploads"
            ],
            recorder.Calls.Where(call => call.Any(part => part is "rm" or "remove" or "prune"))
                .Select(call => string.Join(' ', call.Skip(2))));
        Assert.DoesNotContain(recorder.Calls, call => call.Any(part => part is "--force" or "-f" or "prune" or "--volumes" or "-v"));

        var harness = HarnessSource.ReadOutput();
        foreach (var entry in fake.Trace[trace.Length..].Split(',').Where(entry => entry.Contains("remove:", StringComparison.Ordinal) ||
                     entry.Contains("-rm:", StringComparison.Ordinal)))
            Assert.Contains($"'{entry}'", harness, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(NativeSmokeRuntime.VolumesArgument)]
    [InlineData(NativeSmokeRuntime.ImagePruneArgument)]
    public void TheSmokeScenarioRunsAlone(string other) => Assert.Throws<ArgumentException>(() =>
        NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.CleanupArgument, other]));

    private sealed class Accept : IConnectionDialogs
    {
        public Task<bool> ConfirmConnectionAsync(RuntimeSession session, CancellationToken cancellationToken) => Task.FromResult(true);
    }

    private sealed class Recorder(ICommandRunner inner) : ICommandRunner
    {
        public List<string[]> Calls { get; } = [];

        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            Calls.Add([.. arguments]);
            return inner.RunAsync(arguments, cancellationToken);
        }
    }

    private sealed class FakePort : ICleanupPort
    {
        public List<ContainerSummary> Containers { get; set; } = [];
        public List<ImageSummary> Images { get; set; } = [];
        public List<VolumeInventoryItem> Volumes { get; set; } = [];
        public List<string> Removals { get; } = [];
        public Func<CancellationToken, bool> FailInventory { get; set; } = _ => false;
        public Func<CancellationToken, bool> FailVolumes { get; set; } = _ => false;
        public Func<string, ContainerLifecycleItemStatus> Container { get; set; } = _ => ContainerLifecycleItemStatus.Succeeded;
        public Func<string, ImageMutationItemStatus> Image { get; set; } = _ => ImageMutationItemStatus.Succeeded;

        public Func<VolumeInventory, string, CancellationToken, Task<VolumeMutationExecutionResult>>? Volume { get; set; }

        public Task<Inventory> ReadInventoryAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return FailInventory(cancellationToken)
                ? throw new WslcCommandException(5, "Synthetic failure.")
                : Task.FromResult(new Inventory([.. Containers], [.. Images], DateTimeOffset.UnixEpoch));
        }

        public Task<VolumeInventory> ReadVolumesAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return FailVolumes(cancellationToken)
                ? throw new WslcCommandException(5, "Synthetic failure.")
                : Task.FromResult(new VolumeInventory(session, [.. Volumes], DateTimeOffset.UnixEpoch, null));
        }

        public Task<ContainerLifecycleItemStatus> RemoveContainerAsync(string exactId, CancellationToken cancellationToken)
        {
            Removals.Add(exactId);
            return Task.FromResult(Container(exactId));
        }

        public Task<ImageMutationExecutionResult> RemoveImageAsync(ImageMutationPlan plan, CancellationToken cancellationToken)
        {
            Assert.False(plan.Force);
            var target = Assert.Single(plan.Targets);
            Removals.Add(target.ImageId);
            return Task.FromResult(new ImageMutationExecutionResult([new(target.ImageId, Image(target.ImageId))], false));
        }

        public Task<VolumeMutationExecutionResult> RemoveVolumeAsync(
            VolumeInventory inventory, string exactName, CancellationToken cancellationToken)
        {
            if (Volume is { } remove)
                return remove(inventory, exactName, cancellationToken);
            Removals.Add(exactName);
            return Task.FromResult(new VolumeMutationExecutionResult([new(exactName, VolumeMutationItemStatus.Succeeded, "")], false));
        }
    }
}

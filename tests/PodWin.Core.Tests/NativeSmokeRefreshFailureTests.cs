using PodWin.App;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

/// <summary>
/// The UI harness compares these traces with what the running app did. The same services drive the same fake here, so a
/// wrong expectation or a fake that never fails is found without a window.
/// </summary>
public sealed class NativeSmokeRefreshFailureTests
{
    private static readonly RuntimeSession external = new(69, "UI smoke");
    private static readonly RuntimeSession owned = new(70, "PodWin");
    private static readonly RuntimeCapabilityContext capabilities =
        new("3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);
    private static readonly string harness = HarnessSource.ReadSource().ReplaceLineEndings("\n")
        .Replace("$volumeRead", "volumes,containers,inspect", StringComparison.Ordinal);

    private sealed class Accept : IConnectionDialogs, INetworkReadConsent
    {
        public Task<bool> ConfirmConnectionAsync(RuntimeSession session, CancellationToken cancellationToken) => Task.FromResult(true);
        public Task<bool> ConfirmAsync(RuntimeSession target, CancellationToken cancellationToken) => Task.FromResult(true);
    }

    private sealed class Reader : INetworkReader
    {
        public RuntimeSession? Target => owned;
        public Task<IReadOnlyList<NetworkInspect>> ReadAsync(
            RuntimeSession confirmedTarget, RuntimeCapabilityContext context, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private static async Task<(NativeSmokeRuntime Fake, ConnectionService Connection, Inventory Inventory)> ConnectAsync(
        NativeSmokeRuntime fake, RuntimeSession session)
    {
        var connection = new ConnectionService(new WslcClient(fake), new Accept(), fake);
        return (fake, connection, (await connection.ConnectAsync(session, default))!);
    }

    private static Task<(NativeSmokeRuntime Fake, ConnectionService Connection, Inventory Inventory)> ConnectAsync(string argument) =>
        ConnectAsync(NativeSmokeRuntime.FromArguments([argument]), external);

    private static (NativeSmokeRuntime Fake, ISessionStorageLease Lease, ISessionOwner Owner) StartOwned()
    {
        var fake = NativeSmokeRuntime.FromArguments([NativeSmokeRuntime.OwnedSessionArgument]);
        var lease = fake.CreateNew(NativeSmokeRuntime.OwnedRequest);
        var owner = fake.Create(NativeSmokeRuntime.OwnedRequest, NativeSmokeRuntime.OwnedStoragePath);
        owner.Start();
        return (fake, lease, owner);
    }

    private static string Delta(NativeSmokeRuntime fake, ref string before)
    {
        var delta = fake.Trace[before.Length..];
        before = fake.Trace;
        return delta.TrimStart(',');
    }

    private static void AssertWarning(OutcomeBannerViewModel outcome, string succeeded)
    {
        Assert.Equal(OutcomeSeverity.Warning, outcome.Severity);
        Assert.Equal(succeeded + ". Inventory refresh failed.", outcome.Title);
        Assert.True(outcome.OffersRefresh && outcome.CanReadSession);
    }

    private static void AssertConfirmed(OutcomeBannerViewModel outcome, string succeeded)
    {
        Assert.Equal((OutcomeSeverity.Success, succeeded), (outcome.Severity, outcome.Title));
        Assert.EndsWith("Inventory refreshed.", outcome.Message, StringComparison.Ordinal);
        Assert.False(outcome.OffersRefresh);
    }

    [Fact]
    public async Task ContainerDelete()
    {
        var (fake, connection, inventory) = await ConnectAsync(NativeSmokeRuntime.ContainerActionsArgument);
        var model = new ContainersViewModel(LocalizationTests.English) { CanRefresh = true };
        model.SetMutationContext(external, external, capabilities);
        model.Apply(inventory.Containers, inventory.CapturedAt);
        var trace = fake.Trace;

        await model.MutateAsync(
            Assert.Single(model.Items, row => row.Id == NativeSmokeRuntime.ContainerActionsId),
            ContainerMutationAction.Delete,
            (_, _) => Task.FromResult<ContainerMutationOptions?>(new(false, false)),
            (session, action, id, options, context, token) =>
                connection.MutateContainerAsync(session, action, id, options, context, token),
            token => connection.RefreshAsync(external, token), default);
        AssertWarning(model.Outcome, "Container deleted");
        Assert.Contains($"\"$trace,{Delta(fake, ref trace)}\"", harness, StringComparison.Ordinal);

        await model.ReadInventoryAsync(token => connection.RefreshAsync(external, token), default);
        AssertConfirmed(model.Outcome, "Container deleted");
        Assert.Contains($"$deletedTrace = \"$failedRefreshTrace,{Delta(fake, ref trace)}\"", harness, StringComparison.Ordinal);
        // Only the deleted container leaves. The others stay, as they do in a real list.
        Assert.DoesNotContain(model.Items, row => row.Id == NativeSmokeRuntime.ContainerActionsId);
        Assert.Equal(NativeSmokeRuntime.HealthContainers.Select(row => row.Name).Order(),
            model.Items.Select(row => row.Name).Order());
        Assert.Equal(1, fake.ContainerMutations);
    }

    [Fact]
    public async Task UnusedImageRemoval()
    {
        var (fake, connection, inventory) = await ConnectAsync(NativeSmokeRuntime.ImagePruneArgument);
        var containers = new ContainersViewModel(LocalizationTests.English) { CanRefresh = true };
        var model = new ImagesViewModel(LocalizationTests.English, containers) { CanRefresh = true };
        void Apply(Inventory snapshot)
        {
            containers.Apply(snapshot.Containers, snapshot.CapturedAt);
            model.SetMutationContext(snapshot, external, capabilities);
            model.Apply(snapshot.Images, snapshot.Containers, snapshot.CapturedAt);
        }
        async Task<Inventory> ReadAsync(CancellationToken token)
        {
            var fresh = await containers.ReadInventoryAsync(read => connection.RefreshAsync(external, read), token);
            Apply(fresh);
            return fresh;
        }
        Apply(inventory);
        var trace = fake.Trace;

        await model.MutateAsync(null, external, capabilities,
            (_, _) => Task.FromResult(new ImageMutationConsent(true)),
            (plan, token) => connection.RemoveImagesAsync(external, plan, capabilities, token), ReadAsync, default);
        AssertWarning(model.Outcome, "Image removed");
        Assert.Contains($"$failedRefreshTrace = \"$connectedTrace,{Delta(fake, ref trace)}\"", harness, StringComparison.Ordinal);

        await ReadAsync(default);
        AssertConfirmed(model.Outcome, "Image removed");
        Assert.Contains($"$prunedTrace = \"$failedRefreshTrace,{Delta(fake, ref trace)}\"", harness, StringComparison.Ordinal);
        Assert.Empty(model.Items);
        Assert.Equal(1, fake.ImageMutations);
    }

    [Fact]
    public async Task VolumeDelete()
    {
        var (fake, connection, _) = await ConnectAsync(NativeSmokeRuntime.VolumesArgument);
        var model = new VolumesViewModel(LocalizationTests.English);
        model.SetSessionConnected(true, external);
        Task<VolumeInventory> ReadAsync(CancellationToken token) =>
            connection.ReadVolumeInventoryAsync(external, capabilities, token);
        var trace = fake.Trace;
        await WhileBusy(model, () => model.ReadMutationInventoryAsync(ReadAsync, capabilities, default));
        Assert.Contains($"$rereadTrace = \"$reconnectedTrace,{Delta(fake, ref trace)}\"", harness, StringComparison.Ordinal);

        await WhileBusy(model, () => model.DeleteAsync(
            Assert.Single(model.Items, item => item.Name == NativeSmokeRuntime.SmokeVolumeName),
            (_, _) => Task.FromResult(true),
            (plan, consent, token) => connection.RemoveVolumeAsync(plan, consent, capabilities, token),
            ReadAsync, capabilities, default));
        AssertWarning(model.Outcome, "Volume deleted");
        Assert.Contains($"$failedRefreshTrace = \"$rereadTrace,{Delta(fake, ref trace)}\"", harness, StringComparison.Ordinal);

        await WhileBusy(model, () => model.ReadMutationInventoryAsync(ReadAsync, capabilities, default));
        AssertConfirmed(model.Outcome, "Volume deleted");
        Assert.Contains($"$deletedTrace = \"$failedRefreshTrace,{Delta(fake, ref trace)}\"", harness, StringComparison.Ordinal);
        Assert.DoesNotContain(model.Items, item => item.Name == NativeSmokeRuntime.SmokeVolumeName);
        Assert.Equal(1, fake.VolumeMutations);
    }

    // The app turns CanRefresh off for the length of every read and operation, so a deletion starts and ends with it off.
    private static async Task WhileBusy(VolumesViewModel model, Func<Task> operation)
    {
        model.CanRefresh = false;
        try
        {
            await operation();
        }
        finally
        {
            model.CanRefresh = true;
        }
    }

    [Fact]
    public async Task NetworkDelete()
    {
        var (started, lease, owner) = StartOwned();
        using var disposeLease = lease;
        using var disposeOwner = owner;
        var (fake, connection, _) = await ConnectAsync(started, owned);
        var model = new NetworksViewModel(LocalizationTests.English, new Reader(), () => true);
        model.SetSessionConnected(owned);
        model.UpdateAvailability();
        Task ReadAsync() => model.RefreshAsync(capabilities, new Accept(), connection.ReadNetworkInventoryAsync, default);
        await ReadAsync();
        var trace = fake.Trace;

        await model.DeleteAsync(
            Assert.Single(model.Items, item => item.Id == NativeSmokeRuntime.OwnedDeletableNetworkId),
            (_, _) => Task.FromResult(true),
            (plan, consent, token) => connection.RemoveNetworkAsync(plan, consent, capabilities, token),
            token => connection.ReadNetworkInventoryAsync(owned, capabilities, token), capabilities, default);
        AssertWarning(model.Outcome, "Network deleted");
        Assert.Contains($"$networkDeleteTrace = '{Delta(fake, ref trace)}'", harness, StringComparison.Ordinal);

        await ReadAsync();
        AssertConfirmed(model.Outcome, "Network deleted");
        Assert.Contains($"$networkRereadTrace = '{Delta(fake, ref trace)}'", harness, StringComparison.Ordinal);
        Assert.Equal(NativeSmokeRuntime.OwnedNetworkId, Assert.Single(model.Items).Id);
        Assert.Equal(1, fake.NetworkMutations);
    }

    [Fact]
    public async Task ImagePull()
    {
        var (started, lease, owner) = StartOwned();
        using var disposeLease = lease;
        using var disposeOwner = owner;
        var (fake, connection, _) = await ConnectAsync(started, owned);
        var trace = fake.Trace;
        var progress = new Progress<ImagePullProgress>();

        await ((IImagePullOwner)owner).PullImageAsync(new(NativeSmokeRuntime.RefreshFailedPullReference), progress, default);
        await Assert.ThrowsAsync<WslcCommandException>(() => connection.RefreshAsync(owned, default));
        Assert.Contains($"$failedRefreshTrace = \"$refreshTrace,{Delta(fake, ref trace)}\"", harness, StringComparison.Ordinal);

        await connection.RefreshAsync(owned, default);
        Assert.Contains($"$refreshTrace = \"$failedRefreshTrace,{Delta(fake, ref trace)}\"", harness, StringComparison.Ordinal);
    }

    // Every flow's journey must check the warning and its recovery. Load and Run count their calls instead of comparing a trace.
    [Theory]
    [InlineData("Assert-ImageLoadJourney", "Invoke-Button 'ImagesOutcomeRefresh'", "'image-load-refresh-failed'")]
    [InlineData("Assert-ImagePullJourney", "Assert-FailedRefreshRecovery 'ImagesOutcome'", "'image-pull-refresh-failed'")]
    [InlineData("Assert-ContainerRunRefreshRecovery", "Invoke-Button 'ContainerRunOutcomeRefresh'", "'container-run-refresh-failed'")]
    [InlineData("Assert-ContainerActions", "Assert-FailedRefreshRecovery 'ContainersOutcome'", "'container-delete-refresh-failed-dark'")]
    [InlineData("Assert-ImagePruneJourney", "Assert-FailedRefreshRecovery 'ImagesOutcome'", "'image-prune-refresh-failed'")]
    [InlineData("Assert-VolumesJourney", "Assert-FailedRefreshRecovery 'VolumesOutcome'", "'volume-delete-refresh-failed'")]
    [InlineData("Assert-OwnedSessionJourney", "Assert-FailedRefreshRecovery 'NetworksOutcome'", "'network-delete-refresh-failed'")]
    public void EveryFlowsJourneyChecksTheFailedRefresh(string function, string recovery, string capture)
    {
        var body = System.Text.RegularExpressions.Regex.Match(harness, $@"(?ms)^function {function}\b.*?^}}").Value;
        Assert.Contains(recovery, body, StringComparison.Ordinal);
        Assert.Contains(capture, body, StringComparison.Ordinal);
    }

    // 900 x 640 is the smallest window. The failed refresh must show its text and its button there too, and the window must
    // come back, because the scenario goes on from it.
    [Fact]
    public void TheFailedRefreshIsAlsoCheckedAtTheSmallestWindowAndTheWindowComesBack()
    {
        var recovery = System.Text.RegularExpressions.Regex.Match(harness, @"(?ms)^function Assert-FailedRefreshRecovery\b.*?^}").Value;
        var captured = recovery.IndexOf("Save-DetailsScreenshot $Screenshot", StringComparison.Ordinal);
        var smallest = recovery.IndexOf("Assert-OperationOutcomeAtMinimumSize $Id 'Warning' $warningTitle $warningMessage", captured, StringComparison.Ordinal);
        var refresh = recovery.IndexOf("Invoke-Button \"${Id}Refresh\"", smallest, StringComparison.Ordinal);
        Assert.True(captured > 0 && smallest > captured && refresh > smallest,
            "the smallest-window check must run after the capture and before Refresh inventory");
        Assert.Contains("if ($AtMinimumSize) {", recovery[captured..smallest], StringComparison.Ordinal);

        var small = System.Text.RegularExpressions.Regex.Match(harness, @"(?ms)^function Assert-OperationOutcomeAtMinimumSize\b.*?^}").Value;
        var resize = small.IndexOf("$transform.Resize(1, 1)", StringComparison.Ordinal);
        var settled = small.IndexOf("the window to settle at 900 x 640 for the $Label", resize, StringComparison.Ordinal);
        var inView = small.IndexOf("Wait-InViewport { By-Id $Id } \"the $Label result at 900 x 640\" -PreserveFocus", settled, StringComparison.Ordinal);
        var outcome = small.IndexOf("Assert-OperationOutcome $Id $Severity $Title $Message \"$Label at 900 x 640\" -OffersRefresh", inView, StringComparison.Ordinal);
        var restore = small.IndexOf("$transform.Resize($original.Width, $original.Height)", outcome, StringComparison.Ordinal);
        var returned = small.IndexOf("the window to return from 900 x 640 after the $Label", restore, StringComparison.Ordinal);
        Assert.True(resize >= 0 && settled > resize && inView > settled && outcome > inView && restore > outcome && returned > restore);
        Assert.Contains("finally {", small[outcome..restore], StringComparison.Ordinal);
        Assert.Contains("if ($Maximize) {", small[..resize], StringComparison.Ordinal);
        Assert.DoesNotContain("Set-MinimumWindow", small, StringComparison.Ordinal);
        // The pull's smallest-window check runs in the mode of the framing: the whole result is scrolled to unless the
        // page can't show it whole, and the buttons that made it are only asked to be reachable.
        Assert.Contains("\"$Label with a failed refresh\" -Framing $Framing", recovery[smallest..refresh], StringComparison.Ordinal);
        Assert.Contains("if ((Get-OutcomeFramingNow $Framing) -notin 'First', 'Top') {", small[settled..outcome], StringComparison.Ordinal);
        Assert.Contains("-OffersRefresh -Framing $Framing", small[outcome..restore], StringComparison.Ordinal);
        Assert.Contains(
            "if ($Framing -and @($Framing.ButtonIds).Count -gt 0) { Assert-OutcomeButtonsReachable $Framing \"$Label at 900 x 640\" }",
            small[outcome..restore], StringComparison.Ordinal);

        // Volumes, Containers and Networks have no buttons to keep with their result. At the smallest window, in a language
        // with long words, the result is shown whole or from its top, and the Refresh inventory button is within reach.
        foreach (var journey in new[] { "Assert-VolumesJourney", "Assert-ContainerActions", "Assert-OwnedSessionJourney" })
        {
            var text = System.Text.RegularExpressions.Regex.Match(harness, $@"(?ms)^function {journey}\b.*?^}}").Value;
            Assert.Contains("-Framing (New-OutcomeFramingWithoutButtons)", text, StringComparison.Ordinal);
        }

        // Only the Volumes and the pull journeys ask for it. The Volumes delete result was never checked at this size. The
        // pull has no run at the smallest size of its own (-ImagePull -MinimumSize is not a combination), so the scenario
        // resizes the window with the result open.
        foreach (var journey in new[] { "Assert-VolumesJourney", "Assert-ImagePullJourney", "Assert-ContainerActions", "Assert-ImagePruneJourney", "Assert-OwnedSessionJourney" })
        {
            var text = System.Text.RegularExpressions.Regex.Match(harness, $@"(?ms)^function {journey}\b.*?^}}").Value;
            Assert.Equal(journey is "Assert-VolumesJourney" or "Assert-ImagePullJourney", text.Contains("-AtMinimumSize", StringComparison.Ordinal));
        }
    }
}

using System.Globalization;
using System.Text.Json.Nodes;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

// One voice per moment. Each test drives the real view models through the order of calls that the app makes and lets
// real status lines listen, with a clock that moves when the test says so. The banner is a voice too, so a result
// that is read twice shows up as two entries. Each test is a row of the table in the review report.
public sealed class SpokenMomentsTests
{
    private static readonly TimeSpan second = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan longRead = TimeSpan.FromMilliseconds(600);
    private static readonly RuntimeSession session = new(69, "UI smoke");
    private static readonly RuntimeCapabilityContext capability = new(
        "3.0.4", null, null, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);

    // ---- Volumes ----

    [Fact]
    public async Task VolumesFirstReadIsSpokenOnceByTheCountLine()
    {
        var (model, stage) = Volumes(connected: true, withList: false);

        await Read(model, stage, longRead, VolumeInventory(0));
        stage.Advance(second);

        Assert.Equal(["VolumesInventoryCount"], stage.HeardLines);
        Assert.Equal(model.InventoryCaption, stage.Heard[0].Text);
    }

    [Fact]
    public async Task VolumesRefreshSpeaksTheLoadingLineWhenItLastsAndThenTheNewSnapshot()
    {
        var (model, stage) = Volumes();

        await Read(model, stage, longRead, VolumeInventory(0, volumes: ["data", "cache"]));
        stage.Advance(second);

        Assert.Equal(["VolumesInventoryStatus", "VolumesInventoryCount"], stage.HeardLines);
        Assert.Equal(LocalizationTests.English.GetString("VolumesLoadingRefresh"), stage.Heard[0].Text);
        Assert.Equal(model.InventoryCaption, stage.Heard[1].Text);
    }

    [Fact]
    public async Task VolumesDeleteWithAGoodReadIsSpokenByTheBannerOnly()
    {
        var (model, stage) = Volumes();

        await Delete(model, stage, TimeSpan.Zero, _ => Task.FromResult(VolumeInventory(0, volumes: [])));
        stage.Advance(second);

        Assert.Equal(["Banner"], stage.HeardLines);
        Assert.True(model.Outcome.ReportsRead);
    }

    [Fact]
    public async Task VolumesDeleteWithALongGoodReadSpeaksLoadingAndThenTheBanner()
    {
        var (model, stage) = Volumes();

        await Delete(model, stage, longRead, _ => Task.FromResult(VolumeInventory(0, volumes: [])));
        stage.Advance(second);

        Assert.Equal(["VolumesInventoryStatus", "Banner"], stage.HeardLines);
    }

    // The result banner says that the list could not be read again. The stale line says the same, so it stays silent.
    [Fact]
    public async Task VolumesDeleteWithAFailedReadIsSpokenByTheBannerOnly()
    {
        var (model, stage) = Volumes();

        await Delete(model, stage, TimeSpan.Zero, _ => throw new IOException("Inventory refresh failed."));
        stage.Advance(second);

        Assert.Equal(VolumeInventoryState.Stale, model.InventoryState);
        Assert.True(model.IsInventoryStatusVisible);
        Assert.Equal(["Banner"], stage.HeardLines);
    }

    [Fact]
    public async Task RefreshingFromTheBannerAfterAFailedReadIsSpokenByTheBannerOnly()
    {
        var (model, stage) = Volumes();
        await Delete(model, stage, TimeSpan.Zero, _ => throw new IOException("Inventory refresh failed."));
        stage.Advance(second);

        await Read(model, stage, TimeSpan.Zero, VolumeInventory(0, volumes: [], offset: 2));
        stage.Advance(second);

        Assert.Equal(["Banner", "Banner"], stage.HeardLines);
        Assert.False(model.Outcome.OffersRefresh);
    }

    // The banner confirmed the list. A read that fails later is news again, and only the stale line can say it.
    [Fact]
    public async Task AReadThatFailsAfterTheBannerConfirmedTheListIsSpokenByTheStaleLine()
    {
        var (model, stage) = Volumes();
        await Delete(model, stage, TimeSpan.Zero, _ => throw new IOException("Inventory refresh failed."));
        await Read(model, stage, TimeSpan.Zero, VolumeInventory(0, volumes: [], offset: 2));
        stage.Advance(second);

        await Assert.ThrowsAsync<IOException>(() => Operation(model, () => model.ReadMutationInventoryAsync(
            _ => throw new IOException("Read failed."), capability, default)));
        stage.Advance(second);

        Assert.Equal(["Banner", "Banner", "VolumesInventoryStatus"], stage.HeardLines);
        Assert.Equal(LocalizationTests.English.GetString("VolumesReadStale"), stage.Heard[^1].Text);
    }

    [Fact]
    public async Task AFailedReadThatNoBannerReportsIsSpokenByTheStaleLine()
    {
        var (model, stage) = Volumes();

        await Assert.ThrowsAsync<IOException>(() => Operation(model, () => model.ReadMutationInventoryAsync(
            _ => throw new IOException("Read failed."), capability, default)));
        stage.Advance(second);

        Assert.Equal(["VolumesInventoryStatus"], stage.HeardLines);
    }

    // The banner reports the read that the Delete ended in. A filter that the person types afterwards changes the count
    // without a read, so the count line speaks it, once.
    [Fact]
    public async Task AFilterTypedWhileTheBannerIsOpenIsSpokenByTheCountLineOnce()
    {
        var (model, stage) = Volumes();
        await Delete(model, stage, TimeSpan.Zero, _ => Task.FromResult(VolumeInventory(0, volumes: ["cache", "logs"])));
        stage.Advance(second);
        Assert.Equal(["Banner"], stage.HeardLines);
        var before = model.InventoryCaption;

        model.SearchText = "cac";
        stage.Advance(second);

        Assert.True(model.Outcome.ReportsRead);
        Assert.NotEqual(before, model.InventoryCaption);
        Assert.Equal(["Banner", "VolumesInventoryCount"], stage.HeardLines);
        Assert.Equal(model.InventoryCaption, stage.Heard[1].Text);
    }

    // The filter was typed first. The read that the Delete ends in is still a read, and the banner still reports it.
    [Fact]
    public async Task AFilterTypedBeforeAVolumeDeleteDoesNotMakeTheReadThatItReportsSpeakAgain()
    {
        var (model, stage) = Volumes();
        model.Apply(VolumeInventory(0, volumes: ["data", "cache"], offset: 2), capability);
        model.SearchText = "cac";
        stage.Advance(second);
        Assert.Equal(["VolumesInventoryCount"], stage.HeardLines);

        await Delete(model, stage, TimeSpan.Zero, _ => Task.FromResult(VolumeInventory(0, volumes: ["data", "logs"], offset: 3)));
        stage.Advance(second);

        Assert.Equal(["VolumesInventoryCount", "Banner"], stage.HeardLines);
    }

    [Fact]
    public async Task TheReasonForADisabledDeleteIsSpokenEveryTimeItIsAsked()
    {
        var (model, stage) = Volumes(references: 1);
        var row = Assert.Single(model.Items);

        for (var press = 0; press < 2; press++)
        {
            await Operation(model, () => model.DeleteAsync(
                row, (_, _) => Task.FromResult(true),
                (_, _, _) => throw new InvalidOperationException("Mutation must not run."),
                _ => Task.FromResult(VolumeInventory(1)), capability, default));
            stage.Advance(second);
        }

        Assert.Equal(["VolumesDeleteStatus", "VolumesDeleteStatus"], stage.HeardLines);
    }

    [Fact]
    public async Task DisconnectingSpeaksNothingFromTheVolumesPage()
    {
        var (model, stage) = Volumes();
        await Delete(model, stage, TimeSpan.Zero, _ => throw new IOException("Inventory refresh failed."));
        stage.Advance(second);
        var before = stage.Heard.Count;

        model.SetSessionConnected(false);
        stage.Advance(second);

        Assert.Equal(before, stage.Heard.Count);
    }

    // A pressed Refresh under an open error or warning is confirmed. The result reported the read that the operation ended in.
    // The read that the person asks for is a newer one, so the result no longer speaks for the read, and the line that
    // reports it says it, once.
    [Theory]
    [InlineData(VolumeMutationItemStatus.Failed)]
    [InlineData(VolumeMutationItemStatus.Unknown)]
    public async Task APressedRefreshUnderAnOpenVolumesErrorOrWarningIsConfirmedByTheCountLine(
        VolumeMutationItemStatus status)
    {
        var (model, stage) = Volumes();
        await Delete(model, stage, TimeSpan.Zero, _ => Task.FromResult(VolumeInventory(0)), status);
        stage.Advance(second);
        Assert.Equal(["Banner"], stage.HeardLines);
        Assert.True(model.Outcome.ReportsRead);
        Assert.False(model.Outcome.OffersRefresh);

        await Pressed(stage, ["VolumesInventoryCount"], () => Read(model, stage, TimeSpan.Zero, VolumeInventory(0, offset: 2)));
        stage.Advance(second);

        Assert.True(model.Outcome.IsOpen);
        Assert.False(model.Outcome.ReportsRead);
        Assert.Equal(["Banner", "VolumesInventoryCount"], stage.HeardLines);
        Assert.Equal(model.InventoryCaption, stage.Heard[1].Text);
    }

    // The first read that a result that needed it gets is said by the result. The next one, pressed by the person, is news.
    [Fact]
    public async Task ARefreshThatAnErrorNeededIsSpokenByTheErrorAndTheNextOneByTheCountLine()
    {
        var (model, stage) = Volumes();
        await Delete(
            model, stage, TimeSpan.Zero, _ => throw new IOException("Inventory refresh failed."),
            VolumeMutationItemStatus.Failed);
        stage.Advance(second);
        await Pressed(stage, ["VolumesInventoryCount"], () => Read(model, stage, TimeSpan.Zero, VolumeInventory(0, offset: 2)));
        stage.Advance(second);
        Assert.Equal(["Banner", "Banner"], stage.HeardLines);
        Assert.True(model.Outcome.ReportsRead);

        await Pressed(stage, ["VolumesInventoryCount"], () => Read(model, stage, TimeSpan.Zero, VolumeInventory(0, offset: 3)));
        stage.Advance(second);

        Assert.Equal(["Banner", "Banner", "VolumesInventoryCount"], stage.HeardLines);
        Assert.False(model.Outcome.ReportsRead);
    }

    // The one exception to "dialog first". A person waits for the result of a Delete and opens the user guide meanwhile. The
    // result is heard at once, while the guide is open. The lines that it covers stay silent behind the guide, and when the
    // guide closes nothing is said for the read or for the result again.
    [Fact]
    public async Task AResultIsHeardAtOnceBehindAnOpenDialogAndNothingIsSaidWhenItCloses()
    {
        var (model, stage) = Volumes();
        stage.DialogIsOpen = true;

        await Delete(model, stage, TimeSpan.Zero, _ => Task.FromResult(VolumeInventory(0, volumes: [])));
        stage.Advance(second);

        Assert.Equal(["Banner"], stage.HeardLines);
        Assert.Equal(TimeSpan.Zero, stage.Heard[0].At);
        Assert.True(model.Outcome.ReportsRead);

        stage.DialogIsOpen = false;
        stage.Advance(second);

        Assert.Equal(["Banner"], stage.HeardLines);
    }

    // The person pressed Refresh and no read ran: the app was busy, or the request was refused. The confirmation ends with
    // the request, so a read that nobody pressed and that shows the same caption says nothing.
    [Fact]
    public async Task APressThatRanNoReadLeavesNothingForALaterReadThatNobodyPressed()
    {
        var (model, stage) = Volumes();

        await Pressed(stage, ["VolumesInventoryCount"], () => Task.CompletedTask);
        await Read(model, stage, TimeSpan.Zero, VolumeInventory(0));
        stage.Advance(second);

        Assert.Empty(stage.Heard);
    }

    // The filter that the person typed changed the count under the open result, and then they pressed Refresh. The read
    // takes longer than the pause. A state that is not the one that the filter was typed in is a read in progress: the
    // count no longer follows the filter, the result still reports reads, and the line that says "loading" stays silent.
    // Only the count that the new read brings is said.
    [Fact]
    public async Task APressedRefreshAfterAFilterWasTypedUnderAnOpenVolumesResultDoesNotSpeakTheLoadingLine()
    {
        var (model, stage) = Volumes();
        await Delete(model, stage, TimeSpan.Zero, _ => Task.FromResult(VolumeInventory(0, volumes: ["cache", "logs"])));
        stage.Advance(second);
        model.SearchText = "cac";
        stage.Advance(second);
        Assert.Equal(["Banner", "VolumesInventoryCount"], stage.HeardLines);
        Assert.True(model.Outcome.ReportsRead);

        await Pressed(stage, ["VolumesInventoryCount"], () => Read(
            model, stage, longRead, VolumeInventory(0, volumes: ["cache", "logs"], offset: 2)));
        stage.Advance(second);

        Assert.Equal(["Banner", "VolumesInventoryCount", "VolumesInventoryCount"], stage.HeardLines);
        Assert.Equal(model.InventoryCaption, stage.Heard[2].Text);
    }

    // ---- Networks ----

    [Fact]
    public async Task ANetworkReadAsksFirstAndSpeaksTheReadingLineAndThenTheSnapshot()
    {
        var (model, stage, _) = Networks(withList: false);
        var consent = new DialogConsent(stage);

        await model.RefreshAsync(networkCapability, consent, (_, _, _) =>
        {
            stage.Advance(longRead);
            return Task.FromResult(NetworkInventory());
        }, default);
        stage.Advance(second);

        // Confirming is behind the dialog, so the dialog speaks it. Reading and the snapshot are news afterwards.
        Assert.Equal(["NetworksStatus", "NetworksStatus"], stage.HeardLines);
        Assert.Equal(LocalizationTests.English.GetString("NetworksLoading"), stage.Heard[0].Text);
        Assert.Equal(model.Status, stage.Heard[1].Text);
    }

    [Fact]
    public async Task ANetworkDeleteWithAGoodReadIsSpokenByTheBannerOnly()
    {
        var (model, stage, _) = Networks();

        await DeleteNetwork(model, stage, _ => Task.FromResult(NetworkInventory(names: [])));
        stage.Advance(second);

        Assert.Equal(["Banner"], stage.HeardLines);
    }

    [Fact]
    public async Task ANetworkDeleteWithAFailedReadIsSpokenByTheBannerOnly()
    {
        var (model, stage, _) = Networks();

        await DeleteNetwork(model, stage, _ => throw new IOException("refresh failed"));
        stage.Advance(second);

        Assert.Equal(NetworkInventoryState.Failed, model.State);
        Assert.Equal(["Banner"], stage.HeardLines);
    }

    // A pressed Refresh under an open error is confirmed, as on Volumes: the read is newer than the one that the result
    // reported, so the status line says it.
    [Fact]
    public async Task APressedRefreshUnderAnOpenNetworksErrorIsConfirmedByTheStatusLine()
    {
        var time = new ManualClock();
        var (model, stage, _) = Networks(names: ["alpha", "beta"], utcNow: time.GetUtcNow);
        time.Advance(second);
        await DeleteNetwork(
            model, stage, _ => Task.FromResult(NetworkInventory(names: ["alpha", "beta"])), NetworkMutationStatus.Failed);
        stage.Advance(second);
        Assert.Equal(["Banner"], stage.HeardLines);
        Assert.True(model.Outcome.ReportsRead);

        time.Advance(second);
        await Pressed(stage, ["NetworksStatus"], () => model.RefreshAsync(
            networkCapability, new ApprovingConsent(), (_, _, _) => Task.FromResult(NetworkInventory(names: ["alpha", "beta"])),
            default));
        stage.Advance(second);

        Assert.True(model.Outcome.IsOpen);
        Assert.False(model.Outcome.ReportsRead);
        Assert.Equal(["Banner", "NetworksStatus"], stage.HeardLines);
        Assert.Equal(model.Status, stage.Heard[1].Text);
    }

    // The person typed a filter while the list was out of date (a failed read leaves no snapshot, before and after), then
    // pressed Refresh in the result, and the read takes longer than the pause. Only the state tells that this is a read and
    // not the filter. The result still reports reads, so the line that says "loading" stays silent, and the result says the
    // end of the read.
    [Fact]
    public async Task APressedRefreshAfterAFilterOnAnOutOfDateNetworksListLeavesTheLoadingLineToTheResult()
    {
        var time = new ManualClock();
        var (model, stage, _) = Networks(names: ["alpha", "beta"], utcNow: time.GetUtcNow);
        time.Advance(second);
        await DeleteNetwork(model, stage, _ => throw new IOException("Inventory refresh failed."));
        stage.Advance(second);
        model.SearchText = "alp";
        stage.Advance(second);
        Assert.Equal(["Banner"], stage.HeardLines);
        Assert.True(model.Outcome.OffersRefresh);
        Assert.True(model.Outcome.ReportsRead);

        time.Advance(second);
        await Pressed(stage, ["NetworksStatus"], () => model.RefreshAsync(
            networkCapability, new ApprovingConsent(),
            (_, _, _) =>
            {
                stage.Advance(longRead);
                return Task.FromResult(NetworkInventory(names: ["alpha", "beta"]));
            },
            default));
        stage.Advance(second);

        Assert.Equal(["Banner", "Banner"], stage.HeardLines);
        Assert.True(model.Outcome.ReportsRead);
    }

    // After a Delete whose read worked, the banner stays open until the next read. It reports that read and not the filter
    // that the person types afterwards, so the count that the filter changes is spoken, once.
    [Fact]
    public async Task AFilterTypedWhileTheBannerIsOpenIsSpokenByTheStatusLineOnce()
    {
        var (model, stage, _) = Networks(names: ["alpha", "beta"]);
        await DeleteNetwork(model, stage, _ => Task.FromResult(NetworkInventory(names: ["beta", "gamma"])));
        stage.Advance(second);
        Assert.Equal(["Banner"], stage.HeardLines);
        var before = model.Status;

        model.SearchText = "gam";
        stage.Advance(second);

        Assert.True(model.Outcome.ReportsRead);
        Assert.NotEqual(before, model.Status);
        Assert.Equal(["Banner", "NetworksStatus"], stage.HeardLines);
        Assert.Equal(model.Status, stage.Heard[1].Text);
    }

    // The filter was typed first. The read that the Delete ends in is still a read, and the banner still reports it.
    [Fact]
    public async Task AFilterTypedBeforeADeleteDoesNotMakeTheReadThatItReportsSpeakAgain()
    {
        var (model, stage, _) = Networks(names: ["alpha", "beta"]);
        model.SearchText = "alp";
        stage.Advance(second);
        Assert.Equal(["NetworksStatus"], stage.HeardLines);

        await DeleteNetwork(model, stage, _ => Task.FromResult(NetworkInventory(names: ["beta", "gamma"])));
        stage.Advance(second);

        Assert.Equal(["NetworksStatus", "Banner"], stage.HeardLines);
    }

    [Fact]
    public void CopyingAnIdTwiceAndCopyingTwoDifferentNetworksAreEachSpoken()
    {
        var (model, stage, _) = Networks(names: ["alpha", "beta"]);
        var clipboard = new RecordingClipboard();
        var alpha = model.Items.Single(row => row.Name == "alpha");
        var beta = model.Items.Single(row => row.Name == "beta");

        foreach (var row in new[] { alpha, alpha, beta })
        {
            model.CopyId(row, clipboard);
            stage.Advance(second);
        }

        Assert.Equal(["NetworksCopyStatus", "NetworksCopyStatus", "NetworksCopyStatus"], stage.HeardLines);
        Assert.Equal(3, clipboard.Writes);
    }

    private static readonly RuntimeCapabilityContext networkCapability = new(
        "3.0.4", null, null, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);

    private static readonly string longId = string.Concat(Enumerable.Repeat("0123456789abcdef", 4));

    private static (NetworksViewModel Model, Stage Stage, FixedReader Reader) Networks(
        bool withList = true, string[]? names = null, Func<DateTimeOffset>? utcNow = null)
    {
        var reader = new FixedReader();
        var model = new NetworksViewModel(LocalizationTests.English, reader, () => true, utcNow);
        model.SetSessionConnected(session);
        model.UpdateAvailability();
        if (withList)
            model.Apply(NetworkInventory(names: names), networkCapability);
        var stage = new Stage();
        stage.Add("NetworksStatus", () => model.Status, () => model.IsStatusVisible, VoiceSubject.Read, model);
        stage.Add("NetworksCopyStatus", () => model.CopyStatus, () => model.IsCopyStatusVisible);
        stage.Add("NetworksDeleteStatus", () => model.DeleteStatus, () => model.IsDeleteStatusVisible);
        stage.Watch(model);
        stage.Watch(model.Outcome);
        stage.Load();
        return (model, stage, reader);
    }

    private static Task<bool> DeleteNetwork(
        NetworksViewModel model, Stage stage, Func<CancellationToken, Task<NetworkMutationInventory>> read,
        NetworkMutationStatus status = NetworkMutationStatus.Succeeded) =>
        model.DeleteAsync(
            model.Items[0],
            (_, _) => Task.FromResult(true),
            (_, _, _) => Task.FromResult(new NetworkMutationExecutionResult(status, false, "")),
            token =>
            {
                stage.Advance(TimeSpan.Zero);
                return read(token);
            },
            networkCapability, default);

    private static NetworkMutationInventory NetworkInventory(string[]? names = null) => new(
        session,
        (names ?? ["prod-net"]).Select((name, index) => new NetworkMutationInventoryItem(
            NetworkInspect(index == 0 ? longId : longId[..^1] + index.ToString(CultureInfo.InvariantCulture), name), 0)).ToArray());

    private static NetworkInspect NetworkInspect(string id, string name)
    {
        var root = JsonNode.Parse(File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "Fixtures", "network-inspect.json")))!;
        var network = (root as JsonArray)?[0] ?? root;
        network["Id"] = id;
        network["Name"] = name;
        return WslcJson.ParseNetworkInspect($"[{network.ToJsonString()}]");
    }

    private sealed class FixedReader : INetworkReader
    {
        public RuntimeSession? Target { get; set; } = session;

        public Task<IReadOnlyList<NetworkInspect>> ReadAsync(
            RuntimeSession confirmedTarget, RuntimeCapabilityContext capability, CancellationToken token) =>
            throw new InvalidOperationException("The test reads through the mutation inventory.");
    }

    // The person confirms the read in a dialog. The dialog is open for longer than the pause.
    private sealed class DialogConsent(Stage stage) : INetworkReadConsent
    {
        public Task<bool> ConfirmAsync(RuntimeSession target, CancellationToken cancellationToken)
        {
            stage.DialogIsOpen = true;
            stage.Advance(second);
            stage.DialogIsOpen = false;
            return Task.FromResult(true);
        }
    }

    private sealed class ApprovingConsent : INetworkReadConsent
    {
        public Task<bool> ConfirmAsync(RuntimeSession target, CancellationToken cancellationToken) => Task.FromResult(true);
    }

    private sealed class RecordingClipboard : IClipboardTextWriter
    {
        public int Writes { get; private set; }

        public bool TrySetText(string text, ClipboardWriteOptions options)
        {
            Writes++;
            return true;
        }
    }

    // ---- Images ----

    private static readonly string imageId =
        "sha256:fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210";

    [Fact]
    public async Task AnImageDeleteWithAGoodReadIsSpokenByTheBannerOnly()
    {
        var (model, containers, stage) = Images();
        var row = Assert.Single(model.Items);

        await RemoveImage(model, containers, row, stage, fail: false);
        stage.Advance(second);

        Assert.Equal(["Banner"], stage.HeardLines);
    }

    [Fact]
    public async Task AnImageDeleteWithAFailedReadIsSpokenByTheBannerOnly()
    {
        var (model, containers, stage) = Images();
        var row = Assert.Single(model.Items);

        await RemoveImage(model, containers, row, stage, fail: true);
        stage.Advance(second);

        Assert.Equal(ContainerInventoryState.Stale, model.InventoryState);
        Assert.Equal(["Banner"], stage.HeardLines);
    }

    // Under an open result the Images page shows no caption, so the footer is the voice of a pressed Refresh. The result
    // reported the read that the operation ended in. The read that the person asks for is a newer one, so the result no
    // longer covers the footer, and the footer says it.
    [Fact]
    public async Task APressedRefreshUnderAnOpenImagesErrorIsSpokenByTheFooter()
    {
        var main = new MainViewModel(
            new(new IdleRunner()),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<MainViewModel>.Instance,
            LocalizationTests.English, new FakeRuntimePrerequisites());
        var (model, containers, stage) = Images(main.Containers, main.Images);
        var row = Assert.Single(model.Items);
        await RemoveImage(model, containers, row, stage, fail: false, ImageMutationItemStatus.Failed);
        stage.Advance(second);
        var page = main.PageThatSpeaksForFooter(NavigationDestination.Images);
        Assert.Equal(["Banner"], stage.HeardLines);
        Assert.False(model.IsReadLineShown);
        Assert.True(model.Outcome.ReportsRead);
        Assert.True(Voices.FooterIsCovered(page, dialogIsOpen: false));

        var fresh = ImageInventory(DateTimeOffset.UtcNow.AddSeconds(30), count: 2);
        await ReadImages(model, containers, _ => Task.FromResult(fresh));
        model.Apply(fresh.Images, fresh.Containers, fresh.CapturedAt);
        stage.Advance(second);

        Assert.True(model.Outcome.IsOpen);
        Assert.False(model.Outcome.ReportsRead);
        Assert.Equal(["Banner"], stage.HeardLines);
        Assert.False(Voices.FooterIsCovered(page, dialogIsOpen: false));
    }

    [Fact]
    public async Task AnImageRefreshIsSpokenByTheCaptionOnceAndNotByTheFooterToo()
    {
        var main = new MainViewModel(
            new(new IdleRunner()),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<MainViewModel>.Instance,
            LocalizationTests.English, new FakeRuntimePrerequisites());
        var (model, containers, stage) = Images(main.Containers, main.Images);

        var fresh = ImageInventory(DateTimeOffset.UtcNow.AddSeconds(5), count: 2);
        await ReadImages(model, containers, _ =>
        {
            stage.Advance(longRead);
            return Task.FromResult(fresh);
        });
        model.Apply(fresh.Images, fresh.Containers, fresh.CapturedAt);
        stage.Advance(second);

        Assert.Equal(["ImagesInventoryStatus"], stage.HeardLines.Distinct());
        Assert.Equal(model.InventoryStatus, stage.Heard[^1].Text);
        // The footer asks the page, and the page says the same read with its line.
        Assert.True(model.IsReadLineShown);
        Assert.True(Voices.FooterIsCovered(main.PageThatSpeaksForFooter(NavigationDestination.Images), false));
    }

    [Fact]
    public async Task AnImageListWithoutALineLeavesTheFooterToSpeak()
    {
        var main = new MainViewModel(
            new(new IdleRunner()),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<MainViewModel>.Instance,
            LocalizationTests.English, new FakeRuntimePrerequisites());
        var empty = new Inventory([], [], DateTimeOffset.UtcNow);

        await Busy(main.Images, main.Containers, () => main.Containers.ReadInventoryAsync(_ => Task.FromResult(empty), default));
        main.Images.Apply(empty.Images, empty.Containers, empty.CapturedAt);

        Assert.False(main.Images.IsReadLineShown);
        Assert.False(Voices.FooterIsCovered(main.PageThatSpeaksForFooter(NavigationDestination.Images), false));
    }

    // ---- Pull and load ----

    // The whole pull: it starts, bytes move every 200 ms for a minute, and it ends with a result. The person hears
    // "Starting" and "Pulling" once each, then the banner. The stale caption of the list is never read on its own.
    [Fact]
    public async Task APullIsSpokenAsStartingAndPullingOnceEachAndThenTheBanner()
    {
        var (model, containers, stage) = Images();
        containers.Invalidate(InventoryStaleReason.ImagePull);

        await Busy(model, containers, () => model.Pull.RunAsync(session, async (progress, token) =>
        {
            stage.Advance(second);
            for (var update = 1; update <= 300; update++)
            {
                progress.Report(ImagePullProgress.FromNative(3, (ulong)update * 1_048_576, 300UL * 1_048_576));
                model.Pull.UpdateProgress();
                stage.Advance(TimeSpan.FromMilliseconds(200));
            }
            await Task.CompletedTask;
        }, default));
        stage.Advance(second);

        Assert.Equal(["ImagePullStatus", "ImagePullStatus", "Banner"], stage.HeardLines);
        Assert.Equal(
            [TimeSpan.FromMilliseconds(400), TimeSpan.FromMilliseconds(1400)],
            stage.Heard.Take(2).Select(item => item.At));
        Assert.Equal(LocalizationTests.English.GetString("ImagePullStarting"), stage.Heard[0].Text);
        Assert.StartsWith("Downloading", stage.Heard[1].Text, StringComparison.Ordinal);
        Assert.True(model.Outcome.OffersRefresh);
    }

    [Fact]
    public async Task APullThatFailsIsSpokenAsStartingAndTheBanner()
    {
        var (model, containers, stage) = Images();
        containers.Invalidate(InventoryStaleReason.ImagePull);

        await Busy(model, containers, () => model.Pull.RunAsync(session, (_, _) =>
        {
            stage.Advance(second);
            throw new ImagePullException(unchecked((int)0x80070057));
        }, default));
        stage.Advance(second);

        Assert.Equal(["ImagePullStatus", "Banner"], stage.HeardLines);
        Assert.Equal(OutcomeSeverity.Error, model.Outcome.Severity);
    }

    [Fact]
    public async Task ACanceledPullIsSpokenAsStartingCancelingAndTheBanner()
    {
        var (model, containers, stage) = Images();
        containers.Invalidate(InventoryStaleReason.ImagePull);

        await Busy(model, containers, () => model.Pull.RunAsync(session, (_, token) =>
        {
            stage.Advance(second);
            model.Pull.CancelCommand.Execute(null);
            stage.Advance(second);
            token.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        }, default));
        stage.Advance(second);

        Assert.Equal(["ImagePullStatus", "ImagePullStatus", "Banner"], stage.HeardLines);
        Assert.Equal(LocalizationTests.English.GetString("ImagePullCanceling"), stage.Heard[1].Text);
        Assert.Equal(OutcomeSeverity.Warning, model.Outcome.Severity);
    }

    [Fact]
    public async Task ALoadIsSpokenAsCopyingCheckingTheCopyLoadingRefreshingOnceEachAndThenTheBanner()
    {
        var (model, containers, stage) = Images();

        await Busy(model, containers, () => model.Load.RunAsync(session, async (progress, token) =>
        {
            for (var update = 1; update <= 300; update++)
            {
                progress.Report(new ImageLoadProgress(ImageLoadPhase.Staging, update * 1_048_576L, 300L * 1_048_576, null));
                model.Load.UpdateProgress();
                stage.Advance(TimeSpan.FromMilliseconds(200));
            }
            for (var update = 1; update <= 300; update++)
            {
                progress.Report(new ImageLoadProgress(ImageLoadPhase.Verifying, update * 1_048_576L, 300L * 1_048_576, null));
                model.Load.UpdateProgress();
                stage.Advance(TimeSpan.FromMilliseconds(200));
            }
            progress.Report(new ImageLoadProgress(ImageLoadPhase.Loading, 300L * 1_048_576, 300L * 1_048_576, null));
            model.Load.UpdateProgress();
            stage.Advance(second);
            await Task.CompletedTask;
            return new ImageLoadResult(
                ImageLoadOutcome.Succeeded, ImageLoadRefusal.None, PodWin.Core.Archives.ArchiveStageFailure.None, null,
                new(PodWin.Core.Archives.ArchiveCleanupState.Succeeded), true);
        }, _ =>
        {
            stage.Advance(second);
            return Task.FromResult(new ImageLoadRefresh(InventoryRefresh.Succeeded));
        }, default));
        stage.Advance(second);

        Assert.Equal(
            ["ImageLoadStatus", "ImageLoadStatus", "ImageLoadStatus", "ImageLoadStatus", "Banner"], stage.HeardLines);
        Assert.StartsWith("Preparing archive", stage.Heard[0].Text, StringComparison.Ordinal);
        Assert.StartsWith("Checking the copy", stage.Heard[1].Text, StringComparison.Ordinal);
        Assert.Equal(LocalizationTests.English.GetString("ImageLoadProgressLoading"), stage.Heard[2].Text);
        Assert.Equal(LocalizationTests.English.GetString("ImagesLoadingRefresh"), stage.Heard[3].Text);
    }

    // ---- Containers ----

    // The count caption of Containers has no line of the helper, so the footer says a read of this page and the page says
    // only what filtering did to the count.
    [Fact]
    public void AContainersReadIsSpokenByTheFooterAndAFilterByThePage()
    {
        var model = new ContainersViewModel(LocalizationTests.English) { CanRefresh = true };
        var web = new ContainerSummary(new string('a', 64), "web", "example:latest", "running", "Up", "");
        var db = new ContainerSummary(new string('b', 64), "db", "example:latest", "exited", "Exited", "");
        var snapshot = new DateTimeOffset(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);
        model.Apply([web, db], snapshot);

        Assert.False(model.IsReadLineShown);
        Assert.False(Voices.FooterIsCovered(model, dialogIsOpen: false));

        var announced = model.CapturedAt;
        model.Apply([web], snapshot.AddMinutes(1));
        Assert.False(VoiceOrder.PageSpeaksForCount(announced, model.CapturedAt));

        announced = model.CapturedAt;
        model.SearchText = "web";
        Assert.True(VoiceOrder.PageSpeaksForCount(announced, model.CapturedAt));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AContainerActionWhoseReadWorksOrFailsIsSpokenByTheBannerAndNotByTheListOrTheFooter(bool readWorks)
    {
        var model = new ContainersViewModel(LocalizationTests.English) { CanRefresh = true };
        var row = new ContainerSummary(new string('a', 64), "web", "example:latest", "running", "Up", "");
        model.Apply([row], DateTimeOffset.UtcNow);
        model.SetMutationContext(session, session, new("3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct));
        Assert.False(VoiceOrder.ReadLinesAreCovered(model));

        // The app turns CanRefresh off for the length of the operation.
        model.CanRefresh = false;
        await model.MutateAsync(
            Assert.Single(model.Items), ContainerMutationAction.Delete,
            (_, _) => Task.FromResult<ContainerMutationOptions?>(new(false, false)),
            (_, _, _, _, _, _) => Task.FromResult(ContainerLifecycleItemStatus.Succeeded),
            _ => readWorks
                ? Task.FromResult(new Inventory([], [], DateTimeOffset.UtcNow.AddSeconds(1)))
                : Task.FromException<Inventory>(new IOException("refresh failed")),
            default);
        model.CanRefresh = true;

        Assert.True(model.Outcome.ReportsRead);
        Assert.True(VoiceOrder.ReadLinesAreCovered(model));
        Assert.True(Voices.FooterIsCovered(model, false));
        model.Outcome.Dismiss();
        Assert.False(VoiceOrder.ReadLinesAreCovered(model));
    }

    // The footer is the voice of a read of the Containers page. A pressed Refresh under an open error is a newer read than the
    // one that the result reported, so the result no longer covers the footer, and the footer says the read.
    [Fact]
    public async Task APressedRefreshUnderAnOpenContainersErrorIsSpokenByTheFooter()
    {
        var model = new ContainersViewModel(LocalizationTests.English) { CanRefresh = true };
        var row = new ContainerSummary(new string('a', 64), "web", "example:latest", "running", "Up", "");
        model.Apply([row], DateTimeOffset.UtcNow);
        model.SetMutationContext(session, session, new("3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct));
        model.CanRefresh = false;
        await model.MutateAsync(
            Assert.Single(model.Items), ContainerMutationAction.Delete,
            (_, _) => Task.FromResult<ContainerMutationOptions?>(new(false, false)),
            (_, _, _, _, _, _) => Task.FromResult(ContainerLifecycleItemStatus.Failed),
            _ => Task.FromResult(new Inventory([row], [], DateTimeOffset.UtcNow.AddSeconds(1))),
            default);
        model.CanRefresh = true;
        Assert.True(model.Outcome.ReportsRead);
        Assert.True(Voices.FooterIsCovered(model, false));

        model.Apply([row], DateTimeOffset.UtcNow.AddSeconds(30));

        Assert.True(model.Outcome.IsOpen);
        Assert.False(Voices.FooterIsCovered(model, false));
    }

    // ---- Dialogs ----

    // The result dialog of a Run or a Try in sandbox is open while the page changes behind it. The page stays silent, and
    // what it shows when the dialog closes was given by the dialog.
    [Fact]
    public async Task APageThatChangesBehindAResultDialogStaysSilentAndDoesNotSpeakWhenTheDialogCloses()
    {
        var (model, containers, stage) = Images();
        stage.DialogIsOpen = true;
        stage.DialogGivesResult = true;

        var fresh = ImageInventory(DateTimeOffset.UtcNow.AddSeconds(5), count: 2);
        await ReadImages(model, containers, _ => Task.FromResult(fresh));
        model.Apply(fresh.Images, fresh.Containers, fresh.CapturedAt);
        stage.Advance(second);
        stage.DialogIsOpen = false;
        stage.DialogGivesResult = false;
        stage.Advance(second);

        Assert.Empty(stage.Heard);
    }

    // Run: the read after the run changes the caption of the list, and the result dialog opens before the pause is over.
    // The dialog speaks. The caption does not, and it stays silent when the dialog is closed.
    [Fact]
    public async Task ARunThatEndsInAResultDialogIsSpokenByTheDialogAndNotByTheListCaption()
    {
        var (model, containers, stage) = Images();

        var fresh = ImageInventory(DateTimeOffset.UtcNow.AddSeconds(5), count: 2);
        await ReadImages(model, containers, _ => Task.FromResult(fresh));
        model.Apply(fresh.Images, fresh.Containers, fresh.CapturedAt);
        stage.Advance(TimeSpan.FromMilliseconds(100));
        stage.DialogIsOpen = true;
        stage.DialogGivesResult = true;
        stage.Advance(second);
        stage.DialogIsOpen = false;
        stage.DialogGivesResult = false;
        stage.Advance(second);

        Assert.Empty(stage.Heard);
    }

    // What the dialog did not say is news. A newer read after the dialog closed has a new caption, and it is spoken.
    [Fact]
    public async Task ANewerReadAfterTheDialogClosedIsSpokenOnce()
    {
        var (model, containers, stage) = Images();
        stage.DialogIsOpen = true;
        stage.DialogGivesResult = true;
        var behindTheDialog = ImageInventory(DateTimeOffset.UtcNow.AddSeconds(5), count: 2);
        await ReadImages(model, containers, _ => Task.FromResult(behindTheDialog));
        model.Apply(behindTheDialog.Images, behindTheDialog.Containers, behindTheDialog.CapturedAt);
        stage.Advance(second);
        stage.DialogIsOpen = false;
        stage.DialogGivesResult = false;
        stage.Advance(second);
        Assert.Empty(stage.Heard);

        var afterwards = ImageInventory(DateTimeOffset.UtcNow.AddSeconds(10), count: 3);
        await ReadImages(model, containers, _ => Task.FromResult(afterwards));
        model.Apply(afterwards.Images, afterwards.Containers, afterwards.CapturedAt);
        stage.Advance(second);

        Assert.Equal(["ImagesInventoryStatus"], stage.HeardLines);
        Assert.Equal(model.InventoryStatus, stage.Heard[0].Text);
    }

    // A dialog that opens another one, such as the command palette that opens the user guide, leaves a moment with none open.
    // A line that waited behind the first one must not speak in that moment, nor into the second dialog. It speaks once, when
    // no dialog has been open for a pause. The lines are asked what the app asks: a real dialog tracker, in the same terms.
    // The line looks again every 400 ms, from the moment that its text changed.
    [Fact]
    public void ALineThatWaitedBehindADialogIsNotSaidInTheMomentBetweenTwoDialogsAndIsSaidAPauseAfterTheLastOne()
    {
        var stage = new Stage();
        var dialogs = new DialogPresentationTracker(new DialogGate(TimeSpan.FromSeconds(30), stage.Clock));
        stage.DialogProbe = () => dialogs.IsActiveWithin(StatusLineAnnouncement.Pause);
        var behind = "";
        stage.Add("Behind", () => behind);
        stage.Load();

        // At 0 ms the first dialog is open and the line changes.
        Assert.True(dialogs.Gate.TryEnter());
        behind = "Ready";
        stage.Changed();
        stage.Advance(TimeSpan.FromMilliseconds(1000));
        Assert.Empty(stage.Heard);

        // At 1000 ms the first dialog closes. The line looks at 1200 ms, in the moment before the second one opens at 1250 ms.
        dialogs.Gate.Exit();
        stage.Advance(TimeSpan.FromMilliseconds(250));
        Assert.Empty(stage.Heard);
        Assert.True(dialogs.Gate.TryEnter());
        stage.Advance(TimeSpan.FromMilliseconds(2000));
        Assert.Empty(stage.Heard);

        // At 3250 ms the last dialog closes. The look at 3600 ms is 350 ms after it, so the line waits, and it speaks at 4000 ms.
        dialogs.Gate.Exit();
        stage.Advance(TimeSpan.FromMilliseconds(450));
        Assert.Empty(stage.Heard);
        stage.Advance(second);

        Assert.Equal(["Behind"], stage.HeardLines);
        Assert.Equal("Ready", stage.Heard[0].Text);
        Assert.Equal(TimeSpan.FromMilliseconds(4000), stage.Heard[0].At);
        stage.Advance(second);
        Assert.Single(stage.Heard);
    }

    // The command palette or the user guide says nothing about a read that finishes behind it. The read waits, and it is
    // said once when the dialog closes, with the caption that the page shows then.
    [Fact]
    public async Task AReadThatFinishesBehindADialogThatGivesNoResultIsSpokenOnceWhenItCloses()
    {
        var (model, containers, stage) = Images();
        stage.DialogIsOpen = true;

        var fresh = ImageInventory(DateTimeOffset.UtcNow.AddSeconds(5), count: 2);
        await ReadImages(model, containers, _ => Task.FromResult(fresh));
        model.Apply(fresh.Images, fresh.Containers, fresh.CapturedAt);
        stage.Advance(TimeSpan.FromSeconds(5));
        Assert.Empty(stage.Heard);

        stage.DialogIsOpen = false;
        stage.Advance(second);

        Assert.Equal(["ImagesInventoryStatus"], stage.HeardLines);
        Assert.Equal(model.InventoryStatus, stage.Heard[0].Text);
        stage.Advance(second);
        Assert.Single(stage.Heard);
    }

    // The same holds for a count and for a line that is no read line: they are news when the dialog closes.
    [Fact]
    public void ACountThatChangesBehindADialogIsSpokenWhenItCloses()
    {
        var (model, stage) = Volumes();
        model.Apply(VolumeInventory(0, volumes: ["data", "cache"], offset: 2), capability);
        stage.Advance(second);
        Assert.Equal(["VolumesInventoryCount"], stage.HeardLines);

        stage.DialogIsOpen = true;
        model.SearchText = "cac";
        stage.Advance(second);
        Assert.Single(stage.Heard);
        stage.DialogIsOpen = false;
        stage.Advance(second);

        Assert.Equal(["VolumesInventoryCount", "VolumesInventoryCount"], stage.HeardLines);
        Assert.Equal(model.InventoryCaption, stage.Heard[1].Text);
    }

    [Fact]
    public void TheTrialStatusIsReadByTheDialogAndNotAgainByThePage()
    {
        var stage = new Stage();
        var trialStatus = "";
        var pageStatus = "";
        stage.Add("HumanSandboxTrialRunStatus", () => trialStatus);
        var page = stage.Add("ImagesActionStatus", () => pageStatus);
        stage.Load();

        // The trial finishes and its result dialog opens over the page. The dialog gives the status.
        stage.DialogIsOpen = true;
        stage.DialogGivesResult = true;
        trialStatus = "The trial finished with exit code 0.";
        stage.Changed();
        stage.Advance(second);

        // The dialog closes and the page shows the same text. It is quiet, because the dialog gave it.
        stage.DialogIsOpen = false;
        stage.DialogGivesResult = false;
        Assert.True(Presentation_DialogGaveTheStatus(presented: true));
        page.Line.Quiet(trialStatus);
        pageStatus = trialStatus;
        stage.Changed();
        stage.Advance(second);

        Assert.Empty(stage.Heard);

        // A trial that could not be shown has only the page to say so.
        Assert.False(Presentation_DialogGaveTheStatus(presented: false));
        pageStatus = "The result could not be shown.";
        stage.Changed();
        stage.Advance(second);
        Assert.Equal(["ImagesActionStatus"], stage.HeardLines);
    }

    // ---- Switching pages and disconnecting ----

    [Fact]
    public async Task AReadThatFinishesWhileThePageIsAwayIsNotSpokenWhenThePageComesBack()
    {
        var (model, containers, stage) = Images();
        var line = stage.Lines.Single(candidate => candidate.Name == "ImagesInventoryStatus");

        line.IsLoaded = false;
        line.Line.Unloaded();
        var fresh = ImageInventory(DateTimeOffset.UtcNow.AddSeconds(5), count: 2);
        await ReadImages(model, containers, _ => Task.FromResult(fresh));
        model.Apply(fresh.Images, fresh.Containers, fresh.CapturedAt);
        stage.Advance(second);
        line.IsLoaded = true;
        line.Line.Loaded();
        stage.Advance(second);

        Assert.Empty(stage.Heard);
    }

    [Fact]
    public async Task DisconnectingSpeaksNothingFromTheImagesNetworksAndVolumesLines()
    {
        var (model, containers, stage) = Images();
        containers.Apply(null);
        model.Apply(null);
        stage.Advance(second);
        Assert.Empty(stage.Heard);

        var (networks, networkStage, reader) = Networks();
        reader.Target = null;
        networks.SetSessionConnected(null);
        networks.UpdateAvailability();
        networkStage.Advance(second);
        Assert.Empty(networkStage.Heard);
    }

    // ---- helpers ----

    // The person presses Refresh: the lines that report the read are asked to confirm it for as long as the request lasts,
    // as LiveText.Confirming does for a page.
    private static async Task Pressed(Stage stage, string[] lines, Func<Task> request)
    {
        var pressed = lines.Select(name => stage.Lines.Single(line => line.Name == name).Line).ToArray();
        foreach (var line in pressed)
            line.Confirm();
        try
        {
            await request();
        }
        finally
        {
            foreach (var line in pressed)
                line.EndConfirm();
        }
    }

    private static bool Presentation_DialogGaveTheStatus(bool presented) =>
        HumanSandboxTrialLaunchFlow.DialogGaveTheStatus(presented
            ? HumanSandboxTrialLaunchOutcome.Presented
            : HumanSandboxTrialLaunchOutcome.NotPresented);

    private static Inventory ImageInventory(DateTimeOffset at, int count = 1) => new(
        [],
        Enumerable.Range(0, count).Select(index => new ImageSummary(
            index == 0 ? imageId : imageId[..^1] + index.ToString(CultureInfo.InvariantCulture), "smoke", "latest", "1 MB")).ToArray(),
        at);

    private static (ImagesViewModel Model, ContainersViewModel Containers, Stage Stage) Images(
        ContainersViewModel? containers = null, ImagesViewModel? existing = null)
    {
        containers ??= new ContainersViewModel(LocalizationTests.English);
        var model = existing ?? new ImagesViewModel(LocalizationTests.English, containers);
        var inventory = ImageInventory(DateTimeOffset.UtcNow);
        model.SetMutationContext(inventory, session, capability);
        containers.Apply(inventory.Containers, inventory.CapturedAt);
        model.Apply(inventory.Images, inventory.Containers, inventory.CapturedAt);
        model.CanRefresh = true;
        var stage = new Stage();
        stage.Add("ImagesInventoryStatus", () => model.InventoryStatus, () => model.IsToolbarStatusVisible,
            VoiceSubject.Read, model);
        stage.Add("ImagesPullInventoryStatus", () => model.InventoryStatus, () => model.IsPullInventoryStatusVisible,
            VoiceSubject.Read, model);
        stage.Add("ImagePullStatus", () => model.Pull.Status, phase: () => model.Pull.StatusPhase,
            parent: () => model.Pull.IsPulling);
        stage.Add("ImageLoadStatus", () => model.Load.Status, phase: () => model.Load.StatusPhase,
            parent: () => model.Load.IsLoading);
        stage.Watch(model);
        stage.Watch(model.Pull);
        stage.Watch(model.Load);
        stage.Watch(model.Outcome);
        stage.Load();
        return (model, containers, stage);
    }

    private static Task RemoveImage(
        ImagesViewModel model, ContainersViewModel containers, ImageListItem row, Stage stage, bool fail,
        ImageMutationItemStatus status = ImageMutationItemStatus.Succeeded) =>
        Busy(model, containers, () => model.MutateAsync(
            row, session, capability,
            (_, _) => Task.FromResult(new ImageMutationConsent(true)),
            (_, _) => Task.FromResult(new ImageMutationExecutionResult(
                [new(imageId, status)], false)),
            async token => await containers.ReadInventoryAsync(_ =>
            {
                stage.Advance(TimeSpan.Zero);
                return fail
                    ? Task.FromException<Inventory>(new IOException("refresh failed"))
                    : Task.FromResult(ImageInventory(DateTimeOffset.UtcNow.AddSeconds(5)));
            }, token),
            default));

    // The app turns CanRefresh off for the length of every read and operation of these pages.
    private static async Task Busy(ImagesViewModel model, ContainersViewModel containers, Func<Task> operation)
    {
        model.CanRefresh = false;
        containers.CanRefresh = false;
        try
        {
            await operation();
        }
        finally
        {
            model.CanRefresh = true;
            containers.CanRefresh = true;
        }
    }

    private static Task ReadImages(
        ImagesViewModel model, ContainersViewModel containers, Func<CancellationToken, Task<Inventory>> read) =>
        Busy(model, containers, () => containers.ReadInventoryAsync(read, default));

    private sealed class IdleRunner : ICommandRunner
    {
        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken) =>
            throw new InvalidOperationException();
    }

    // ---- helpers for volumes ----

    private static (VolumesViewModel Model, Stage Stage) Volumes(
        int references = 0, bool connected = true, bool withList = true)
    {
        var model = new VolumesViewModel(LocalizationTests.English);
        if (connected)
            model.SetSessionConnected(true, session);
        if (withList)
            model.Apply(VolumeInventory(references), capability);
        model.CanRefresh = true;
        var stage = new Stage();
        stage.Add("VolumesInventoryStatus", () => model.InventoryStatus, () => model.IsInventoryStatusVisible,
            VoiceSubject.Read, model);
        stage.Add("VolumesInventoryCount", () => model.InventoryCaption, () => model.IsCountVisible,
            VoiceSubject.Count, model, parent: () => model.IsStatusVisible);
        stage.Add("VolumesDeleteStatus", () => model.DeleteStatus, () => model.IsDeleteStatusVisible);
        stage.Watch(model);
        stage.Watch(model.Outcome);
        stage.Load();
        return (model, stage);
    }

    private static Task<VolumeInventory> Read(
        VolumesViewModel model, Stage stage, TimeSpan duration, VolumeInventory result) =>
        Operation(model, () => model.ReadMutationInventoryAsync(_ =>
        {
            stage.Advance(duration);
            return Task.FromResult(result);
        }, capability, default));

    private static Task<bool> Delete(
        VolumesViewModel model, Stage stage, TimeSpan readDuration, Func<CancellationToken, Task<VolumeInventory>> read,
        VolumeMutationItemStatus status = VolumeMutationItemStatus.Succeeded) =>
        Operation(model, () => model.DeleteAsync(
            Assert.Single(model.Items),
            (_, _) => Task.FromResult(true),
            (_, _, _) => Task.FromResult(new VolumeMutationExecutionResult(
                [new("data", status, status == VolumeMutationItemStatus.Succeeded ? "removed" : "")], false)),
            token =>
            {
                stage.Advance(readDuration);
                return read(token);
            },
            capability, default));

    // The app turns CanRefresh off for the length of every read and deletion.
    private static async Task<T> Operation<T>(VolumesViewModel model, Func<Task<T>> operation)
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

    private static async Task Operation(VolumesViewModel model, Func<Task> operation) =>
        await Operation(model, async () =>
        {
            await operation();
            return true;
        });

    // Later reads are always newer than the first one, as in the app.
    private static VolumeInventory VolumeInventory(
        int references, string[]? volumes = null, int offset = 1) => new(
        session,
        (volumes ?? ["data"]).Select(name => new VolumeInventoryItem(Volume(name), references)).ToArray(),
        DateTimeOffset.UtcNow.AddSeconds(offset),
        null);

    private static VolumeSummary Volume(string name) => new()
    {
        Availability = "N/A",
        Driver = "local",
        Group = "N/A",
        Labels = "",
        Links = "N/A",
        Mountpoint = "/data",
        Name = name,
        Scope = "local",
        Size = "1 GB",
        Status = "N/A"
    };
}

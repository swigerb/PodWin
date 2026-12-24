using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class DiskCompactionTextTests
{
    private static readonly IUiStrings strings = LocalizationTests.English;
    private static readonly Guid sandbox = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");
    private static readonly DateTimeOffset used = new(2026, 12, 3, 9, 0, 0, TimeSpan.Zero);

    private sealed class ZoneClock : TimeProvider
    {
        public override TimeZoneInfo LocalTimeZone { get; } =
            TimeZoneInfo.CreateCustomTimeZone("podwin-compaction-text", new(2, 0, 0), "+02:00", "+02:00");
    }

    [Fact]
    public void TheReviewNamesTheDiskItsSizeAndTheSentenceThatPodWinEndsNothingAndDefaultsToCancel()
    {
        var disk = new DiskCompactionDisk(DiskCompactionTarget.ForSession, @"C:\real\path\storage.vhdx", 1, 100,
            5_368_709_120, used, "PodWin");

        var review = DiskCompactionText.Review(strings, PodWinChannelCapabilities.Store, disk, new ZoneClock());

        Assert.Equal("Compact the disk of your PodWin session?", review.Title);
        Assert.Equal(["Disk", "Size on disk now", "Last used"], review.Fields.Select(field => field.Label));
        Assert.Equal(@"%USERPROFILE%\.podwin\PodWin.Sessions.Store\storage\storage.vhdx", review.Fields[0].Value);
        Assert.True(review.Fields[0].Monospace);
        Assert.Equal("5.00 GB (5,368,709,120 bytes)", review.Fields[1].Value);
        Assert.Equal(used.ToOffset(new TimeSpan(2, 0, 0)).ToString("g", System.Globalization.CultureInfo.CurrentCulture),
            review.Fields[2].Value);
        Assert.Contains("PodWin ends nothing for this. The session must stay disconnected.", review.Explanation,
            StringComparison.Ordinal);
        Assert.Contains("Nothing in the disk is deleted", review.Explanation, StringComparison.Ordinal);
        Assert.Equal("Compact", review.PrimaryButton);
        Assert.Equal("Cancel", review.CloseButton);
        // Compaction deletes nothing, so the review carries no tag about what the action does.
        Assert.Equal(ConsentTone.Informational, review.Tone);
        Assert.Equal("", review.Consequence);
        // The real path of the file is never shown.
        Assert.DoesNotContain(@"C:\real", string.Join(' ', review.Fields.Select(field => field.Value)), StringComparison.Ordinal);
    }

    [Fact]
    public void TheReviewOfASandboxNamesItsFolderAndAnUnrecordedUseIsSaidSo()
    {
        var disk = new DiskCompactionDisk(DiskCompactionTarget.ForSandbox(sandbox), @"C:\real\path\storage.vhdx", 1, 10,
            1_073_737_728, null, sandbox.ToString("N"));

        var direct = DiskCompactionText.Review(strings, PodWinChannelCapabilities.Direct, disk);

        Assert.Equal("Compact the disk of sandbox 0f8fad5b?", direct.Title);
        Assert.Equal(@"%LOCALAPPDATA%\PodWin.Sandboxes.Direct\0f8fad5bd9cb469fa16570867728950e\storage\storage.vhdx",
            direct.Fields[0].Value);
        Assert.Equal("1,023 MB (1,073,737,728 bytes)", direct.Fields[1].Value);
        Assert.Equal("Not recorded", direct.Fields[2].Value);
        Assert.Equal(@"%LOCALAPPDATA%\PodWin.Sessions.Direct\storage\storage.vhdx",
            DiskCompactionText.DisplayPath(RuntimeChannel.Direct, DiskCompactionTarget.ForSession));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            DiskCompactionText.DisplayPath(RuntimeChannel.Unknown, DiskCompactionTarget.ForSession));
    }

    [Fact]
    public void EveryOutcomeSaysWhatHappenedWithTheSizesAndNeverClaimsThatSomethingWasDeleted()
    {
        var target = DiskCompactionTarget.ForSession;
        var freed = new DiskCompactionResult(DiskCompactionOutcome.Freed, DiskCompactionRefusal.None, 5_368_709_120, 3_758_096_384, null);
        var nothing = new DiskCompactionResult(DiskCompactionOutcome.NothingFreed, DiskCompactionRefusal.None, 5_368_709_120, 5_368_709_120, null);
        var canceledChanged = new DiskCompactionResult(DiskCompactionOutcome.Canceled, DiskCompactionRefusal.None, 5_368_709_120, 4_294_967_296, null);
        var canceledSame = canceledChanged with { BytesAfter = 5_368_709_120 };
        var failed = new DiskCompactionResult(DiskCompactionOutcome.Failed, DiskCompactionRefusal.None, 5_368_709_120, 5_368_709_120, unchecked((int)0x80070570));
        var refused = new DiskCompactionResult(DiskCompactionOutcome.Refused, DiskCompactionRefusal.InUse, 5_368_709_120, 5_368_709_120, null);

        var reports = new[] { freed, nothing, canceledChanged, canceledSame, failed, refused }
            .Select(result => DiskCompactionText.Report(strings, target, result)).ToArray();

        Assert.Equal(["Disk compacted", "Nothing could be freed", "Compaction canceled", "Compaction canceled",
            "Compaction didn't finish", "PodWin didn't compact the disk"], reports.Select(report => report.Title));
        Assert.Equal([OperationResult.Succeeded, OperationResult.NeedsAttention, OperationResult.Canceled,
            OperationResult.Canceled, OperationResult.Failed, OperationResult.NeedsAttention],
            reports.Select(report => report.Result));
        Assert.Equal("The disk of your PodWin session took 5.00 GB on disk before and takes 3.50 GB now. PodWin freed 1.50 GB. " +
            "Nothing in the disk was deleted.", reports[0].Detail);
        Assert.Equal("The disk of your PodWin session still takes 5.00 GB on disk. Windows found no unused space to give back. " +
            "Nothing in the disk was deleted.", reports[1].Detail);
        Assert.Equal("Nothing was lost, and the disk of your PodWin session opens as before. It took 5.00 GB on disk before and " +
            "takes 4.00 GB now. You can run the compaction again.", reports[2].Detail);
        Assert.Equal("Nothing was lost, and the disk of your PodWin session opens as before. It still takes 5.00 GB on disk. " +
            "You can run the compaction again.", reports[3].Detail);
        Assert.Equal("Windows stopped compacting the disk of your PodWin session (0x80070570). Nothing was lost, and the disk " +
            "opens as before. It took 5.00 GB on disk before and takes 5.00 GB now. You can try again.", reports[4].Detail);
        Assert.StartsWith("PodWin didn't compact the disk of your PodWin session, because something is using it.",
            reports[5].Detail, StringComparison.Ordinal);
        // Nothing here changes the session, so a result never asks for the list to be read again.
        Assert.All(reports, report => Assert.True(report.NothingChanged));
    }

    [Fact]
    public void AnEndThatPodWinCouldNotTellIsSaidSoWithNoSizeAndTheDiskKeepsItsData()
    {
        var unknown = new DiskCompactionResult(
            DiskCompactionOutcome.Unknown, DiskCompactionRefusal.None, 5_368_709_120, 5_368_709_120, null);

        var report = DiskCompactionText.Report(strings, DiskCompactionTarget.ForSession, unknown);

        Assert.Equal(OperationResult.Unknown, report.Result);
        Assert.Equal("Compaction result unknown", report.Title);
        Assert.Equal("PodWin couldn't tell whether Windows finished. The disk keeps its data. Measure again.", report.Detail);
        // Nothing in the session changed, and no size is named: PodWin doesn't know what the disk looks like now.
        Assert.True(report.NothingChanged);
        Assert.DoesNotContain("GB", report.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("0x", report.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryRefusalHasItsOwnReasonThatNamesTheDiskAndSaysThatNothingWasChanged()
    {
        var sandboxTarget = DiskCompactionTarget.ForSandbox(sandbox);
        var texts = new Dictionary<DiskCompactionRefusal, string>();

        foreach (var refusal in Enum.GetValues<DiskCompactionRefusal>().Where(value => value != DiskCompactionRefusal.None))
        {
            var text = DiskCompactionText.Refusal(strings, sandboxTarget, refusal, unchecked((int)0x80070005));
            Assert.False(string.IsNullOrWhiteSpace(text), refusal.ToString());
            texts[refusal] = text;
        }

        Assert.Equal(texts.Count, texts.Values.Distinct().Count());
        foreach (var (refusal, text) in texts)
        {
            if (refusal == DiskCompactionRefusal.NotQualified)
            {
                Assert.StartsWith("Compacting a disk is off.", text, StringComparison.Ordinal);
                continue;
            }
            Assert.Contains("sandbox 0f8fad5b", text, StringComparison.Ordinal);
            Assert.EndsWith("Nothing was changed.", text, StringComparison.Ordinal);
        }
        Assert.Contains("0x80070005", texts[DiskCompactionRefusal.Unreadable], StringComparison.Ordinal);
        Assert.Contains("still holds the session", texts[DiskCompactionRefusal.SessionHeld], StringComparison.Ordinal);
        Assert.Contains("WSLc still lists it", texts[DiskCompactionRefusal.Registered], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(DiskCompactionUnavailableReason.NotTheStoreApp, "Compacting a disk is off. It is only in the Microsoft Store app.")]
    [InlineData(DiskCompactionUnavailableReason.NotProvenYet,
        "Compacting a disk is off. PodWin turns it on only after it has been proven on a real PC, and that hasn't happened yet.")]
    [InlineData(DiskCompactionUnavailableReason.PcTypeNotQualified,
        "Compacting a disk is off. PodWin hasn't proven it on this type of PC yet.")]
    [InlineData(DiskCompactionUnavailableReason.WindowsBuildNotQualified,
        "Compacting a disk is off. PodWin hasn't proven it on this build of Windows yet.")]
    [InlineData(DiskCompactionUnavailableReason.NotYetProvenWithThisSdk,
        "Compacting a disk is off. PodWin hasn't proven it with this version of the WSLc SDK yet.")]
    public void EveryReasonThatCompactionIsOffHasItsOwnSentence(DiskCompactionUnavailableReason reason, string expected) =>
        Assert.Equal(expected, DiskCompactionText.Off(strings, reason));

    [Fact]
    public void TheProgressTheNameAndTheTargetUseTheWordsOfTheDiskThatIsMeant()
    {
        var session = DiskCompactionTarget.ForSession;
        var sandboxTarget = DiskCompactionTarget.ForSandbox(sandbox);

        Assert.Equal("Compact the disk of your PodWin session", DiskCompactionText.Name(strings, session));
        Assert.Equal("Compact the disk of sandbox 0f8fad5b", DiskCompactionText.Name(strings, sandboxTarget));
        Assert.Equal("Checking the disk of your PodWin session…", DiskCompactionText.Checking(strings, session));
        Assert.Equal("Compacting the disk of sandbox 0f8fad5b…", DiskCompactionText.Running(strings, sandboxTarget, null));
        Assert.Equal("Compacting the disk of sandbox 0f8fad5b… 42%", DiskCompactionText.Running(strings, sandboxTarget, 42));
        Assert.Equal("Canceling… Windows ends the compaction, and the disk stays as it is.", DiskCompactionText.Canceling(strings));
        Assert.Equal("Nothing was changed.", DiskCompactionText.Declined(strings).Detail);
        Assert.Equal(OperationResult.NotStarted, DiskCompactionText.Declined(strings).Result);
    }
}

using PodWin.Core.Archives;

namespace PodWin.Core.Tests;

/// <summary>What a scan keeps in memory, counted from its fields: the bytes of each text and array, and a fixed amount for each object.</summary>
internal static class ScanMemory
{
    /// <summary>
    /// What is kept for a member besides its name, its link target and its JSON: the record, the hash text, the facts of a layer,
    /// and the entries of the two indexes that find a member by name. About 260 bytes were measured; this is the figure that
    /// the worst case uses.
    /// </summary>
    public const long BytesPerMember = 1024;

    /// <summary>A text: the header of the object and two bytes for each character.</summary>
    public static long OfString(string? text) => text is null ? 0 : 22 + 2L * text.Length;

    public static long OfBytes(byte[]? bytes) => bytes is null ? 0 : 24 + bytes.Length;

    public static long Retained(ArchiveScan scan) =>
        scan.Members.Sum(member => BytesPerMember + OfString(member.Name) + OfString(member.LinkName) + OfBytes(member.Json));
}

public sealed class ImageArchiveMemoryTests
{
    private const long mib = 1024 * 1024;

    private static ArchiveScan Scan(byte[] tar, ImageArchiveLimits? limits = null)
    {
        using var stream = new MemoryStream(tar);
        return new ImageArchiveScanner(limits ?? ImageArchiveLimits.Default, null, CancellationToken.None).Scan(stream);
    }

    // A name of exactly this many characters that is safe, one for each number.
    private static string NameOf(int number, int length) =>
        "d/" + number.ToString("D5", System.Globalization.CultureInfo.InvariantCulture) + new string('n', length - 7);

    private static byte[] TarOfLongNames(int members, int length)
    {
        var tar = new RawTar();
        for (var i = 0; i < members; i++)
            tar.Pax(("path", NameOf(i, length))).File("x", []);
        return tar.ToArray();
    }

    [Fact]
    public void LinkTargetsThatNothingCanFollowAreNotKept()
    {
        // The attack: 4,096 links, each with a PAX record of almost 1 MiB for the target, were kept as text of 2 MiB each: 8 GiB
        // out of a gzip file of 21 MB. The record is 60 KiB and the links are 128 here, and the old reader keeps 15 MiB.
        var limits = ImageArchiveLimits.Default with { MaxExtensionRecordBytes = 64 * 1024 };
        var target = new string('a', 60 * 1024);
        var tar = new RawTar();
        for (var i = 0; i < 128; i++)
            tar.Pax(("linkpath", target)).Symlink($"link{i}", "");

        var scan = Scan(tar.ToArray(), limits);

        Assert.Equal(128, scan.Members.Count);
        Assert.All(scan.Members, member => Assert.Null(member.LinkName));
        Assert.True(ScanMemory.Retained(scan) < mib, $"{ScanMemory.Retained(scan) / mib} MiB are kept for the targets of 128 links.");
    }

    [Theory]
    [InlineData(4095, true)]
    [InlineData(4096, true)]
    [InlineData(4097, false)]
    public void ALinkTargetIsKeptUpToTheLimitAndNotBeyondIt(int length, bool kept)
    {
        var tar = new RawTar().Pax(("linkpath", new string('a', length))).Symlink("link", "").ToArray();

        var link = Assert.Single(Scan(tar).Members);

        Assert.Equal(kept ? new string('a', length) : null, link.LinkName);
    }

    [Fact]
    public void TheLimitOnALinkTargetIsTheOneThatTheTestsCanLower()
    {
        var tar = new RawTar().Symlink("link", "01234567890").ToArray();

        Assert.Equal("01234567890", Assert.Single(Scan(tar, ImageArchiveLimits.Default with { MaxLinkTargetBytes = 11 }).Members).LinkName);
        Assert.Null(Assert.Single(Scan(tar, ImageArchiveLimits.Default with { MaxLinkTargetBytes = 10 }).Members).LinkName);
    }

    [Fact]
    public void ALayerThatFailsKeepsItsReasonAndNotTheExceptionWithItsStackTrace()
    {
        // A damaged layer is not an error of the archive until a manifest names it, so the reason is kept for each such member.
        var model = ImageArchiveBuilder.DockerBlobs(new TinyImage());
        var layer = TestArchive.Gzip([1, 2, 3]);
        model.Members.Add(Member.File("blobs/sha256/" + TestArchive.Sha256(layer), layer));

        var scan = Scan(model.ToTar());

        var failed = Assert.Single(scan.Members, member => member.LayerFailure is not null);
        Assert.Equal(ImageArchiveRefusal.NotAnArchive, failed.LayerFailure!.Reason);
        Assert.IsType<ImageArchiveRefusalInfo>(failed.LayerFailure);
    }

    [Theory]
    [InlineData(1024, true)]
    [InlineData(1025, false)]
    public void TheNamesAndLinksOfMembersAreKeptUpTo8MiBTogether(int members, bool accepted)
    {
        // Names of 4,096 characters, the longest that is safe, and 1,024 of them are 8 MiB.
        var tar = TarOfLongNames(members, 4096);

        if (accepted)
        {
            var scan = Scan(tar);
            Assert.Equal(members, scan.Members.Count);
            Assert.Equal(ImageArchiveLimits.Default.MaxMemberTextBytes, scan.Members.Sum(member => 2L * member.Name.Length));
        }
        else
        {
            var refusal = Assert.Throws<ImageArchiveRefusedException>(() => Scan(tar));
            Assert.Equal((ImageArchiveRefusal.MemberTextTooLarge, "8388608"), (refusal.Reason, refusal.Detail));
        }
    }

    [Fact]
    public void ALinkTargetCountsAgainstTheSameTotalAsTheNames()
    {
        var limits = ImageArchiveLimits.Default with { MaxMemberTextBytes = 2 * ("link".Length + 1000) };
        var fits = new RawTar().Pax(("linkpath", new string('a', 1000))).Symlink("link", "").ToArray();
        var tooMuch = new RawTar().Pax(("linkpath", new string('a', 1001))).Symlink("link", "").ToArray();

        Assert.Equal(1000, Assert.Single(Scan(fits, limits).Members).LinkName!.Length);
        Assert.Equal(ImageArchiveRefusal.MemberTextTooLarge, Assert.Throws<ImageArchiveRefusedException>(() => Scan(tooMuch, limits)).Reason);
    }

    [Fact]
    public void TheWorstCaseOfACheckIsBelow64MiBForTheProductLimits()
    {
        var limits = ImageArchiveLimits.Default;

        // What stays until the check is over: a record for each member, the texts, and the JSON documents.
        var kept = limits.MaxOuterMembers * ScanMemory.BytesPerMember + limits.MaxMemberTextBytes + limits.MaxJsonBufferBytes;
        Assert.Equal(20 * mib, kept);

        // While layers are read: the extension records of one entry and their copies (8 times the limit of a record), the
        // decoded name (2 times), the entry of the outer reader that waits (2 times), and the buffers of gzip.
        var record = (long)limits.MaxExtensionRecordBytes;
        var reading = kept + (8 + 2 + 2) * record + 1 * mib;

        // While the manifest is resolved: the parser keeps 12 bytes for each token of a document, and a token takes two bytes at
        // the least, in an array that is rented in steps of powers of two. Three documents are open at once, and the check for
        // repeated names holds a set of the names of one document: 60 bytes for each name of 6 bytes at the least.
        var database = (long)System.Numerics.BitOperations.RoundUpToPowerOf2((ulong)(12 * (limits.MaxJsonBytes / 2 + 1)));
        var names = limits.MaxJsonBytes / 6 * 60L;
        var resolving = kept + 3 * database + names;

        var worst = Math.Max(reading, resolving);
        Assert.True(worst < 64 * mib, $"The worst case of a check is {worst / (double)mib:F1} MiB.");
    }

    [Fact]
    public void AnArchiveWithAsManyJsonDocumentsAsTheBudgetAllowsKeepsThemAndSkipsTheRest()
    {
        // Eight documents of 1 MiB are the 8 MiB. The ninth is not kept; it is only an error when a manifest needs it.
        var limits = ImageArchiveLimits.Default;
        var document = TestArchive.Utf8("[" + new string('0', (int)limits.MaxJsonBytes - 2) + "]");
        var tar = new RawTar();
        for (var i = 0; i < 9; i++)
            tar.File($"doc{i}.json", document);

        var scan = Scan(tar.ToArray());

        Assert.Equal(8, scan.Members.Count(member => member.Json is not null));
        Assert.True(scan.Members[^1].JsonSkipped);
        Assert.Equal(limits.MaxJsonBufferBytes, scan.Members.Sum(member => (long)(member.Json?.Length ?? 0)));
    }
}

[CollectionDefinition("Memory", DisableParallelization = true)]
public sealed class HeapMeasurements;

/// <summary>
/// The figures that the worst case uses, against the memory that a scan really keeps. The tests read the managed heap, so no
/// other test may run next to them.
/// </summary>
[Collection("Memory")]
public sealed class ImageArchiveMemoryCalibrationTests
{
    private static long Settled()
    {
        for (var i = 0; i < 3; i++)
        {
            GC.Collect(2, GCCollectionMode.Forced, true, true);
            GC.WaitForPendingFinalizers();
        }
        return GC.GetTotalMemory(true);
    }

    // A method of its own, so that nothing of the scan is held by the caller.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static ArchiveScan ScanOf(byte[] tar)
    {
        using var stream = new MemoryStream(tar);
        return new ImageArchiveScanner(ImageArchiveLimits.Default, null, CancellationToken.None).Scan(stream);
    }

    [Theory]
    [InlineData(100, 1500)]
    [InlineData(4096, 1000)]
    public void AMemberKeepsLessThanTheWorstCaseCountsFor(int nameLength, int members)
    {
        var tar = new RawTar();
        for (var i = 0; i < members; i++)
        {
            var name = "d/" + i.ToString("D5", System.Globalization.CultureInfo.InvariantCulture) + new string('n', nameLength - 7);
            tar.Pax(("path", name)).File("x", []);
        }
        var bytes = tar.ToArray();
        tar = null!;
        var firstName = "d/00000" + new string('n', nameLength - 7);

        // Tests that ran before can still free memory between the two readings of one measurement, so the middle one of three counts.
        double[] measured = [Kept(), Kept(), Kept()];
        Array.Sort(measured);
        var perMember = measured[1];
        Assert.True(
            perMember <= ScanMemory.BytesPerMember + ScanMemory.OfString(firstName),
            $"A member with a name of {nameLength} characters keeps {perMember:F0} bytes; the worst case counts " +
            $"{ScanMemory.BytesPerMember + ScanMemory.OfString(firstName)}.");
        // Short names add up to a third of a megabyte, which drowns in what the tests before this one still free.
        if (nameLength > 1000)
            Assert.True(perMember >= ScanMemory.OfString(firstName), "The count of the name is too high: it is not what is kept.");

        double Kept()
        {
            var without = Settled();
            var scan = ScanOf(bytes);
            var with = Settled();
            Assert.Equal(firstName, scan.Members[0].Name);
            GC.KeepAlive(scan);
            return (with - without) / (double)members;
        }
    }
}

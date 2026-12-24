using PodWin.Core.Archives;

namespace PodWin.Core.Tests;

/// <summary>
/// Archives that were damaged at random places, in every layout, packed and not. The reader has to end with a named refusal or
/// write an archive, and nothing else may come out of it: no index out of range, no bad cast, no hang. The seeds are fixed, so
/// a failure can be repeated.
/// </summary>
public sealed class ImageArchiveMutationTests
{
    private const int seeds = 10;
    private static readonly TinyImage image = new();

    private static readonly (string Name, Func<byte[], Random, byte[]> Apply)[] mutations =
    [
        ("flip-one-byte", (bytes, random) => Flip(bytes, random, 1)),
        ("flip-four-bytes", (bytes, random) => Flip(bytes, random, 4)),
        ("fill-a-window-with-ones", (bytes, random) => Fill(bytes, random, 0xFF)),
        ("fill-a-window-with-zeros", (bytes, random) => Fill(bytes, random, 0x00)),
        ("fill-a-window-with-digits", (bytes, random) => Fill(bytes, random, (byte)'7')),
        ("cut-anywhere", (bytes, random) => bytes[..random.Next(bytes.Length)]),
        ("repeat-a-block", RepeatBlock),
        ("drop-a-block", DropBlock),
        ("append-random-bytes", (bytes, random) => [.. bytes, .. RandomBytes(random, 1 + random.Next(2000))]),
        ("append-empty-blocks", (bytes, random) => [.. bytes, .. new byte[512 * (1 + random.Next(20))]])
    ];

    public static TheoryData<string> Layouts => ArchiveLayouts.Names();

    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task DamagedArchivesEndInANamedRefusalOrAreWrittenTheSameWayTwice(string layout) =>
        await Task.Run(() => Run(layout)).WaitAsync(TimeSpan.FromMinutes(3));

    private static void Run(string layout)
    {
        var tar = ArchiveLayouts.Model(layout, image).ToTar();
        var packed = ArchiveLayouts.IsGzip(layout) ? TestArchive.Gzip(tar) : tar;
        var layoutNumber = ArchiveLayouts.All.ToList().IndexOf(layout);
        var refused = new HashSet<ImageArchiveRefusal>();
        var accepted = 0;
        for (var seed = 0; seed < seeds; seed++)
        {
            for (var index = 0; index < mutations.Length; index++)
            {
                var (name, apply) = mutations[index];
                var random = new Random(1000 * layoutNumber + 10 * seed + index);
                // The tar is damaged and then packed, so that the damage also reaches the reader behind the gzip decoder.
                var variants = ArchiveLayouts.IsGzip(layout)
                    ? new[] { ("tar", TestArchive.Gzip(apply(tar, random))), ("file", apply(packed, new Random(random.Next()))) }
                    : [("file", apply(tar, random))];
                foreach (var (where, bytes) in variants)
                {
                    try
                    {
                        var first = ArchiveRun.Output(bytes);
                        Assert.True(first.AsSpan().SequenceEqual(ArchiveRun.Output(bytes)), "The output is not repeatable.");
                        accepted++;
                    }
                    catch (ImageArchiveRefusedException exception)
                    {
                        refused.Add(exception.Reason);
                    }
                    catch (Exception exception) when (exception is not Xunit.Sdk.XunitException)
                    {
                        throw new Xunit.Sdk.XunitException($"{layout}, seed {seed}, {name} in the {where}: {exception}");
                    }
                }
            }
        }

        // The damage is neither always harmless nor always fatal, or this would test nothing.
        Assert.True(refused.Count >= 4, $"{layout}: only {refused.Count} kinds of refusal came out of the damage.");
        Assert.True(accepted > 0, $"{layout}: no damaged archive was still good, so the damage hits only what is checked.");
    }

    private static byte[] Flip(byte[] bytes, Random random, int count)
    {
        var copy = bytes.ToArray();
        for (var i = 0; i < count && copy.Length > 0; i++)
            copy[random.Next(copy.Length)] ^= (byte)(1 + random.Next(255));
        return copy;
    }

    private static byte[] Fill(byte[] bytes, Random random, byte value)
    {
        var copy = bytes.ToArray();
        if (copy.Length == 0)
            return copy;
        var start = random.Next(copy.Length);
        copy.AsSpan(start, Math.Min(1 + random.Next(16), copy.Length - start)).Fill(value);
        return copy;
    }

    private static byte[] RepeatBlock(byte[] bytes, Random random)
    {
        var block = random.Next(Math.Max(1, bytes.Length / 512));
        var start = Math.Min(block * 512, bytes.Length);
        var length = Math.Min(512, bytes.Length - start);
        return [.. bytes.AsSpan(0, start + length), .. bytes.AsSpan(start, length), .. bytes.AsSpan(start + length)];
    }

    private static byte[] DropBlock(byte[] bytes, Random random)
    {
        var block = random.Next(Math.Max(1, bytes.Length / 512));
        var start = Math.Min(block * 512, bytes.Length);
        var length = Math.Min(512, bytes.Length - start);
        return [.. bytes.AsSpan(0, start), .. bytes.AsSpan(start + length)];
    }

    private static byte[] RandomBytes(Random random, int length)
    {
        var bytes = new byte[length];
        random.NextBytes(bytes);
        return bytes;
    }
}

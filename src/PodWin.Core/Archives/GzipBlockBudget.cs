namespace PodWin.Core.Archives;

/// <summary>
/// What all the gzip streams of one pass over an archive have done together: how many blocks they decoded, and how many bytes
/// they gave out. A block costs the work of its header, and a block of dynamic codes also the work of its tables, however little
/// it gives out. A block can be a few bits long and give out nothing, so without a bound a file could keep a check busy for as
/// long as it lasts. The first blocks are free, and after that each block has to bring its share of the output that came before
/// it, from any stream of the pass. One of these is made for each pass and handed to every stream in it: the outer gzip file
/// and every layer. A count for each stream would give every stream of a file with thousands of them an allowance of its own.
/// </summary>
internal sealed class GzipBlockBudget(ImageArchiveLimits limits)
{
    private long blocks;
    private long output;

    /// <summary>A stream gave out bytes. They are credit for the blocks that come after them, in this stream and in the next.</summary>
    public void AddOutput(long bytes) => output += bytes;

    /// <summary>
    /// A block of any kind starts. <paramref name="pending"/> is what the calling stream has decoded and not told yet, which is
    /// output too.
    /// </summary>
    /// <exception cref="ImageArchiveRefusedException">The blocks over the allowance brought less output than they must.</exception>
    public void CountBlock(long pending)
    {
        var excess = ++blocks - limits.GzipBlockAllowance;
        if (excess > 0 && output + pending < excess * limits.GzipBytesPerBlock)
            throw new ImageArchiveRefusedException(ImageArchiveRefusal.GzipDamaged, detail: "blocks");
    }
}

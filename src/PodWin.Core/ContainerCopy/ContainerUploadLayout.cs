namespace PodWin.Core.ContainerCopy;

/// <summary>
/// Where each file lies in the TAR of a copy into a container. The writer records it while it writes, and so a number of
/// bytes that WSLc has taken says how much file data and how many files that is, and which file WSLc can have cut off. The
/// files are in the order of the TAR and never overlap, so a position is found by halving, and the memory is one small record
/// for each file, at most 100,000 of them.
/// </summary>
internal sealed class ContainerUploadLayout
{
    private readonly List<LaidOutFile> files = [];

    /// <summary>The length of the whole TAR, once the writer has finished.</summary>
    public long Length { get; private set; }

    /// <summary>The bytes of file data in the TAR, all files together.</summary>
    public long DataBytes { get; private set; }

    /// <summary>Records a file that is about to be written: where its header starts, where its data starts, and how long the data is.</summary>
    public void AddFile(string name, long headerStart, long dataStart, long size)
    {
        files.Add(new LaidOutFile(name, headerStart, dataStart, size, DataBytes));
        DataBytes += size;
    }

    public void Complete(long length) => Length = length;

    /// <summary>
    /// What a copy has done when WSLc has taken this many bytes of the TAR: the bytes of file data, the files whose data is
    /// all there, and the total that the plan knew.
    /// </summary>
    public ContainerCopyProgress ProgressAt(long taken, long totalBytes)
    {
        var complete = CountWhere(file => file.DataStart + file.Size <= taken);
        var bytes = complete == files.Count
            ? DataBytes
            : files[complete].DataBefore + Math.Clamp(taken - files[complete].DataStart, 0, files[complete].Size);
        return new ContainerCopyProgress(bytes, complete, totalBytes);
    }

    /// <summary>
    /// The name of the file with data whose header was at least partly taken and whose end, with its padding, was not, or null.
    /// The container replaces a file when it reads its header and keeps what arrived of it, so this is the file that can be cut
    /// off. A file without data can't be, and is never named.
    /// </summary>
    public string? UnfinishedAt(long taken)
    {
        var started = CountWhere(file => file.HeaderStart < taken);
        if (started == 0)
            return null;
        // Only the last file that was started can be unfinished: the ones before it were taken whole.
        var last = files[started - 1];
        return last.Size > 0 && taken < last.DataEnd ? last.Name : null;
    }

    // The number of files from the start of the list for which the condition holds. It holds for the first ones and then never.
    private int CountWhere(Func<LaidOutFile, bool> holds)
    {
        int low = 0, high = files.Count;
        while (low < high)
        {
            var middle = low + (high - low) / 2;
            if (holds(files[middle]))
                low = middle + 1;
            else
                high = middle;
        }
        return low;
    }

    private readonly record struct LaidOutFile(string Name, long HeaderStart, long DataStart, long Size, long DataBefore)
    {
        /// <summary>Where the data ends and the padding that fills its last block begins.</summary>
        public long DataEnd => DataStart + Size + TarHeaderWriter.PaddingFor(Size);
    }
}

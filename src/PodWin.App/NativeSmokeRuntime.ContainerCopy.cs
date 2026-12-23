using System.Globalization;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using PodWin.Core;
using PodWin.Core.ContainerCopy;
using PodWin.Presentation;

namespace PodWin.App;

// The container-copy scenario. A synthetic owned session lists one container. Its fake wslc streams TARs that the
// scenario chooses by the path in the container, and records what it received. Everything else is real: the folders,
// files, staging, marks, renames, plans and cleanup of PodWin's own copy code run against the folder that the harness
// created. The harness names the next folder or source in next-target.txt and next-source.txt, because a UI Automation
// script can't drive the pickers of Windows.
internal sealed partial class NativeSmokeRuntime
{
    internal const string ContainerCopyArgument = "--native-smoke-container-copy";
    internal const string CopyRootArgumentPrefix = "--native-smoke-copy-root=";
    internal const string CopyContainerName = "smoke-files";

    internal static string CopyContainerId { get; } = new('c', 64);

    internal bool IsContainerCopy => copyRoot is not null;

    private static string CopyContainerList() => new JsonObject
    {
        ["ID"] = CopyContainerId, ["Names"] = CopyContainerName, ["Image"] = "smoke:latest",
        ["State"] = "running", ["Status"] = "Up", ["Ports"] = ""
    }.ToJsonString();

    internal void RecordCopyFolderOpened() => Record("copy:open-folder");

    internal IContainerCopyPicker CreateContainerCopyPicker() => new CopyPicker(copyRoot);

    [SupportedOSPlatform("windows")]
    internal IContainerFileCopier CreateContainerFileCopier()
    {
        var root = copyRoot;
        var disk = new ContainerCopyDisk
        {
            // A folder named full has no room, the staging folder of a folder named locked can't be removed, and the
            // drive of a folder named nomarks can't keep the mark of the web, as an exFAT drive can't.
            FreeBytes = path => IsInTargets(root, path, "full") ? 4L << 20 : ContainerCopyDisk.Real.FreeBytes(path),
            CanMarkFilesIn = path => !IsInTargets(root, path, "nomarks"),
            BeforeRemoveFolder = path =>
            {
                if (IsInTargets(root, path, "locked"))
                    throw new IOException("Synthetic: the temporary folder is locked.");
            }
        };
        return new WindowsContainerFileCopier(new CopyProcess(this, root), disk);
    }

    private static bool IsInTargets(string? root, string path, string name)
    {
        if (root is null)
            return false;
        var folder = Path.TrimEndingDirectorySeparator(Path.Combine(root, "targets", name));
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        return full.Equals(folder, StringComparison.OrdinalIgnoreCase) ||
            full.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class CopyPicker(string? root) : IContainerCopyPicker
    {
        public Task<string?> PickTargetFolderAsync(CancellationToken cancellationToken) =>
            Task.FromResult(Choose("targets", "next-target.txt", "out"));

        public Task<string?> PickSourceFileAsync(CancellationToken cancellationToken) =>
            Task.FromResult(Choose("src", "next-source.txt", "notes.txt"));

        public Task<string?> PickSourceFolderAsync(CancellationToken cancellationToken) =>
            Task.FromResult(Choose("src", "next-source.txt", "tree"));

        // The name is read from the file that the harness wrote and is only ever a place under the folder of the scenario.
        private string? Choose(string area, string choiceFile, string fallback)
        {
            if (root is null)
                return null;
            var choicePath = Path.Combine(root, choiceFile);
            var name = File.Exists(choicePath) ? File.ReadAllText(choicePath).Trim() : fallback;
            var areaRoot = Path.GetFullPath(Path.Combine(root, area));
            var chosen = Path.GetFullPath(Path.Combine(areaRoot, name));
            if (name.Length == 0 || Path.IsPathRooted(name) ||
                !chosen.StartsWith(areaRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The native smoke picker rejected a name outside the scenario folder.");
            return chosen;
        }
    }

    // Stands in for wslc. It accepts exactly the two argument lists that PodWin builds for the synthetic owned session.
    private sealed class CopyProcess(NativeSmokeRuntime fixture, string? root) : IContainerCopyProcess
    {
        private const int chunkBytes = 64 * 1024;
        private int received;

        public async Task<ContainerCopyProcessResult> RunAsync(
            IReadOnlyList<string> arguments, ContainerCopyStreams streams, CancellationToken cancellationToken)
        {
            var prefix = CopyContainerId + ":";
            if (root is null || arguments.Count != 6 || arguments[0] != "--session" || arguments[1] != "PodWin" ||
                arguments[2] != "container" || arguments[3] != "cp")
                throw new InvalidOperationException("The native smoke runtime rejected an unexpected copy command.");
            if (arguments[4].StartsWith(prefix, StringComparison.Ordinal) && arguments[5] == "-" &&
                streams.ReadOutput is { } read)
                return await FromContainerAsync(arguments[4][prefix.Length..], read, cancellationToken);
            if (arguments[4] == "-" && arguments[5].StartsWith(prefix, StringComparison.Ordinal) &&
                streams.WriteInput is { } write)
                return await ToContainerAsync(arguments[5][prefix.Length..], write, cancellationToken);
            throw new InvalidOperationException("The native smoke runtime rejected an unexpected copy command.");
        }

        private async Task<ContainerCopyProcessResult> FromContainerAsync(
            string path, Func<Stream, CancellationToken, Task> read, CancellationToken cancellationToken)
        {
            fixture.Record("copy:from");
            var (parts, delay) = Archive(path);
            if (parts is null)
                return new ContainerCopyProcessResult(1, ContainerCopyProcessFailure.PathNotFound);
            var channel = Channel.CreateUnbounded<byte[]>();
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var producer = Task.Run(async () =>
            {
                try
                {
                    foreach (var part in parts)
                    {
                        await channel.Writer.WriteAsync(part, stop.Token);
                        if (delay > TimeSpan.Zero)
                            await Task.Delay(delay, stop.Token);
                    }
                    channel.Writer.TryComplete();
                }
                catch (OperationCanceledException)
                {
                    channel.Writer.TryComplete();
                }
            }, CancellationToken.None);
            try
            {
                await using var output = new ChannelReadStream(channel.Reader);
                await read(output, cancellationToken);
                fixture.Record("copy:from-end");
                return new ContainerCopyProcessResult(0);
            }
            catch (OperationCanceledException)
            {
                fixture.Record("copy:from-canceled");
                throw;
            }
            finally
            {
                await stop.CancelAsync();
                await producer;
            }
        }

        // The TAR for a path of the container, in the parts that the fake sends, or null when the container has nothing there.
        private static (byte[][]? Parts, TimeSpan Delay) Archive(string path)
        {
            switch (path)
            {
                case "/data/report.txt":
                    return ([Tar.File("report.txt", "hello from the container\n"u8.ToArray()), Tar.End()], TimeSpan.Zero);
                case "/data/tree":
                    return ([
                        Tar.Folder("tree/"), Tar.File("tree/a.txt", "aaa"u8.ToArray()), Tar.Folder("tree/sub/"),
                        Tar.File("tree/sub/b.txt", "bb"u8.ToArray()), Tar.End()], TimeSpan.Zero);
                case "/data/slow.bin":
                    var content = new byte[4 * 1024 * 1024];
                    var parts = new List<byte[]> { Tar.Header("slow.bin", '0', content.Length, "") };
                    for (var offset = 0; offset < content.Length; offset += chunkBytes)
                        parts.Add(content[offset..(offset + chunkBytes)]);
                    parts.Add(Tar.End());
                    return (parts.ToArray(), TimeSpan.FromMilliseconds(100));
                case "/data/hostile":
                    return ([Tar.Folder("hostile/"), Tar.Header("hostile/link", '2', 0, "../../outside.txt"), Tar.End()],
                        TimeSpan.Zero);
                case "/data/big.bin":
                    // Declares 200 MiB and sends none of it. A limit of 100 MB refuses it at the header.
                    return ([Tar.Header("big.bin", '0', 200L * 1024 * 1024, ""), Tar.End()], TimeSpan.Zero);
                default:
                    return (null, TimeSpan.Zero);
            }
        }

        private async Task<ContainerCopyProcessResult> ToContainerAsync(
            string folder, Func<Stream, CancellationToken, Task> write, CancellationToken cancellationToken)
        {
            fixture.Record("copy:to");
            if (folder == "/missing")
                return new ContainerCopyProcessResult(1, ContainerCopyProcessFailure.PathNotFound);
            await using var sink = new ReceivingStream(folder == "/slow" ? TimeSpan.FromMilliseconds(50) : TimeSpan.Zero);
            try
            {
                await write(sink, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                fixture.Record("copy:to-canceled");
                throw;
            }
            var manifestFolder = Path.Combine(root!, "received");
            Directory.CreateDirectory(manifestFolder);
            File.WriteAllText(
                Path.Combine(manifestFolder, (++received).ToString(CultureInfo.InvariantCulture) + ".txt"),
                "folder " + folder + "\n" + Tar.Describe(sink.ToArray()), new UTF8Encoding(false));
            fixture.Record("copy:to-end");
            return new ContainerCopyProcessResult(0);
        }
    }

    private static class Tar
    {
        public static byte[] File(string name, byte[] content) => Entry(name, '0', content, "");

        public static byte[] Folder(string name) => Header(name, '5', 0, "");

        public static byte[] End() => new byte[1024];

        public static byte[] Entry(string name, char type, byte[] content, string link)
        {
            var padded = new byte[(content.Length + 511) / 512 * 512];
            content.CopyTo(padded, 0);
            return [.. Header(name, type, content.Length, link), .. padded];
        }

        public static byte[] Header(string name, char type, long size, string link)
        {
            var header = new byte[512];
            Put(header, 0, 100, name);
            Octal(header, 100, 8, type == '5' ? 493 : 420);
            Octal(header, 108, 8, 0);
            Octal(header, 116, 8, 0);
            Octal(header, 124, 12, size);
            Octal(header, 136, 12, 1_700_000_000);
            header.AsSpan(148, 8).Fill((byte)' ');
            header[156] = (byte)type;
            Put(header, 157, 100, link);
            Put(header, 257, 6, "ustar");
            Put(header, 263, 2, "00");
            Put(header, 265, 32, "root");
            Put(header, 297, 32, "root");
            long sum = 0;
            foreach (var value in header)
                sum += value;
            Put(header, 148, 6, Convert.ToString(sum, 8).PadLeft(6, '0'));
            header[154] = 0;
            header[155] = (byte)' ';
            return header;
        }

        // One line for each entry that a copy to the container sent: its type, its name and its size.
        public static string Describe(byte[] archive)
        {
            var lines = new StringBuilder();
            string? longName = null;
            for (var offset = 0; offset + 512 <= archive.Length;)
            {
                var header = archive.AsSpan(offset, 512);
                if (!header.ContainsAnyExcept((byte)0))
                    break;
                var name = Text(header[..100]);
                var prefix = Text(header[345..500]);
                if (prefix.Length > 0)
                    name = prefix + "/" + name;
                var type = (char)header[156];
                var size = Convert.ToInt64(Text(header[124..136]).Trim(), 8);
                offset += 512;
                if (type == 'x')
                {
                    foreach (var record in Encoding.UTF8.GetString(archive.AsSpan(offset, (int)size)).Split('\n'))
                        if (record.IndexOf(" path=", StringComparison.Ordinal) is var at and >= 0)
                            longName = record[(at + 6)..];
                }
                else
                {
                    lines.Append(type == '5' ? 'D' : 'F').Append(' ').Append((longName ?? name).TrimEnd('/'));
                    if (type != '5')
                        lines.Append(' ').Append(size.ToString(CultureInfo.InvariantCulture));
                    lines.Append('\n');
                    longName = null;
                }
                offset += (int)((size + 511) / 512 * 512);
            }
            return lines.ToString();
        }

        private static string Text(ReadOnlySpan<byte> field)
        {
            var end = field.IndexOf((byte)0);
            return Encoding.UTF8.GetString(end >= 0 ? field[..end] : field);
        }

        private static void Put(byte[] target, int offset, int width, string value) =>
            Encoding.UTF8.GetBytes(value).AsSpan(0, Math.Min(width, Encoding.UTF8.GetByteCount(value)))
                .CopyTo(target.AsSpan(offset, width));

        private static void Octal(byte[] target, int offset, int width, long value)
        {
            Put(target, offset, width, Convert.ToString(value, 8).PadLeft(width - 1, '0'));
            target[offset + width - 1] = 0;
        }
    }

    // What PodWin reads from the process: the parts that the fake sends, one after the other. A read ends with the token.
    private sealed class ChannelReadStream(ChannelReader<byte[]> reader) : Stream
    {
        private byte[] current = [];
        private int position;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) =>
            ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            while (position >= current.Length)
            {
                if (!await reader.WaitToReadAsync(cancellationToken))
                    return 0;
                if (reader.TryRead(out var next))
                    (current, position) = (next, 0);
            }
            var count = Math.Min(buffer.Length, current.Length - position);
            current.AsMemory(position, count).CopyTo(buffer);
            position += count;
            return count;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    // What PodWin writes to the process. A slow sink lets a person press Cancel in the middle of a copy.
    private sealed class ReceivingStream(TimeSpan delay) : Stream
    {
        private readonly MemoryStream received = new();

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => received.Length;
        public override long Position
        {
            get => received.Position;
            set => throw new NotSupportedException();
        }

        public byte[] ToArray() => received.ToArray();

        public override void Write(byte[] buffer, int offset, int count) => received.Write(buffer, offset, count);

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (delay > TimeSpan.Zero)
                await Task.Delay(delay, cancellationToken);
            received.Write(buffer.Span);
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                received.Dispose();
            base.Dispose(disposing);
        }
    }
}

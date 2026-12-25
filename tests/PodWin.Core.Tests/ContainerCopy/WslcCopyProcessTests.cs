using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;
using PodWin.Core.ContainerCopy;

namespace PodWin.Core.Tests;

/// <summary>Runs the copy process against harmless PowerShell children. Nothing here starts WSLc.</summary>
[SupportedOSPlatform("windows")]
public sealed class WslcCopyProcessTests
{
    private static string PowerShell => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe");

    private static string[] Script(string script) => ["-NoLogo", "-NoProfile", "-NonInteractive", "-Command", script];

    private static byte[] Pattern(int length) => Enumerable.Range(0, length).Select(index => (byte)(index % 256)).ToArray();

    private static byte[] RandomBytes(int length)
    {
        var bytes = new byte[length];
        new Random(20_260_101).NextBytes(bytes);
        return bytes;
    }

    private static async Task<byte[]> ReadAllAsync(Stream stream, CancellationToken token)
    {
        using var all = new MemoryStream();
        await stream.CopyToAsync(all, token);
        return all.ToArray();
    }

    private static async Task AssertGoneAsync(int processId)
    {
        // The kill that the cancel starts records the process id before it kills, so 0 means that nothing was killed.
        Assert.NotEqual(0, processId);
        for (var attempt = 0; attempt < 100; attempt++)
        {
            try
            {
                using var process = Process.GetProcessById(processId);
                if (process.HasExited)
                    return;
            }
            catch (ArgumentException)
            {
                return;
            }
            await Task.Delay(100);
        }
        Assert.Fail($"The child process {processId} is still running.");
    }

    // A complete file with a synchronous handle that stands at its start: what PodWin gives WSLc for a copy into a container.
    private sealed class InputFile : IDisposable
    {
        private readonly CopyTestFolder folder = new();

        public InputFile(byte[] data)
        {
            Path = folder.Combine("input.tar");
            File.WriteAllBytes(Path, data);
            Handle = File.OpenHandle(Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            Length = data.Length;
        }

        public string Path { get; }

        public SafeFileHandle Handle { get; }

        public long Length { get; }

        /// <summary>What the process told as the bytes that it had taken, in order.</summary>
        public ConcurrentQueue<long> Taken { get; } = new();

        public ContainerCopyInput AsInput(Action<long>? also = null) => new(Handle, Length, taken =>
        {
            Taken.Enqueue(taken);
            also?.Invoke(taken);
        });

        public string Combine(string name) => folder.Combine(name);

        public void Dispose()
        {
            Handle.Dispose();
            folder.Dispose();
        }
    }

    // What WSLc does at tag 3.1.0 (CopyStdinToContainer): it asks Windows for the size of its standard input, and it takes that
    // many bytes. For a pipe that size is whatever happens to wait in the pipe. The count and the hash go to a file.
    private static string MeasuresItsInput(string resultFile) => $$"""
        Add-Type -MemberDefinition '[DllImport("kernel32.dll")] public static extern IntPtr GetStdHandle(int handle); [DllImport("kernel32.dll", SetLastError = true)] public static extern bool GetFileSizeEx(IntPtr handle, out long size);' -Name Native -Namespace PodWinTest
        $size = 0L
        [void][PodWinTest.Native]::GetFileSizeEx([PodWinTest.Native]::GetStdHandle(-10), [ref] $size)
        $in = [Console]::OpenStandardInput()
        $buffer = New-Object byte[] $size
        $count = 0
        while ($count -lt $size) { $read = $in.Read($buffer, $count, $size - $count); if ($read -le 0) { break }; $count += $read }
        $hash = [BitConverter]::ToString([Security.Cryptography.SHA256]::Create().ComputeHash($buffer, 0, $count)).Replace('-', '')
        [IO.File]::WriteAllText('{{resultFile}}', "$count $hash")
        """;

    // Takes exactly this many bytes of its input, says so in a file, and then does what the tail says.
    private static string TakesPartOfItsInput(int count, string readyFile, string tail) => $$"""
        $in = [Console]::OpenStandardInput()
        $buffer = New-Object byte[] {{count}}
        $taken = 0
        while ($taken -lt {{count}}) { $read = $in.Read($buffer, $taken, {{count}} - $taken); if ($read -le 0) { break }; $taken += $read }
        [IO.File]::WriteAllText('{{readyFile}}', [string]$PID)
        {{tail}}
        """;

    private static async Task WaitForFileAsync(string path)
    {
        var deadline = DateTime.UtcNow.AddSeconds(60);
        while (!File.Exists(path))
        {
            Assert.True(DateTime.UtcNow < deadline, "The child process never said that it was ready.");
            await Task.Delay(20);
        }
    }

    // The process of a copy, with the id of the child that its cancel or its cleanup killed.
    private sealed class KillRecord
    {
        public int ProcessId { get; set; }
    }

    private static WslcCopyProcess CopyProcess(KillRecord record, TimeSpan? exitTimeout = null) => new(PowerShell, exitTimeout)
    {
        KillProcessTree = process =>
        {
            record.ProcessId = process.Id;
            process.Kill(entireProcessTree: true);
        }
    };

    [Fact]
    public async Task StandardOutputPassesThroughAsExactBytesIncludingLineEndingsAndEndOfFileMarks()
    {
        byte[]? received = null;

        var result = await new WslcCopyProcess(PowerShell).RunAsync(
            Script("""
                $o = [Console]::OpenStandardOutput()
                $b = New-Object byte[] 4096
                for ($i = 0; $i -lt 4096; $i++) { $b[$i] = $i % 256 }
                $o.Write($b, 0, 4096)
                $o.Flush()
                """),
            new ContainerCopyStreams(ReadOutput: async (stream, token) => received = await ReadAllAsync(stream, token)),
            CancellationToken.None);

        Assert.Equal(new ContainerCopyProcessResult(0), result);
        Assert.Equal(Pattern(4096), received);
    }

    [Theory]
    [InlineData("Error code: ERROR_PATH_NOT_FOUND", 1, ContainerCopyProcessFailure.PathNotFound)]
    [InlineData("failed: 0x80070003 (path)", 1, ContainerCopyProcessFailure.PathNotFound)]
    [InlineData("Error code: WSLC_E_CONTAINER_NOT_FOUND", 1, ContainerCopyProcessFailure.ContainerNotFound)]
    [InlineData("Error code: WSLC_E_CONTAINER_DELETED", 1, ContainerCopyProcessFailure.ContainerNotFound)]
    [InlineData("Error code: MY_ERROR_PATH_NOT_FOUND_X", 1, ContainerCopyProcessFailure.Other)]
    [InlineData("something else went wrong", 3, ContainerCopyProcessFailure.Other)]
    [InlineData("", 1, ContainerCopyProcessFailure.Other)]
    [InlineData("Error code: ERROR_PATH_NOT_FOUND", 0, ContainerCopyProcessFailure.None)]
    public async Task TheExitCodeAndTheFixedErrorNamesInStandardErrorAreReported(
        string errorText, int exitCode, ContainerCopyProcessFailure failure)
    {
        var result = await new WslcCopyProcess(PowerShell).RunAsync(
            Script($"[Console]::Error.Write('{errorText}'); exit {exitCode}"),
            new ContainerCopyStreams(ReadOutput: (stream, token) => ReadAllAsync(stream, token)),
            CancellationToken.None);

        Assert.Equal(new ContainerCopyProcessResult(exitCode, failure), result);
    }

    [Fact]
    public async Task ALargeStandardErrorDoesNotBlockTheProcessAndIsNotKept()
    {
        var result = await new WslcCopyProcess(PowerShell).RunAsync(
            Script("[Console]::Error.Write('x' * 300000); [Console]::Out.Write('ok'); exit 1"),
            new ContainerCopyStreams(ReadOutput: (stream, token) => ReadAllAsync(stream, token)),
            CancellationToken.None);

        Assert.Equal(1, result.ExitCode);
        Assert.Equal(ContainerCopyProcessFailure.Other, result.Failure);
    }

    // The defect that this change fixes. WSLc asks Windows for the size of its standard input and takes that many bytes, so
    // the input has to be a file: for a pipe the answer is whatever waits in the pipe, and WSLc cut a 5 MB file off after
    // 81,920 bytes. The child here measures its input the way WSLc does.
    [Fact]
    public async Task AChildThatMeasuresItsInputLikeWslcGetsAllOfAFileOfSeveralMegabytes()
    {
        var data = RandomBytes(5 * 1024 * 1024 + 123);
        using var file = new InputFile(data);
        var result = file.Combine("result.txt");

        var outcome = await new WslcCopyProcess(PowerShell).RunAsync(
            Script(MeasuresItsInput(result)), new ContainerCopyStreams(Input: file.AsInput()), CancellationToken.None);

        Assert.Equal(new ContainerCopyProcessResult(0), outcome);
        Assert.Equal($"{data.Length} {Convert.ToHexString(SHA256.HashData(data))}", await File.ReadAllTextAsync(result));
        // Taken starts with 0 as soon as the process has started, and ends with the length of the file, never going back.
        var taken = file.Taken.ToArray();
        Assert.Equal(0, taken[0]);
        Assert.Equal(data.Length, taken[^1]);
        Assert.Equal(taken.Order(), taken);
    }

    [Fact]
    public async Task AChildThatTakesOnlyAPartOfTheFileHasEndedEarlyWhateverItsExitCodeIs()
    {
        var failed = await TakesAPartAsync(exitCode: 1, errorName: "ERROR_PATH_NOT_FOUND");
        var succeeded = await TakesAPartAsync(exitCode: 0, errorName: "");

        // An exit code of 0 is not a copy when the end of the file was not taken, and the error name of a failure is still read.
        Assert.Equal(new ContainerCopyProcessResult(1, ContainerCopyProcessFailure.PathNotFound, InputEndedEarly: true), failed.Result);
        Assert.Equal(new ContainerCopyProcessResult(0, ContainerCopyProcessFailure.None, InputEndedEarly: true), succeeded.Result);
        // The position is exact: the child took 100,000 bytes, and Taken ends there.
        Assert.Equal(100_000, failed.LastTaken);
        Assert.Equal(100_000, succeeded.LastTaken);
    }

    private static async Task<(ContainerCopyProcessResult Result, long LastTaken)> TakesAPartAsync(int exitCode, string errorName)
    {
        using var file = new InputFile(Pattern(1_000_000));
        var ready = file.Combine("ready.txt");
        var tail = (errorName.Length > 0 ? $"[Console]::Error.Write('Error code: {errorName}'); " : "") + $"exit {exitCode}";

        var result = await new WslcCopyProcess(PowerShell).RunAsync(
            Script(TakesPartOfItsInput(100_000, ready, tail)), new ContainerCopyStreams(Input: file.AsInput()), CancellationToken.None);

        return (result, file.Taken.Last());
    }

    // A position of 0 says nothing: a later WSLc might read the file in another way, so the copy is not called early.
    [Fact]
    public async Task AChildThatExitsWithZeroWithoutMovingThePositionHasNotEndedEarly()
    {
        using var file = new InputFile(Pattern(10_000));

        var result = await new WslcCopyProcess(PowerShell).RunAsync(
            Script("exit 0"), new ContainerCopyStreams(Input: file.AsInput()), CancellationToken.None);

        Assert.Equal(new ContainerCopyProcessResult(0), result);
        Assert.All(file.Taken, taken => Assert.Equal(0, taken));
    }

    [Fact]
    public async Task AChildThatKeepsTakingTheFileIsNotLimitedByTheWaitHoweverLongTheCopyTakes()
    {
        using var file = new InputFile(Pattern(8000));
        var wait = TimeSpan.FromSeconds(3);

        // Eight pieces, half a second apart: the copy takes longer than the wait, but it never stands still for that long.
        var started = Stopwatch.StartNew();
        var result = await new WslcCopyProcess(PowerShell, wait).RunAsync(
            Script("""
                $in = [Console]::OpenStandardInput()
                $buffer = New-Object byte[] 1000
                for ($piece = 0; $piece -lt 8; $piece++) { [void]$in.Read($buffer, 0, 1000); Start-Sleep -Milliseconds 500 }
                """),
            new ContainerCopyStreams(Input: file.AsInput()), CancellationToken.None);

        Assert.Equal(new ContainerCopyProcessResult(0), result);
        Assert.True(started.Elapsed > wait, $"The copy took only {started.Elapsed}.");
        Assert.Equal(8000, file.Taken.Last());
    }

    [Fact]
    public async Task AChildThatTakesNoMoreOfTheFileForTheWaitEndsWithATimeoutAndLeavesNoProcess()
    {
        using var file = new InputFile(Pattern(100_000));
        var ready = file.Combine("ready.txt");
        var record = new KillRecord();

        var run = CopyProcess(record, TimeSpan.FromSeconds(3)).RunAsync(
            Script(TakesPartOfItsInput(1000, ready, "Start-Sleep -Seconds 120")),
            new ContainerCopyStreams(Input: file.AsInput()), CancellationToken.None);

        var exception = await Assert.ThrowsAsync<TimeoutException>(() => run.WaitAsync(TimeSpan.FromSeconds(60)));

        Assert.Contains("any further", exception.Message, StringComparison.Ordinal);
        await AssertGoneAsync(record.ProcessId);
        Assert.Equal(1000, file.Taken.Last());
    }

    [Fact]
    public async Task AChildThatHasTakenTheLastByteButDoesNotEndEndsWithATimeoutAndLeavesNoProcess()
    {
        using var file = new InputFile(Pattern(5000));
        var ready = file.Combine("ready.txt");
        var record = new KillRecord();

        var run = CopyProcess(record, TimeSpan.FromSeconds(3)).RunAsync(
            Script(TakesPartOfItsInput(5000, ready, "Start-Sleep -Seconds 120")),
            new ContainerCopyStreams(Input: file.AsInput()), CancellationToken.None);

        var exception = await Assert.ThrowsAsync<TimeoutException>(() => run.WaitAsync(TimeSpan.FromSeconds(60)));

        Assert.Contains("did not finish", exception.Message, StringComparison.Ordinal);
        await AssertGoneAsync(record.ProcessId);
        Assert.Equal(5000, file.Taken.Last());
    }

    // A cancel while the child starts, while it reads and while it stands still, and with the end of the child seen before the
    // cancel is: a cancel each time. Run 51526211468 reported a copy as failed when the end of the child was seen first.
    [Theory]
    [InlineData(0)]
    [InlineData(150)]
    [InlineData(500)]
    [InlineData(1500)]
    public async Task ACancelIsACancelWheneverItComesAndTakenSaysWhereTheCopyEnded(int cancelAfterMilliseconds)
    {
        using var file = new InputFile(Pattern(300_000));
        var ready = file.Combine("ready.txt");
        var record = new KillRecord();
        using var cancel = new CancellationTokenSource();

        // The cancel is counted from the start of the process, which Taken(0) says.
        var run = CopyProcess(record).RunAsync(
            Script(TakesPartOfItsInput(300_000, ready, "Start-Sleep -Seconds 120")),
            new ContainerCopyStreams(Input: file.AsInput(taken =>
            {
                if (taken == 0)
                    cancel.CancelAfter(cancelAfterMilliseconds);
            })),
            cancel.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.WaitAsync(TimeSpan.FromSeconds(60)));
        await AssertGoneAsync(record.ProcessId);
        // After the process was stopped its position is final, and the caller is told it: nothing moves after the last call.
        var taken = file.Taken.ToArray();
        Assert.Equal(0, taken[0]);
        Assert.Equal(taken.Order(), taken);
        Assert.Equal(taken[^1], NativeFiles.Position(file.Handle));
        Assert.InRange(taken[^1], 0, 300_000);
    }

    [Fact]
    public async Task ACancelAfterTheChildTookSomeOfTheFileEndsTheCopyAndTakenEndsExactlyAtItsPosition()
    {
        using var file = new InputFile(Pattern(1_000_000));
        var ready = file.Combine("ready.txt");
        var record = new KillRecord();
        using var cancel = new CancellationTokenSource();

        var run = CopyProcess(record).RunAsync(
            Script(TakesPartOfItsInput(300_000, ready, "Start-Sleep -Seconds 120")),
            new ContainerCopyStreams(Input: file.AsInput()), cancel.Token);
        await WaitForFileAsync(ready);
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.WaitAsync(TimeSpan.FromSeconds(60)));
        await AssertGoneAsync(record.ProcessId);
        Assert.Equal(300_000, file.Taken.Last());
        Assert.Equal(300_000, NativeFiles.Position(file.Handle));
    }

    // A child that never reads: the copy is stuck at the start, and Cancel ends it and leaves no process.
    [Fact]
    public async Task ACancelWhileTheChildNeverReadsEndsTheCopyAtItsStart()
    {
        using var file = new InputFile(Pattern(100_000));
        var ready = file.Combine("ready.txt");
        var record = new KillRecord();
        using var cancel = new CancellationTokenSource();

        var run = CopyProcess(record).RunAsync(
            Script($"[IO.File]::WriteAllText('{ready}', [string]$PID); Start-Sleep -Seconds 120"),
            new ContainerCopyStreams(Input: file.AsInput()), cancel.Token);
        await WaitForFileAsync(ready);
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.WaitAsync(TimeSpan.FromSeconds(60)));
        await AssertGoneAsync(record.ProcessId);
        Assert.All(file.Taken, taken => Assert.Equal(0, taken));
        Assert.Equal(0, NativeFiles.Position(file.Handle));
    }

    [Fact]
    public async Task CancelEndsTheChildAndStopsTheReadThatCouldNotBeCanceled()
    {
        using var cancellation = new CancellationTokenSource();
        var started = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);

        var run = new WslcCopyProcess(PowerShell).RunAsync(
            Script("[Console]::Out.Write('pid:' + $PID + ';'); [Console]::Out.Flush(); Start-Sleep -Seconds 60"),
            new ContainerCopyStreams(ReadOutput: async (stream, token) =>
            {
                var text = new List<byte>();
                var one = new byte[1];
                while (await stream.ReadAsync(one, token) > 0)
                {
                    text.Add(one[0]);
                    if (one[0] == (byte)';')
                        started.TrySetResult(int.Parse(
                            System.Text.Encoding.ASCII.GetString([.. text]).Split(':', ';')[1], CultureInfo.InvariantCulture));
                }
            }),
            cancellation.Token);
        var processId = await started.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.WaitAsync(TimeSpan.FromSeconds(20)));
        await AssertGoneAsync(processId);
    }

    [Fact]
    public async Task ARefusalInTheOutputCallbackStopsTheChildAndIsRethrownAsItWas()
    {
        var processId = 0;
        var run = new WslcCopyProcess(PowerShell).RunAsync(
            Script("""
                [Console]::Out.Write('pid:' + $PID + ';')
                [Console]::Out.Flush()
                $o = [Console]::OpenStandardOutput()
                $b = New-Object byte[] 4096
                while ($true) { $o.Write($b, 0, 4096) }
                """),
            new ContainerCopyStreams(ReadOutput: async (stream, token) =>
            {
                var text = new List<byte>();
                var one = new byte[1];
                while (await stream.ReadAsync(one, token) > 0)
                {
                    if (one[0] == (byte)';')
                        break;
                    text.Add(one[0]);
                }
                processId = int.Parse(
                    System.Text.Encoding.ASCII.GetString([.. text]).Split(':')[1], CultureInfo.InvariantCulture);
                throw new ContainerCopyRefusedException(ContainerCopyRefusal.Symlink);
            }),
            CancellationToken.None);

        var exception = await Assert.ThrowsAsync<ContainerCopyRefusedException>(() => run.WaitAsync(TimeSpan.FromSeconds(30)));

        Assert.Equal(ContainerCopyRefusal.Symlink, exception.Reason);
        await AssertGoneAsync(processId);
    }

    // A callback that throws stops the process, like any other failure of the copy, and its exception is not replaced.
    [Fact]
    public async Task ATakenThatThrowsStopsTheChildAndItsFailureIsRethrown()
    {
        using var file = new InputFile(Pattern(10_000));
        var record = new KillRecord();

        var run = CopyProcess(record).RunAsync(
            Script("Start-Sleep -Seconds 120"),
            new ContainerCopyStreams(Input: new ContainerCopyInput(
                file.Handle, file.Length, _ => throw new InvalidOperationException("The caller failed."))),
            CancellationToken.None);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => run.WaitAsync(TimeSpan.FromSeconds(60)));

        Assert.Equal("The caller failed.", exception.Message);
        await AssertGoneAsync(record.ProcessId);
    }

    [Fact]
    public async Task AChildThatDoesNotEndAfterTheStreamIsEndedByTheLimitAndStopped()
    {
        var run = new WslcCopyProcess(PowerShell, TimeSpan.FromMilliseconds(500)).RunAsync(
            Script("[Console]::Out.Write('x'); [Console]::Out.Flush(); Start-Sleep -Seconds 60"),
            new ContainerCopyStreams(ReadOutput: async (stream, token) => await stream.ReadExactlyAsync(new byte[1], token)),
            CancellationToken.None);

        await Assert.ThrowsAsync<TimeoutException>(() => run.WaitAsync(TimeSpan.FromSeconds(30)));
    }

    [Fact]
    public async Task AProgramThatIsMissingIsAFailureToStartAndNotAHang()
    {
        var process = new WslcCopyProcess(Path.Combine(Path.GetTempPath(), "podwin-copy-missing-program.exe"));

        await Assert.ThrowsAnyAsync<System.ComponentModel.Win32Exception>(() => process.RunAsync(
            ["--session", "x"], new ContainerCopyStreams(ReadOutput: (stream, token) => ReadAllAsync(stream, token)),
            CancellationToken.None));
    }

    // Nothing was started, so nothing can be in the container: Taken is never told, not even 0.
    [Fact]
    public async Task AMissingProgramAndACancelThatIsAlreadyRequestedNeverTellWhatWasTakenOfAnInput()
    {
        using var file = new InputFile(Pattern(10_000));
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();

        await Assert.ThrowsAnyAsync<System.ComponentModel.Win32Exception>(() =>
            new WslcCopyProcess(Path.Combine(Path.GetTempPath(), "podwin-copy-missing-program.exe")).RunAsync(
                ["--session", "x"], new ContainerCopyStreams(Input: file.AsInput()), CancellationToken.None));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new WslcCopyProcess(PowerShell).RunAsync(
            Script("exit 0"), new ContainerCopyStreams(Input: file.AsInput()), canceled.Token));

        Assert.Empty(file.Taken);
    }

    [Fact]
    public async Task ACancelThatIsAlreadyRequestedStartsNothing()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new WslcCopyProcess(PowerShell).RunAsync(
            Script("exit 0"), new ContainerCopyStreams(ReadOutput: (stream, token) => ReadAllAsync(stream, token)),
            cancellation.Token));
    }

    [Fact]
    public async Task AnInputAndAnOutputAtTheSameTimeIsAMistakeOfTheCaller()
    {
        using var file = new InputFile(Pattern(10_000));

        await Assert.ThrowsAsync<ArgumentException>(() => new WslcCopyProcess(PowerShell).RunAsync(
            Script("exit 0"),
            new ContainerCopyStreams(file.AsInput(), (stream, token) => ReadAllAsync(stream, token)),
            CancellationToken.None));
        Assert.Empty(file.Taken);
    }
}

using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using PodWin.Core.ContainerCopy;

namespace PodWin.Core.Tests;

/// <summary>Runs the copy process against harmless PowerShell children. Nothing here starts WSLc.</summary>
public sealed class WslcCopyProcessTests
{
    private static string PowerShell => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe");

    private static string[] Script(string script) => ["-NoLogo", "-NoProfile", "-NonInteractive", "-Command", script];

    private static byte[] Pattern(int length) => Enumerable.Range(0, length).Select(index => (byte)(index % 256)).ToArray();

    private static async Task<byte[]> ReadAllAsync(Stream stream, CancellationToken token)
    {
        using var all = new MemoryStream();
        await stream.CopyToAsync(all, token);
        return all.ToArray();
    }

    private static async Task AssertGoneAsync(int processId)
    {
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

    [Fact]
    public async Task StandardInputIsWrittenAsExactBytesInPiecesOfAnyOddSize()
    {
        var folder = Path.Combine(Path.GetTempPath(), "podwin-copy-tests-" + Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(folder);
        try
        {
            var data = Pattern(1_000_000);
            var hashFile = Path.Combine(folder, "hash.txt");

            var result = await new WslcCopyProcess(PowerShell).RunAsync(
                Script($$"""
                    $in = [Console]::OpenStandardInput()
                    $all = New-Object IO.MemoryStream
                    $in.CopyTo($all)
                    $hash = [BitConverter]::ToString((New-Object Security.Cryptography.SHA256Managed).ComputeHash($all.ToArray()))
                    [IO.File]::WriteAllText('{{hashFile}}', $hash + ' ' + $all.Length)
                    """),
                new ContainerCopyStreams(WriteInput: async (stream, token) =>
                {
                    for (var offset = 0; offset < data.Length; offset += 7001)
                        await stream.WriteAsync(data.AsMemory(offset, Math.Min(7001, data.Length - offset)), token);
                }),
                CancellationToken.None);

            Assert.Equal(new ContainerCopyProcessResult(0), result);
            Assert.Equal(
                BitConverter.ToString(SHA256.HashData(data)) + " " + data.Length,
                await File.ReadAllTextAsync(hashFile));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task AChildThatStopsReadingEarlyIsReportedByItsExitCodeAndNotAsABrokenPipe()
    {
        var result = await new WslcCopyProcess(PowerShell).RunAsync(
            Script("[Console]::Error.Write('Error code: ERROR_PATH_NOT_FOUND'); exit 1"),
            new ContainerCopyStreams(WriteInput: async (stream, token) =>
            {
                var chunk = new byte[65_536];
                for (var index = 0; index < 800; index++)
                    await stream.WriteAsync(chunk, token);
            }),
            CancellationToken.None);

        Assert.Equal(new ContainerCopyProcessResult(1, ContainerCopyProcessFailure.PathNotFound, InputEndedEarly: true), result);
    }

    // The end of the child was seen before the cancel that ended it, and the copy was reported as failed (run 51526211468).
    [Fact]
    public async Task ACancelIsACancelAlsoWhenTheEndOfTheChildIsSeenFirst()
    {
        using var cancel = new CancellationTokenSource();
        var run = new WslcCopyProcess(PowerShell).RunAsync(
            Script("Start-Sleep -Seconds 120"),
            new ContainerCopyStreams(WriteInput: async (_, _) =>
            {
                await cancel.CancelAsync();
                await Task.Delay(1000, CancellationToken.None);
                throw new IOException("The pipe is being closed.");
            }),
            cancel.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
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

    [Fact]
    public async Task AWriterThatFailsStopsTheChildAndItsFailureIsRethrown()
    {
        var folder = Path.Combine(Path.GetTempPath(), "podwin-copy-tests-" + Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(folder);
        try
        {
            var pidFile = Path.Combine(folder, "pid.txt");
            var run = new WslcCopyProcess(PowerShell).RunAsync(
                Script($$"""
                    [IO.File]::WriteAllText('{{pidFile}}', [string]$PID)
                    [Console]::OpenStandardInput().CopyTo([IO.Stream]::Null)
                    """),
                new ContainerCopyStreams(WriteInput: async (stream, token) =>
                {
                    await stream.WriteAsync(new byte[1000], token);
                    for (var attempt = 0; attempt < 300 && !File.Exists(pidFile); attempt++)
                        await Task.Delay(100, token);
                    throw new ContainerUploadRefusedException(ContainerUploadRefusal.SourceChanged);
                }),
                CancellationToken.None);

            var exception = await Assert.ThrowsAsync<ContainerUploadRefusedException>(() => run.WaitAsync(TimeSpan.FromSeconds(60)));

            Assert.Equal(ContainerUploadRefusal.SourceChanged, exception.Reason);
            await AssertGoneAsync(int.Parse(await File.ReadAllTextAsync(pidFile), CultureInfo.InvariantCulture));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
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

    [Fact]
    public async Task ACancelThatIsAlreadyRequestedStartsNothing()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new WslcCopyProcess(PowerShell).RunAsync(
            Script("exit 0"), new ContainerCopyStreams(ReadOutput: (stream, token) => ReadAllAsync(stream, token)),
            cancellation.Token));
    }
}

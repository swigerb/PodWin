using PodWin.Core;
using System.Text;

namespace PodWin.Core.Tests;

public sealed class CommandRunnerTests
{
    private static string PowerShell => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.System),
        "WindowsPowerShell", "v1.0", "powershell.exe");

    private static string[] Script(string script) => ["-NoLogo", "-NoProfile", "-NonInteractive", "-Command", script];

    [Fact]
    public async Task DrainsBothStreamsAndPreservesExitCode()
    {
        var result = await new CommandRunner(PowerShell, TimeSpan.FromSeconds(15)).RunAsync(
            Script("[Console]::Write('out'); [Console]::Error.Write('err'); exit 7"), CancellationToken.None);
        Assert.Equal(7, result.ExitCode);
        Assert.Equal("out", result.StandardOutput);
        Assert.Equal("err", result.StandardError);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WslUtf16OutputIsDecodedAtTheProcessBoundary(bool bom)
    {
        var prefix = bom ? "[Console]::OpenStandardOutput().Write([byte[]](255,254),0,2);" : "";
        var result = await new CommandRunner(PowerShell, TimeSpan.FromSeconds(15),
            outputEncoding: new UnicodeEncoding(false, true, true)).RunAsync(
            Script(prefix + "$b=[Text.Encoding]::Unicode.GetBytes('WSL version: 2.9.3.0'); [Console]::OpenStandardOutput().Write($b,0,$b.Length)"),
            CancellationToken.None);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal("WSL version: 2.9.3.0", result.StandardOutput);
        Assert.Equal(new Version(2, 9, 3, 0), RuntimePrerequisites.ParseWslVersion(result.StandardOutput));
    }

    [Fact]
    public async Task OutputOverflowIsAnErrorNotTruncatedSuccess() =>
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            new CommandRunner(PowerShell, TimeSpan.FromSeconds(15), 100).RunAsync(
                Script("[Console]::Write(('x' * 200)); Start-Sleep -Seconds 20"), CancellationToken.None));

    [Fact]
    public async Task DeadlineIsReportedSeparatelyFromUserCancellation() =>
        await Assert.ThrowsAsync<TimeoutException>(() =>
            new CommandRunner(PowerShell, TimeSpan.FromMilliseconds(300)).RunAsync(
                Script("Start-Sleep -Seconds 20"), CancellationToken.None));

    [Fact]
    public async Task UserCancellationIsNotConvertedToTimeout()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new CommandRunner(PowerShell, TimeSpan.FromSeconds(15)).RunAsync(
                Script("Start-Sleep -Seconds 20"), cancellation.Token));
    }
}

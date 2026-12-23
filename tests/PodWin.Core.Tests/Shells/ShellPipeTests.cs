using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using PodWin.Core.Shells;

namespace PodWin.Core.Tests.Shells;

// Real named pipes inside this process. Nothing here starts wslc, wsl or Windows Terminal.
[SupportedOSPlatform("windows")]
public sealed class ShellPipeTests
{
    private static readonly TimeSpan patience = TimeSpan.FromSeconds(10);

    private static bool PipeExists(ShellLaunchToken token) =>
        Directory.EnumerateFiles(@"\\.\pipe\", token.PipeName).Any();

    private static async Task<(IShellPipeConnection Server, IShellPipeConnection Client)> ConnectAsync(
        WindowsShellPipeServer server, ShellLaunchToken token)
    {
        var accepting = server.AcceptAsync(CancellationToken.None);
        var client = await new WindowsShellPipeClient().ConnectAsync(token, patience, CancellationToken.None);
        var accepted = await accepting.WaitAsync(patience);
        return (accepted ?? throw new InvalidOperationException("The server did not accept."), client);
    }

    [Fact]
    public async Task TheTokenTakesOneConnectionAndThenTheNameIsGoneSoAReusedTokenFindsNothing()
    {
        var token = ShellLaunchToken.Create();
        await using var server = new WindowsShellPipeServer(token, TimeSpan.FromSeconds(30));
        var (accepted, client) = await ConnectAsync(server, token);
        await using (accepted)
        {
            await using (client)
            {
                // A second program with the same token meets a busy pipe: there is only one instance.
                await Assert.ThrowsAsync<ShellPipeException>(() => new WindowsShellPipeClient().ConnectAsync(
                    token, TimeSpan.FromMilliseconds(300), CancellationToken.None));
            }
        }

        await Assert.ThrowsAsync<ShellPipeException>(() => new WindowsShellPipeClient().ConnectAsync(
            token, TimeSpan.FromMilliseconds(300), CancellationToken.None));
        Assert.False(PipeExists(token));
    }

    [Fact]
    public async Task TheClientSeesThePipeInTheListOfPipesOnlyWhileItExists()
    {
        var token = ShellLaunchToken.Create();
        var client = new WindowsShellPipeClient();
        Assert.False(client.Exists(token));

        await using (var server = new WindowsShellPipeServer(token, TimeSpan.FromSeconds(30)))
        {
            Assert.True(client.Exists(token));
        }

        Assert.False(client.Exists(token));
    }

    [Fact]
    public async Task AProgramThatConnectsAndClosesBeforeTheServerWaitsIsRefusedAndUsesUpTheToken()
    {
        var token = ShellLaunchToken.Create();
        await using var server = new WindowsShellPipeServer(token, TimeSpan.FromSeconds(30));
        await using (await new WindowsShellPipeClient().ConnectAsync(token, patience, CancellationToken.None))
        {
        }

        await Assert.ThrowsAsync<ShellPipeException>(() => server.AcceptAsync(CancellationToken.None).WaitAsync(patience));

        Assert.False(PipeExists(token));
    }

    [Fact]
    public async Task AnExpiredTokenRemovesTheNameEvenWhenNobodyIsWaitingOnIt()
    {
        var time = new ManualTimeProvider();
        var token = ShellLaunchToken.Create();
        await using var server = new WindowsShellPipeServer(token, TimeSpan.FromSeconds(30), time);
        Assert.True(PipeExists(token));

        time.Advance(TimeSpan.FromSeconds(29));
        Assert.True(PipeExists(token));
        time.Advance(TimeSpan.FromSeconds(2));

        Assert.False(PipeExists(token));
        Assert.Null(await server.AcceptAsync(CancellationToken.None));
        await Assert.ThrowsAsync<ShellPipeException>(() => new WindowsShellPipeClient().ConnectAsync(
            token, TimeSpan.FromMilliseconds(300), CancellationToken.None));
    }

    [Fact]
    public async Task ATokenThatEndsWhileWaitingEndsTheWait()
    {
        var time = new ManualTimeProvider();
        var token = ShellLaunchToken.Create();
        await using var server = new WindowsShellPipeServer(token, TimeSpan.FromSeconds(30), time);
        var accepting = server.AcceptAsync(CancellationToken.None);
        Assert.False(accepting.IsCompleted);

        time.Advance(TimeSpan.FromSeconds(31));

        Assert.Null(await accepting.WaitAsync(patience));
    }

    [Fact]
    public async Task CancelingTheWaitIsACancellationAndNotAnExpiredToken()
    {
        var token = ShellLaunchToken.Create();
        await using var server = new WindowsShellPipeServer(token, TimeSpan.FromSeconds(30));
        using var cancel = new CancellationTokenSource();
        var accepting = server.AcceptAsync(cancel.Token);

        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => accepting.WaitAsync(patience));
    }

    [Fact]
    public async Task OnlyTheFirstInstanceOfTheNameCanBeCreated()
    {
        var token = ShellLaunchToken.Create();
        await using var first = new WindowsShellPipeServer(token, TimeSpan.FromSeconds(30));

        Assert.Throws<ShellPipeException>(() => new WindowsShellPipeServer(token, TimeSpan.FromSeconds(30)));
    }

    [Fact]
    public async Task AcceptingTwiceIsAProgrammingError()
    {
        var token = ShellLaunchToken.Create();
        await using var server = new WindowsShellPipeServer(token, TimeSpan.FromSeconds(30));
        using var cancel = new CancellationTokenSource();
        var first = server.AcceptAsync(cancel.Token);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => server.AcceptAsync(CancellationToken.None).WaitAsync(patience));

        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
    }

    [Fact]
    public async Task OnlyTheCurrentUserHasAccessAndTheListIsNotInherited()
    {
        var token = ShellLaunchToken.Create();
        await using var server = new WindowsShellPipeServer(token, TimeSpan.FromSeconds(30));
        var (accepted, client) = await ConnectAsync(server, token);
        await using var serverEnd = accepted;
        await using var clientEnd = client;
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User!;

        var security = ((NamedPipeServerStream)accepted.Stream).GetAccessControl();

        var rule = Assert.IsType<PipeAccessRule>(Assert.Single(security.GetAccessRules(true, true, typeof(SecurityIdentifier))));
        Assert.Equal(user, rule.IdentityReference);
        Assert.Equal(AccessControlType.Allow, rule.AccessControlType);
        Assert.True(security.AreAccessRulesProtected);
        Assert.Equal($"D:P(A;;GA;;;{user.Value})", WindowsShellPipeServer.Descriptor(user).GetSddlForm(AccessControlSections.Access));
    }

    [Fact]
    public async Task NeitherEndOfThePipeCanBeInheritedByAChildProcess()
    {
        var token = ShellLaunchToken.Create();
        await using var server = new WindowsShellPipeServer(token, TimeSpan.FromSeconds(30));
        var (accepted, client) = await ConnectAsync(server, token);
        await using var serverEnd = accepted;
        await using var clientEnd = client;

        foreach (var stream in new[] { (PipeStream)accepted.Stream, (PipeStream)client.Stream })
        {
            Assert.True(ShellNative.GetHandleInformation(stream.SafePipeHandle, out var flags));
            Assert.Equal(0u, flags & ShellNative.HandleFlagInherit);
        }
    }

    [Fact]
    public async Task BothEndsLearnTheProcessAtTheOtherEndFromThePipeItself()
    {
        var token = ShellLaunchToken.Create();
        await using var server = new WindowsShellPipeServer(token, TimeSpan.FromSeconds(30));
        var (accepted, client) = await ConnectAsync(server, token);
        await using var serverEnd = accepted;
        await using var clientEnd = client;

        Assert.Equal(Environment.ProcessId, accepted.PeerProcessId);
        Assert.Equal(Environment.ProcessId, client.PeerProcessId);
    }

    [Fact]
    public async Task TheClientLearnsTheProcessOfARealServerFromThePipeItself()
    {
        var token = ShellLaunchToken.Create();
        var start = new System.Diagnostics.ProcessStartInfo(ShellProcessPaths.PowerShell)
        {
            UseShellExecute = false,
            CreateNoWindow = true
        };
        start.ArgumentList.Add("-NoLogo");
        start.ArgumentList.Add("-NoProfile");
        start.ArgumentList.Add("-NonInteractive");
        start.ArgumentList.Add("-Command");
        start.ArgumentList.Add(
            $"$pipe = [System.IO.Pipes.NamedPipeServerStream]::new('{token.PipeName}', 'InOut'); " +
            "$pipe.WaitForConnection(); Start-Sleep -Seconds 120");
        using var child = System.Diagnostics.Process.Start(start) ?? throw new InvalidOperationException("The child did not start.");
        try
        {
            await using var connection = await new WindowsShellPipeClient().ConnectAsync(
                token, TimeSpan.FromSeconds(30), CancellationToken.None);

            Assert.Equal(child.Id, connection.PeerProcessId);
        }
        finally
        {
            // Only the child that this test started is stopped, by its own process object.
            if (!child.HasExited)
            {
                child.Kill();
                child.WaitForExit();
            }
        }
    }

    [Fact]
    public async Task AMessageWrittenJustBeforeTheServerClosesStillReachesTheClient()
    {
        var token = ShellLaunchToken.Create();
        await using var server = new WindowsShellPipeServer(token, TimeSpan.FromSeconds(30));
        var (accepted, client) = await ConnectAsync(server, token);
        await using var clientEnd = client;
        var declined = new ShellDeclinedMessage("Not started", "Press Enter.");

        await ShellMessageCodec.WriteAsync(accepted.Stream, declined, CancellationToken.None);
        await accepted.DisposeAsync();

        Assert.Equal(declined, await ShellMessageCodec.ReadAsync(client.Stream, ShellMessageSource.App, CancellationToken.None));
        Assert.Null(await ShellMessageCodec.ReadAsync(client.Stream, ShellMessageSource.App, CancellationToken.None));
    }

    [Fact]
    public async Task ALateWriteToAClosedPipeFailsWithAnIoErrorThatTheBrokerCanSwallow()
    {
        var token = ShellLaunchToken.Create();
        await using var server = new WindowsShellPipeServer(token, TimeSpan.FromSeconds(30));
        var (accepted, client) = await ConnectAsync(server, token);
        await using var clientEnd = client;
        await accepted.DisposeAsync();

        await Assert.ThrowsAnyAsync<IOException>(async () =>
        {
            for (var attempt = 0; attempt < 50; attempt++)
            {
                await ShellMessageCodec.WriteAsync(client.Stream, new ShellStartedMessage(), CancellationToken.None);
                await Task.Delay(20);
            }
        });
    }
}

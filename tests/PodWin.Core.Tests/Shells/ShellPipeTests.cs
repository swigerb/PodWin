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
    public async Task TheLargestFrameFitsTheEmptyPipeBufferSoTheRequestWriteNeverWaitsForTheBroker()
    {
        // PodWin writes the request without a cancellation token, because it must go whole or not at all. That is safe only
        // while the largest frame, the 4-byte length and at most MaxMessageBytes, fits into the empty buffer of the pipe.
        const int pipeBufferBytes = 64 * 1024;
        const int lengthBytes = 4;
        var token = ShellLaunchToken.Create();
        await using var server = new WindowsShellPipeServer(token, TimeSpan.FromSeconds(30));
        var (accepted, client) = await ConnectAsync(server, token);
        await using var serverEnd = accepted;
        await using var clientEnd = client;
        var pipe = Assert.IsType<NamedPipeServerStream>(serverEnd.Stream);

        Assert.True(ShellLimits.MaxMessageBytes + lengthBytes <= pipeBufferBytes);
        Assert.Equal(pipeBufferBytes, pipe.OutBufferSize);
        Assert.Equal(pipeBufferBytes, pipe.InBufferSize);

        // Nobody reads at the other end, and the largest frame still goes in at once.
        await pipe.WriteAsync(new byte[lengthBytes + ShellLimits.MaxMessageBytes], CancellationToken.None)
            .AsTask().WaitAsync(patience);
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
    public async Task AConnectionThatArrivesAsTheTokenEndsDoesNotCount()
    {
        var time = new ManualTimeProvider();
        var token = ShellLaunchToken.Create();
        await using var server = new WindowsShellPipeServer(token, TimeSpan.FromSeconds(30), time);
        await using var client = await new WindowsShellPipeClient().ConnectAsync(token, patience, CancellationToken.None);
        // The token ends at the moment when the server notes the time of the connection.
        time.BeforeNextGetUtcNow(() => time.Advance(TimeSpan.FromSeconds(31)));

        var accepted = await server.AcceptAsync(CancellationToken.None).WaitAsync(patience);

        Assert.Null(accepted);
        Assert.False(PipeExists(token));
    }

    // The account that the server has while it acts as the program at the other end of the pipe. Windows allows that only
    // after the server read from the pipe. A client that does not allow impersonation leaves the server with the anonymous
    // account, or with nothing at all.
    private static async Task<string?> AccountWhileActingAsTheClientAsync(Stream serverEnd, Stream clientEnd)
    {
        await clientEnd.WriteAsync(new byte[] { 1 });
        await clientEnd.FlushAsync();
        await serverEnd.ReadExactlyAsync(new byte[1]);
        string? account = null;
        try
        {
            ((NamedPipeServerStream)serverEnd).RunAsClient(() =>
            {
                using var identity = WindowsIdentity.GetCurrent(ifImpersonating: true);
                account = identity?.User?.Value;
            });
        }
        catch (Exception)
        {
            // Nothing to act as. The control below shows that this check does see a client that allows impersonation.
        }
        return account;
    }

    [Fact]
    public async Task TheServerCannotActAsTheProgramThatConnects()
    {
        using var current = WindowsIdentity.GetCurrent();
        var user = current.User!.Value;

        // The control: a client that allows impersonation lets the server act as the user, so the check can tell the two apart.
        var controlToken = ShellLaunchToken.Create();
        await using (var controlServer = new WindowsShellPipeServer(controlToken, TimeSpan.FromSeconds(30)))
        {
            var accepting = controlServer.AcceptAsync(CancellationToken.None);
            await using var permissive = new NamedPipeClientStream(
                ".", controlToken.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Impersonation);
            await permissive.ConnectAsync((int)patience.TotalMilliseconds);
            await using var controlEnd = await accepting.WaitAsync(patience) ??
                throw new InvalidOperationException("The server did not accept.");
            Assert.Equal(user, await AccountWhileActingAsTheClientAsync(controlEnd.Stream, permissive));
        }

        var token = ShellLaunchToken.Create();
        await using var server = new WindowsShellPipeServer(token, TimeSpan.FromSeconds(30));
        var (accepted, client) = await ConnectAsync(server, token);
        await using var serverEnd = accepted;
        await using var clientEnd = client;

        Assert.NotEqual(user, await AccountWhileActingAsTheClientAsync(serverEnd.Stream, clientEnd.Stream));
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
        // The text form names a well-known account by its short name, such as LA for the built-in administrator of a hosted
        // runner. So the expected list takes the same way through that text form.
        var expected = new RawSecurityDescriptor($"D:P(A;;GA;;;{user.Value})");
        Assert.Equal(expected.GetSddlForm(AccessControlSections.Access),
            WindowsShellPipeServer.Descriptor(user).GetSddlForm(AccessControlSections.Access));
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

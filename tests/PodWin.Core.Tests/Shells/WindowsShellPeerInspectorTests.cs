using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.Principal;
using PodWin.Core.Shells;

namespace PodWin.Core.Tests.Shells;

// Harmless PowerShell children only. Every child is stopped by its exact process ID.
[SupportedOSPlatform("windows")]
public sealed class WindowsShellPeerInspectorTests
{
    private static readonly TimeSpan patience = TimeSpan.FromSeconds(60);

    private readonly WindowsShellPeerInspector inspector = new();

    [Fact]
    public void ThisProcessIsReadFromItsOwnHandle()
    {
        using var identity = WindowsIdentity.GetCurrent();

        var self = inspector.InspectSelf();

        Assert.Equal(Environment.ProcessId, self.ProcessId);
        Assert.Equal(identity.User!.Value, self.UserSid);
        Assert.Equal(Environment.ProcessPath, self.ImagePath, ignoreCase: true);
        Assert.Null(self.PackageFamilyName);
        Assert.Equal(Environment.IsPrivilegedProcess ? ShellElevation.Elevated : ShellElevation.Standard, self.Elevation);
        Assert.True(self.IsRunning);
        var started = Process.GetCurrentProcess().StartTime.ToUniversalTime();
        Assert.InRange((self.StartedAt!.Value.UtcDateTime - started).TotalSeconds, -2, 2);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(int.MaxValue)]
    public void AProcessThatCannotBeOpenedIsAnErrorNotAnEmptyIdentity(int processId) =>
        Assert.Throws<ShellPeerException>(() => inspector.Open(processId));

    [Fact]
    public async Task ARealChildThatConnectsIsIdentifiedByProgramAccountElevationPackageAndStartTime()
    {
        var token = ShellLaunchToken.Create();
        await using var server = new WindowsShellPipeServer(token, patience);
        using var child = StartChild(token);
        try
        {
            await using var connection = await server.AcceptAsync(CancellationToken.None).WaitAsync(patience) ??
                throw new InvalidOperationException("The child did not connect.");
            Assert.Equal(child.Id, connection.PeerProcessId);
            var self = inspector.InspectSelf();

            using var peer = inspector.Open(connection.PeerProcessId);

            var identity = peer.Identity;
            Assert.Equal(ShellProcessPaths.PowerShell, identity.ImagePath, ignoreCase: true);
            Assert.Equal(self.UserSid, identity.UserSid);
            Assert.Equal(self.Elevation, identity.Elevation);
            Assert.Null(identity.PackageFamilyName);
            Assert.True(identity.IsRunning);
            Assert.True(identity.StartedAt <= connection.ConnectedAt);

            // The same comparison that decides about a broker, with a real process behind it.
            var expected = new ShellPeerExpectation(self.UserSid!, self.Elevation, null, ShellProcessPaths.PowerShell);
            Assert.Equal(ShellPeerMismatch.None, ShellPeerPolicy.Check(expected, identity, connection.ConnectedAt));
            Assert.Equal(ShellPeerMismatch.Image, ShellPeerPolicy.Check(
                expected with { ImagePath = ShellProcessPaths.Cmd }, identity, connection.ConnectedAt));
            Assert.Equal(ShellPeerMismatch.User, ShellPeerPolicy.Check(
                expected with { UserSid = ShellTestData.OtherUserSid }, identity, connection.ConnectedAt));
            Assert.Equal(ShellPeerMismatch.Package, ShellPeerPolicy.Check(
                expected with { PackageFamilyName = ShellTestData.PackageFamily }, identity, connection.ConnectedAt));
            Assert.Equal(ShellPeerMismatch.Elevation, ShellPeerPolicy.Check(
                expected with { Elevation = self.Elevation == ShellElevation.Standard ? ShellElevation.Elevated : ShellElevation.Standard },
                identity, connection.ConnectedAt));
            // A process that started after the connection cannot be the one that connected.
            Assert.Equal(ShellPeerMismatch.StartedAfterConnect, ShellPeerPolicy.Check(
                expected, identity, identity.StartedAt!.Value.AddSeconds(-1)));

            Assert.True(peer.IsStillRunning());
            child.Kill();
            child.WaitForExit();
            Assert.False(peer.IsStillRunning());
        }
        finally
        {
            if (!child.HasExited)
            {
                child.Kill();
                child.WaitForExit();
            }
        }
    }

    private static Process StartChild(ShellLaunchToken token)
    {
        var start = new ProcessStartInfo(ShellProcessPaths.PowerShell) { UseShellExecute = false, CreateNoWindow = true };
        start.ArgumentList.Add("-NoLogo");
        start.ArgumentList.Add("-NoProfile");
        start.ArgumentList.Add("-NonInteractive");
        start.ArgumentList.Add("-Command");
        start.ArgumentList.Add(
            $"$pipe = [System.IO.Pipes.NamedPipeClientStream]::new('.', '{token.PipeName}', 'InOut'); " +
            "$pipe.Connect(30000); Start-Sleep -Seconds 120");
        return Process.Start(start) ?? throw new InvalidOperationException("The child did not start.");
    }
}

#if PODWIN_QUAL_IMAGE305
using PodWin.App;
using PodWin.App.DirectStartup;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class Qualification92Tests
{
    private const string imageId =
        "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private static readonly RuntimeSession session = new(92, "podwin-qual92-test");
    private static readonly RuntimeCapabilityContext qualified = new(
        "3.0.5", "3.0.5", "3.0.3", 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);

    [Theory]
    [InlineData(RuntimeChannel.Direct)]
    [InlineData(RuntimeChannel.Store)]
    public void ImageRemovalIsAvailableOnlyOnTheQualifiedHost(RuntimeChannel channel)
    {
        var result = RuntimeCapabilities.Evaluate(
            qualified with { Channel = channel }, RuntimeOperation.ImageRemove);

        Assert.True(result.IsAvailable);
        Assert.Empty(result.UnavailableReasons);
    }

    [Theory]
    [InlineData(26100, RuntimeArchitecture.X64)]
    [InlineData(26200, RuntimeArchitecture.X64)]
    [InlineData(26301, RuntimeArchitecture.X64)]
    [InlineData(26300, RuntimeArchitecture.Arm64)]
    public void ImageRemovalRefusesEveryOtherQualificationHost(int build, RuntimeArchitecture architecture)
    {
        var result = RuntimeCapabilities.Evaluate(
            qualified with { WindowsBuild = build, Architecture = architecture },
            RuntimeOperation.ImageRemove);

        Assert.False(result.IsAvailable);
        Assert.NotEmpty(result.UnavailableReasons);
    }

    [Theory]
    [InlineData("3.0.6")]
    [InlineData("3.0.5.1")]
    [InlineData("malformed")]
    public void ImageRemovalDoesNotInferForwardOrMalformedVersions(string version)
    {
        Assert.False(RuntimeCapabilities.Evaluate(
            qualified with { ClientVersion = version }, RuntimeOperation.ImageRemove).IsAvailable);
    }

    [Theory]
    [InlineData("podwin-qual92-x", true)]
    [InlineData("podwin-qual92-", false)]
    [InlineData("PODWIN-QUAL92-x", false)]
    [InlineData("xpodwin-qual92-x", false)]
    [InlineData("default", false)]
    public void SessionAdmissionRequiresTheExactPrefixAndAName(string name, bool admitted)
    {
        Assert.Equal(admitted, Qualification92SessionAdmission.IsAdmitted(new(1, name)));
    }

    [Fact]
    public async Task RefusedSessionRaisesBeforeDialogPrerequisitesOrRuntimeCalls()
    {
        var inner = new RecordingDialogs();
        var host = new ConnectionDialogsHost();
        host.Attach(inner);
        var runner = new RecordingRunner();
        var prerequisites = new FakeRuntimePrerequisites();
        var service = new ConnectionService(new WslcClient(runner), host, prerequisites);

        var failure = await Assert.ThrowsAsync<Qualification92SessionAdmissionException>(
            () => service.ConnectAsync(new(92, "ordinary"), default));

        Assert.Contains(Qualification92SessionAdmission.Prefix, failure.Message, StringComparison.Ordinal);
        Assert.Equal(0, inner.Calls);
        Assert.Empty(prerequisites.Calls);
        Assert.Empty(runner.Calls);
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.RefreshAsync(new(92, "ordinary"), default));
        Assert.Empty(runner.Calls);
    }

    [Fact]
    public async Task RefusedSwitchClearsThePreviousConnectionWithoutRuntimeCalls()
    {
        var inner = new RecordingDialogs { Answer = true };
        var host = new ConnectionDialogsHost();
        host.Attach(inner);
        var runner = new RecordingRunner
        {
            Environment =
                """{"Client":{"Version":"3.0.5"},"Server":{"SessionManagerVersion":"3.0.5","Sessions":[{"ID":92,"Name":"podwin-qual92-test"}]}}"""
        };
        var service = new ConnectionService(new WslcClient(runner), host, new FakeRuntimePrerequisites());
        Assert.NotNull(await service.ConnectAsync(session, default));
        runner.Calls.Clear();

        await Assert.ThrowsAsync<Qualification92SessionAdmissionException>(
            () => service.ConnectAsync(new(93, "ordinary"), default));

        Assert.Equal(1, inner.Calls);
        Assert.Empty(runner.Calls);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.RefreshAsync(session, default));
        Assert.Empty(runner.Calls);
    }

    [Fact]
    public async Task AdmittedSessionReachesOnlyTheAttachedConsent()
    {
        var inner = new RecordingDialogs();
        var host = new ConnectionDialogsHost();
        host.Attach(inner);

        Assert.False(await host.ConfirmConnectionAsync(session, default));
        Assert.Equal(1, inner.Calls);
    }

    [Fact]
    public void RefusalUsesTheLocalizedQualificationMessage()
    {
        var notice = OperationErrorBoundary.OperationFailureNotice(
            new Qualification92SessionAdmissionException(), LocalizationTests.English);

        Assert.Equal("Operation failed", notice.Title);
        Assert.Equal(
            "This qualification candidate accepts only session names beginning with podwin-qual92-. " +
            "Create or choose that exact disposable session, then reconnect.",
            notice.Message);
    }

    [Fact]
    public void QualificationStorageAndInstanceKeysDoNotCollideWithNormalDirect()
    {
        var root = Qualification92SessionAdmission.StorageRoot(@"C:\LocalAppData");
        var storage = ChannelStoragePaths.Create(
            RuntimeChannel.Direct, false, root, null);

        Assert.Equal(@"C:\LocalAppData\PodWin.Qual92", root);
        Assert.All(
            [storage.SettingsDirectory, storage.DiagnosticsDirectory, storage.SessionDirectory,
             storage.CacheDirectory, storage.ExportDirectory, storage.SandboxDirectory],
            path => Assert.StartsWith(root + Path.DirectorySeparatorChar, path, StringComparison.OrdinalIgnoreCase));
        Assert.NotEqual("PodWin.Direct", Qualification92SessionAdmission.SingleInstanceKey);
        Assert.Equal("PodWin.Qualification92", Qualification92SessionAdmission.SingleInstanceKey);
    }

    [Fact]
    public async Task QualificationUpdaterCannotCheckDownloadVerifyOrApply()
    {
        var backend = new Qualification92UpdateBackend();

        Assert.False(backend.IsInstalled);
        await Assert.ThrowsAsync<NotSupportedException>(() => backend.CheckAsync(default));
        await Assert.ThrowsAsync<NotSupportedException>(() => backend.DownloadAsync(new Progress<int>(), default));
        Assert.Throws<NotSupportedException>(() => backend.VerifyBeforeRestart());
        Assert.Throws<NotSupportedException>(() => backend.ApplyOnExit());
    }

    [Fact]
    public void QualificationStartupOperationsNeverRegisterACommand()
    {
        var store = new Qualification92DirectStartupStore();
        var registration = new DirectStartupRegistration(
            store, new FixedCommandProvider(), new Qualification92StartupApprovalReader());

        Assert.Null(store.ReadCommand());
        Assert.Equal(DirectStartupStatus.Disabled,
            registration.Enable(new DirectStartupConsent(FixedCommandProvider.Command)).Status);
        Assert.Null(store.ReadCommand());
        Assert.Equal(DirectStartupStatus.Disabled, registration.Disable().Status);
        Assert.Null(store.ReadCommand());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void QualifiedImageRemovalBuildsTheExactCommandWithConsentControlledForce(bool force)
    {
        var arguments = ImageMutationCommandBuilder.BuildRemove(session, imageId, force, qualified);
        var expected = new List<string>
            { "--session", session.Name, "image", "remove", imageId, "--no-prune" };
        if (force)
            expected.Add("--force");

        Assert.Equal(expected, arguments);
    }

    private sealed class RecordingDialogs : IConnectionDialogs
    {
        public bool Answer { get; init; }
        public int Calls { get; private set; }
        public Task<bool> ConfirmConnectionAsync(RuntimeSession session, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(Answer);
        }
    }

    private sealed class RecordingRunner : ICommandRunner
    {
        public string? Environment { get; init; }
        public List<IReadOnlyList<string>> Calls { get; } = [];
        public Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken token)
        {
            Calls.Add(arguments.ToArray());
            if (Environment is null)
                throw new NotSupportedException();
            return Task.FromResult(arguments[0] == "info"
                ? new CommandResult(0, Environment, "")
                : new CommandResult(0, "", ""));
        }
    }

    private sealed class FixedCommandProvider : IDirectStartupCommandProvider
    {
        internal const string Command = "\"C:\\PodWin.Qual92\\PodWin.exe\"";
        public string GetCommand() => Command;
    }
}
#endif

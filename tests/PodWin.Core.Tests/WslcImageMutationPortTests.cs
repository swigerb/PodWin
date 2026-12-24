using PodWin.Core;
using PodWin.App;

namespace PodWin.Core.Tests;

public sealed class WslcImageMutationPortTests
{
    private const string imageId =
        "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private static readonly RuntimeSession session = new(7, "Dev");
    private static readonly RuntimeCapabilityContext capabilities = new(
        "3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300,
        RuntimeArchitecture.X64, RuntimeChannel.Direct);

    [Fact]
    public async Task NoOwnerSendsNothingAndSaysThatNothingWasSent()
    {
        var port = new WslcImageMutationPort(new NoopRunner(), session, capabilities);

        var result = await port.TagImageAsync(
            imageId, "example/web:local", CancellationToken.None);

        // Failed is the status of a tag that was not sent. It is never unknown, because nothing went to WSLc.
        Assert.Equal(ImageMutationItemStatus.Failed, result.Status);
        Assert.Equal(ImageTagNotSentReasons.NoOwner, result.ErrorCode);
    }

    [Fact]
    public async Task TheOwnerGetsTheExactImageIdAndReferenceOnce()
    {
        const string target = "registry.example:5000/team/web:local";
        var owner = new FakeImageTagOwner(session);
        var port = new WslcImageMutationPort(new NoopRunner(), session, capabilities, owner);

        var result = await port.TagImageAsync(
            imageId, target, CancellationToken.None);

        Assert.Equal(ImageMutationItemStatus.Succeeded, result.Status);
        Assert.Equal((imageId, target), Assert.Single(owner.Calls));
    }

    [Fact]
    public async Task InvalidReferencesAreRejectedBeforeTheSdkCall()
    {
        string[] invalidSources =
        [
            "",
            " ",
            "sha256:short",
            "sha256:ZZZZ",
            "example/web:source"
        ];
        string[] invalidTargets =
        [
            "",
            " ",
            "UPPER/repository:tag",
            "example/web tag:local",
            "example/web",
            "example/web@sha256:" + new string('a', 64),
            "sha256:" + new string('a', 64),
            new string('a', 513) + ":tag"
        ];
        var owner = new FakeImageTagOwner(session);
        var port = new WslcImageMutationPort(new NoopRunner(), session, capabilities, owner);

        foreach (string source in invalidSources)
        {
            await Assert.ThrowsAsync<ArgumentException>(() =>
                port.TagImageAsync(source, "example/web:local", CancellationToken.None));
        }
        foreach (string target in invalidTargets)
        {
            await Assert.ThrowsAsync<ArgumentException>(() =>
                port.TagImageAsync(imageId, target, CancellationToken.None));
        }

        Assert.Empty(owner.Calls);
    }

    [Fact]
    public async Task SdkOwnerForAnotherSessionIsRefusedWithoutACall()
    {
        var owner = new FakeImageTagOwner(session with { Id = 8 });
        var port = new WslcImageMutationPort(new NoopRunner(), session, capabilities, owner);

        var result = await port.TagImageAsync(
            imageId, "example/web:local", CancellationToken.None);

        Assert.Equal(ImageMutationItemStatus.Failed, result.Status);
        Assert.Equal(ImageTagNotSentReasons.OwnerSessionMismatch, result.ErrorCode);
        Assert.Empty(owner.Calls);
    }

    [Fact]
    public async Task SdkOwnerWithSameSessionIdButAnotherNameIsRefusedWithoutACall()
    {
        var owner = new FakeImageTagOwner(session with { Name = "Prod" });
        var port = new WslcImageMutationPort(new NoopRunner(), session, capabilities, owner);

        var result = await port.TagImageAsync(
            imageId, "example/web:local", CancellationToken.None);

        Assert.Equal(ImageMutationItemStatus.Failed, result.Status);
        Assert.Equal(ImageTagNotSentReasons.OwnerSessionMismatch, result.ErrorCode);
        Assert.Empty(owner.Calls);
    }

    [Theory]
    [InlineData(ImageTagNotSentReasons.SessionGone)]
    [InlineData(ImageTagNotSentReasons.OwnerBusy)]
    [InlineData(ImageTagNotSentReasons.NotSent)]
    public async Task AnOwnerThatStopsBeforeSendingIsAFailureThatSentNothing(string reason)
    {
        var owner = new FakeImageTagOwner(session) { BeforeSending = new ImageTagNotSentException(reason) };
        var port = new WslcImageMutationPort(new NoopRunner(), session, capabilities, owner);

        var result = await port.TagImageAsync(
            imageId, "example/web:local", CancellationToken.None);

        Assert.Equal((ImageMutationItemStatus.Failed, reason), (result.Status, result.ErrorCode));
        Assert.Empty(owner.Sent);
    }

    [Fact]
    public async Task AnOwnerThatThrowsAfterSendingIsNotJudgedByThePort()
    {
        var failure = new InvalidOperationException("The SDK call came back with an error.");
        var owner = new FakeImageTagOwner(session) { AfterSending = failure };
        var port = new WslcImageMutationPort(new NoopRunner(), session, capabilities, owner);

        // The call may have gone out, so the exception goes on to the service, which asks the list.
        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            port.TagImageAsync(imageId, "example/web:local", CancellationToken.None));

        Assert.Same(failure, thrown);
        Assert.Single(owner.Sent);
    }

    [Fact]
    public async Task InvalidReferenceIsRejectedBeforeTheMissingOwnerIsNoticed()
    {
        var port = new WslcImageMutationPort(new NoopRunner(), session, capabilities);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            port.TagImageAsync(imageId, "example/web", CancellationToken.None));
    }

    [Fact]
    public async Task SdkOwnerValidatesReferencesBeforeItsSdkCall()
    {
        int calls = 0;
        var owner = new SdkImageTagOwner(
            session,
            (_, _, _) => calls++);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            owner.TagImageAsync("not-a-digest", "example/web:local", CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            owner.TagImageAsync(imageId, "example/web", CancellationToken.None));

        Assert.Equal(0, calls);
    }

    [Theory]
    [InlineData("Example/web:local")]
    [InlineData("sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData("example/web:local@sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public async Task SdkOwnerRejectsOwnerOnlyInvalidTargetsBeforeItsSdkCall(
        string targetReference)
    {
        int calls = 0;
        var owner = new SdkImageTagOwner(
            session,
            (_, _, _) => calls++);

        var error = await Assert.ThrowsAsync<ArgumentException>(() =>
            owner.TagImageAsync(imageId, targetReference, CancellationToken.None));

        Assert.Equal("targetReference", error.ParamName);
        Assert.Equal(0, calls);
    }

    [Theory]
    [InlineData(
        "registry.example:5000/team/web:local",
        "registry.example:5000/team/web",
        "local")]
    [InlineData("web:1.0-rc_1", "web", "1.0-rc_1")]
    public async Task SdkOwnerPassesExactRepositoryAndTagToTheSdkCall(
        string targetReference,
        string expectedRepository,
        string expectedTag)
    {
        var calls = new List<(string ImageId, string Repository, string Tag)>();
        var owner = new SdkImageTagOwner(
            session,
            (exactImageId, repository, tag) =>
                calls.Add((exactImageId, repository, tag)));

        var result = await owner.TagImageAsync(
            imageId, targetReference, CancellationToken.None);

        Assert.Equal(ImageMutationItemStatus.Succeeded, result.Status);
        Assert.Equal(
            (imageId, expectedRepository, expectedTag),
            Assert.Single(calls));
    }

    [Fact]
    public void SdkOwnerRejectsNullSdkSession()
    {
        var error = Assert.Throws<ArgumentNullException>(() =>
            new SdkImageTagOwner(session, (Microsoft.WSL.Containers.Session)null!));

        Assert.Equal("session", error.ParamName);
    }

    [Fact]
    public async Task SdkOwnerRejectsNullTargetWithoutAnNre()
    {
        var owner = new SdkImageTagOwner(
            session,
            (_, _, _) => throw new InvalidOperationException("SDK must not be called."));

        var error = await Assert.ThrowsAsync<ArgumentException>(() =>
            owner.TagImageAsync(imageId, null!, CancellationToken.None));

        Assert.Equal("targetReference", error.ParamName);
    }

    [Fact]
    public async Task CancellationAfterValidationPreventsTheSdkDispatch()
    {
        using var cancellation = new CancellationTokenSource();
        int calls = 0;
        Assert.True(ImageUsage.IsFullDigest(imageId));
        Assert.True(ImageReferenceValidator.IsValid("example/web:local"));
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ImageTagOwnerDispatch.RunAsync(
                () =>
                {
                    calls++;
                    return new(ImageMutationItemStatus.Succeeded);
                },
                cancellation.Token));

        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task CancellationImmediatelyBeforeInnerCheckPreventsTheSdkDispatch()
    {
        using var cancellation = new CancellationTokenSource();
        int calls = 0;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ImageTagOwnerDispatch.RunAsync(
                () =>
                {
                    calls++;
                    return new(ImageMutationItemStatus.Succeeded);
                },
                cancellation.Cancel,
                cancellation.Token));

        Assert.Equal(0, calls);
    }

    [Fact]
    public void ProductionCapabilityPinsKeepTheRouteDark()
    {
        string compactServices = RegexWhitespace(
            SourceTree.Read(@"src\PodWin.App\AppServices.cs"));
        string port = SourceTree.Read(@"src\PodWin.Core\WslcImageMutationPort.cs");
        string adapter = SourceTree.Read(@"src\PodWin.App\SdkImageTagOwner.cs");

        Assert.Contains(
            "private static bool SupportsImageTag => #if PODWIN_UI_SMOKE true; #else " +
            "ImageTagQualification.IsHostQualified( HostArchitecture.Current(), Environment.OSVersion.Version.Build, " +
            "WslcSdk.PackageVersion); #endif",
            compactServices,
            StringComparison.Ordinal);
        // No kind of PC is qualified, so the entry stays hidden in production. Only the interface-test build counts as proven.
        Assert.Empty(ImageTagQualification.QualifiedHosts);
        // The table is the one switch. The port has no second one: it sends through the owner that it was given, or sends nothing.
        Assert.Null(typeof(WslcImageMutationPort).Assembly.GetType("PodWin.Core.WslcImageTagQualification"));
        Assert.DoesNotContain("sdkTagQualified", port, StringComparison.Ordinal);
        Assert.DoesNotContain("IsQualified", port, StringComparison.Ordinal);
        Assert.Contains(
            "ImageTagOwnerDispatch.RunAsync",
            RegexWhitespace(adapter),
            StringComparison.Ordinal);
        Assert.Contains(
            "session.TagImage(new TagImageOptions(exactImageId, repository, tag))",
            RegexWhitespace(adapter),
            StringComparison.Ordinal);
    }

    private static string RegexWhitespace(string value) =>
        System.Text.RegularExpressions.Regex.Replace(value, @"\s+", " ").Trim();

    private sealed class FakeImageTagOwner(RuntimeSession target) : IImageTagOwner
    {
        /// <summary>Every call that reached the owner.</summary>
        public List<(string Source, string Target)> Calls { get; } = [];

        /// <summary>The calls that went out to WSLc: the ones that did not stop before sending.</summary>
        public List<(string Source, string Target)> Sent { get; } = [];

        public RuntimeSession Target { get; } = target;
        public Exception? BeforeSending { get; init; }
        public Exception? AfterSending { get; init; }

        public Task<ImageMutationPortResult> TagImageAsync(
            string exactImageId,
            string targetReference,
            CancellationToken cancellationToken)
        {
            Calls.Add((exactImageId, targetReference));
            if (BeforeSending is not null)
                throw BeforeSending;
            Sent.Add((exactImageId, targetReference));
            if (AfterSending is not null)
                throw AfterSending;
            return Task.FromResult(
                new ImageMutationPortResult(ImageMutationItemStatus.Succeeded));
        }
    }

    private sealed class NoopRunner : ICommandRunner
    {
        public Task<CommandResult> RunAsync(
            IReadOnlyList<string> arguments,
            CancellationToken cancellationToken) =>
            throw new InvalidOperationException("CLI must not run for the SDK tag route.");
    }
}

using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ContainerRunViewModelTests
{
    private const string imageId =
        "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private static readonly ImageSummary image = new(imageId, "synthetic/run", "latest", "1");
    private static readonly RuntimeSession target = new(7, "owned");
    private static readonly RuntimeCapabilityContext capabilities = new(
        "3.0.4", "3.0.4", WslcSdk.PackageVersion, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);

    [Fact]
    public void ParserPreservesLiteralArgumentsAndToleratesOneTrailingLineBreak()
    {
        var model = Create();
        model.Name = "demo";
        model.ArgumentsText = "a b\r\n  c  \n";

        Assert.True(model.IsRunEnabled);
        Assert.Collection(
            model.Plan!.Command,
            argument => Assert.Equal("a b", argument),
            argument => Assert.Equal("  c  ", argument));
    }

    [Fact]
    public void ParserPreservesPaddingAtCrlfLfAndUnterminatedFinalArgument()
    {
        Assert.Collection(
            ContainerRunViewModel.ParseArguments("  a  \r\n  b  "),
            argument => Assert.Equal("  a  ", argument),
            argument => Assert.Equal("  b  ", argument));
        Assert.Collection(
            ContainerRunViewModel.ParseArguments("  a  \n  b  "),
            argument => Assert.Equal("  a  ", argument),
            argument => Assert.Equal("  b  ", argument));
    }

    [Theory]
    [InlineData("first\n\nthird")]
    [InlineData("\n")]
    [InlineData("first\n\n")]
    [InlineData("sh\r\r-c\recho ok")]
    [InlineData("\r")]
    [InlineData("first\r\r")]
    [InlineData("first\r\r\nthird")]
    public void ParserRejectsInteriorOrEmptyArgumentLines(string value)
    {
        var model = new ContainerRunViewModel(LocalizationTests.English, image, target,
            capabilities with { Channel = RuntimeChannel.Store });
        model.Name = "demo";

        model.ArgumentsText = value;

        Assert.Null(model.Plan);
        Assert.False(model.IsRunEnabled);
        Assert.Null(model.ReviewContent);
        Assert.Contains(model.Errors, error => error.Code == RunConfigurationErrorCode.CommandArgumentEmpty);
        Assert.Matches(@"^Line \d is blank\. Enter an argument or remove the line\.$", model.Messages.Arguments);
        Assert.Equal(model.Messages.Arguments, model.ReviewHint);
    }

    [Fact]
    public void ParserSplitsOnLineBreaksAndNeverOnSpaces()
    {
        Assert.Collection(
            ContainerRunViewModel.ParseArguments("left\rright"),
            argument => Assert.Equal("left", argument),
            argument => Assert.Equal("right", argument));
        Assert.Collection(
            ContainerRunViewModel.ParseArguments("sh\r-c\r  echo ok  \r"),
            argument => Assert.Equal("sh", argument),
            argument => Assert.Equal("-c", argument),
            argument => Assert.Equal("  echo ok  ", argument));
        Assert.Collection(
            ContainerRunViewModel.ParseArguments("left right\ntwo"),
            argument => Assert.Equal("left right", argument),
            argument => Assert.Equal("two", argument));
    }

    [Fact]
    public void ValidationIsRecomputedOnEveryFormEdit()
    {
        var model = Create();
        Assert.Null(model.Plan);

        model.Name = "demo";
        Assert.NotNull(model.Plan);

        model.PublishPort = true;
        Assert.Null(model.Plan);

        model.HostPort = 8080;
        model.ContainerPort = 80;
        Assert.Equal(new OrdinaryRunPort("127.0.0.1", 8080, 80), model.Plan!.Port);

        model.HostPort = 8081;
        Assert.Equal(new OrdinaryRunPort("127.0.0.1", 8081, 80), model.Plan!.Port);

        model.ContainerPort = 81;
        Assert.Equal(new OrdinaryRunPort("127.0.0.1", 8081, 81), model.Plan!.Port);

        model.PublishPort = false;
        Assert.Null(model.Plan!.Port);
    }

    [Fact]
    public void ReviewContentUsesLiteralPlanArgumentsAndClearsWithInvalidName()
    {
        var model = Create();
        model.Name = "demo";
        model.ArgumentsText = "printf\nhello world";

        Assert.NotNull(model.Plan);
        var review = Assert.IsType<ConsentContent>(model.ReviewContent);
        var arguments = Assert.Single(
            review.Fields,
            field => field.Label == "Arguments");

        Assert.Equal("printf" + Environment.NewLine + "hello world", arguments.Value);
        Assert.True(arguments.Monospace);
        Assert.DoesNotContain("run", arguments.Value, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("--name", arguments.Value, StringComparison.OrdinalIgnoreCase);

        model.Name = "";

        Assert.Null(model.Plan);
        Assert.Null(model.ReviewContent);
    }

    [Fact]
    public void RunRequiresAValidPlanAndAnAvailableCapability()
    {
        var unavailable = Create(false);
        unavailable.Name = "demo";

        Assert.NotNull(unavailable.Plan);
        Assert.False(unavailable.IsRunEnabled);

        var available = Create();
        available.Name = "demo";
        Assert.True(available.IsRunEnabled);
    }

    [Fact]
    public async Task CancelAtFormOrReviewPreventsInventoryAndOwnerCalls()
    {
        var model = Create();
        model.Name = "demo";
        var owner = new RecordingRunOwner();
        var inventoryReads = 0;
        Task<Inventory> ReadInventory(RuntimeSession _, CancellationToken __)
        {
            inventoryReads++;
            return Task.FromResult(new Inventory([], [image], DateTimeOffset.UtcNow));
        }

        Assert.True(model.ConfirmReview());
        model.CancelForm();
        Assert.Null(model.ConfirmedPlan);
        Assert.False(model.IsReviewConfirmed);
        Assert.Null(await model.ExecuteConfirmedAsync(
            ReadInventory, owner.RunContainerAsync, CancellationToken.None));

        Assert.True(model.ConfirmReview());
        model.CancelReview();
        Assert.Null(model.ConfirmedPlan);
        Assert.False(model.IsReviewConfirmed);
        Assert.Null(await model.ExecuteConfirmedAsync(
            ReadInventory, owner.RunContainerAsync, CancellationToken.None));

        Assert.Equal(0, inventoryReads);
        Assert.Equal(0, owner.Calls);
    }

    [Fact]
    public async Task ConfirmedPlanIsRevalidatedAndThenDispatched()
    {
        var model = Create();
        model.Name = "demo";
        Assert.True(model.ConfirmReview());
        var owner = new RecordingRunOwner();
        var reads = 0;

        var result = await model.ExecuteConfirmedAsync(
            (_, _) =>
            {
                reads++;
                return Task.FromResult(new Inventory([], [image], DateTimeOffset.UtcNow));
            },
            owner.RunContainerAsync,
            CancellationToken.None);

        Assert.Equal(1, reads);
        Assert.Equal(1, owner.Calls);
        Assert.Equal(OrdinaryContainerRunOutcome.Running, result!.Outcome);
    }

    [Fact]
    public void EditingAfterConfirmationInvalidatesTheCapturedPlan()
    {
        var model = Create();
        model.Name = "demo";
        Assert.True(model.ConfirmReview());

        model.Name = "other";

        Assert.Null(model.ConfirmedPlan);
        Assert.False(model.IsReviewConfirmed);
    }

    [Fact]
    public void ChannelCapabilityIsAdditiveAndProductionPresetsExposeRun()
    {
        var existing = new PodWinChannelCapabilities(RuntimeChannel.Direct, true);
        var run = new PodWinChannelCapabilities(RuntimeChannel.Direct, false, true);

        Assert.True(existing.SupportsImageTag);
        Assert.False(existing.SupportsContainerRun);
        Assert.True(run.SupportsContainerRun);
        Assert.True(run.ShowsContainerRun);
        Assert.True(PodWinChannelCapabilities.Direct.SupportsContainerRun);
        Assert.True(PodWinChannelCapabilities.Direct.ShowsContainerRun);
        Assert.True(PodWinChannelCapabilities.Store.SupportsContainerRun);
        Assert.True(PodWinChannelCapabilities.Store.ShowsContainerRun);
    }

    private static ContainerRunViewModel Create(bool available = true) =>
        new(LocalizationTests.English, image, target, capabilities, available);

    private sealed class RecordingRunOwner : IContainerRunOwner
    {
        public int Calls { get; private set; }

        public Task<OrdinaryContainerRunResult> RunContainerAsync(
            OrdinaryContainerRunPlan plan,
            CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new OrdinaryContainerRunResult(
                OrdinaryContainerRunOutcome.Running,
                OrdinaryContainerRunFailure.None,
                "container-1",
                null,
                null));
        }
    }
}

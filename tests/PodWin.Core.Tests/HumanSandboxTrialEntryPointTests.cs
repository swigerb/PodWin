using System.Collections.Immutable;
using System.Xml.Linq;
using Microsoft.Extensions.DependencyInjection;
using PodWin.App;
using PodWin.Core;
using PodWin.Core.Contracts;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class HumanSandboxTrialEntryPointTests
{
    [Fact]
    public async Task ConsentIsClosedBeforeTheResultDialogCanOpen()
    {
        var dialogOpen = false;
        var harness = TrialHarness.Create();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Confirmation.BeforeAccept = async token =>
        {
            dialogOpen = true;
            entered.TrySetResult();
            await release.Task.WaitAsync(token);
            dialogOpen = false;
        };

        var launch = HumanSandboxTrialLaunchFlow.RunAndShowResultAsync(
            harness.ViewModel, harness.Reference, new(),
            () => dialogOpen,
            (_, _) =>
            {
                Assert.False(dialogOpen);
                Assert.NotNull(harness.ViewModel.Result);
                Assert.Equal(1, harness.Manager.ExecuteCalls);
                return Task.FromResult(true);
            },
            CancellationToken.None);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(dialogOpen);
        release.TrySetResult();

        Assert.Equal(HumanSandboxTrialLaunchOutcome.Presented, await launch);
        Assert.Equal(1, harness.Confirmation.Calls);
        Assert.Equal(1, harness.Manager.CreateCalls);
        Assert.Equal(1, harness.Manager.ExecuteCalls);
    }

    [Fact]
    public async Task ADialogAlreadyOpenBlocksTheRun()
    {
        var harness = TrialHarness.Create();
        var showed = false;

        var outcome = await HumanSandboxTrialLaunchFlow.RunAndShowResultAsync(
            harness.ViewModel, harness.Reference, new(),
            () => true,
            (_, _) => { showed = true; return Task.FromResult(true); },
            CancellationToken.None);

        Assert.Equal(HumanSandboxTrialLaunchOutcome.BlockedByDialog, outcome);
        Assert.Equal(0, harness.Confirmation.Calls);
        Assert.Equal(0, harness.Manager.CreateCalls);
        Assert.False(showed);
    }

    [Fact]
    public void ReferenceSelectionPrefersDigestAndNeverFallsBackToTheLocalId()
    {
        const string id = "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        var digest = "example/image@sha256:bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
        var image = new ImageSummary(id, "example/image", "stable", "1 MB");
        var selected = HumanSandboxTrialImage.From(image, Inspect(id, digest));
        Assert.True(HumanSandboxTrialLaunchFlow.TrySelectReference(selected, out var reference));
        Assert.Equal(digest, reference);

        var tagged = HumanSandboxTrialImage.From(image);
        Assert.True(HumanSandboxTrialLaunchFlow.TrySelectReference(tagged, out reference));
        Assert.Equal("example/image:stable", reference);

        var dangling = HumanSandboxTrialImage.From(
            new ImageSummary(id, "<none>", "<none>", "1 MB"));
        Assert.False(HumanSandboxTrialLaunchFlow.TrySelectReference(dangling, out reference));
        Assert.Null(reference);
        Assert.NotEqual(id, reference);
    }

    [Fact]
    public void ImagesEntryPointUsesTheFlowExactReferenceFocusAndNonStacking()
    {
        var page = SourceTree.Read(@"src\PodWin.App\ImagesPage.xaml");
        var code = SourceTree.Read(@"src\PodWin.App\ImagesPage.xaml.cs");
        var shell = SourceTree.Read(@"src\PodWin.App\ShellPages.cs");
        var main = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs");
        var xaml = XDocument.Parse(page);
        var action = xaml.Descendants().Single(element =>
            (string?)element.Attribute(XName.Get("Uid",
                "http://schemas.microsoft.com/winfx/2006/xaml")) == "ImageTryInSandboxAction");

        Assert.Equal("{x:Bind TryInSandboxAutomationId}",
            (string?)action.Attribute("AutomationProperties.AutomationId"));
        Assert.Equal("TryInSandbox_Click", (string?)action.Attribute("Click"));
        Assert.Contains("pages.InspectImageAsync(row.Image, lifetime)", code);
        Assert.Contains("HumanSandboxTrialLaunchFlow.TrySelectReference(image, out reference)", code);
        Assert.Contains("trialEntryPoint.TryRunAsync", code);
        Assert.Contains("RunAndShowResultAsync(", code);
        var click = MethodBody(code, "private async void TryInSandbox_Click", "private async Task TryInSandboxAsync");
        var run = MethodBody(code, "private async Task TryInSandboxAsync", "private async void HumanSandboxTrialResult_Click");
        Assert.Contains("trialEntryPoint.TryRunAsync", click);
        // The page asks the registry again before it sends a person back to Stop, because a sandbox can end by itself.
        Assert.Contains("trialResult.RefreshAsync(", click);
        Assert.Contains("trialResult.IsRunning", click);
        Assert.DoesNotContain("trialResult.CanStop", click);
        Assert.Contains("ContentDialogPresenter.IsShowing(root)", run);
        Assert.Contains("new HumanSandboxTrialDialog(", code);
        Assert.Contains("HumanSandboxTrialLaunchFlow.InlineStatusKey(outcome)", code);
        Assert.Contains("RestoreImageDetailsFocus(row)", run);
        Assert.Contains("UpdateTrialResultAffordance();", run);
        Assert.DoesNotMatch(@"\.\s*RunCommand\b", code);
        Assert.Contains("dialog.Opened += (_, _) => opened = true", code);
        Assert.Contains("HumanSandboxTrialLaunchFlow.WasPresented(accepted, opened)", code);
        var recovery = MethodBody(
            code, "private async void HumanSandboxTrialResult_Click", "private async Task<bool> ShowTrialResultAsync");
        Assert.DoesNotContain("CreateHumanSandboxTrial", recovery);
        Assert.DoesNotContain("RunCommand", recovery);
        Assert.DoesNotContain("RunAsync", recovery);
        Assert.Contains("trialResult.OpenAsync", recovery);
        var inventory = MethodBody(
            code, "private void Images_PropertyChanged", "private void Pull_PropertyChanged");
        Assert.DoesNotContain("HumanSandboxTrialResultButton", inventory);
        var affordance = MethodBody(
            code, "private void UpdateTrialResultAffordance", "private async void Remove_Click");
        Assert.Contains("var visible = trialResult.HasTrial;", affordance);
        Assert.Contains("visible ? Visibility.Visible : Visibility.Collapsed", affordance);
        Assert.Contains("CreateHumanSandboxTrial", shell);
        Assert.Contains("CreateHumanSandboxTrial = createHumanSandboxTrial", main);
        var flow = SourceTree.Read(@"src\PodWin.Presentation\HumanSandboxTrialLaunchFlow.cs");
        Assert.Equal(1, flow.Split(
            "trial.RunCommand.ExecuteAsync(null)", StringSplitOptions.None).Length - 1);
        Assert.DoesNotContain(".Cancel(", flow);
        Assert.False(HumanSandboxTrialLaunchFlow.WasPresented(true, false));
        var ready = LocalizationTests.English.GetString("HumanSandboxTrialReady");
        Assert.NotEqual(ready, LocalizationTests.English.GetString(
            HumanSandboxTrialLaunchFlow.InlineStatusKey(
                HumanSandboxTrialLaunchOutcome.NotPresented)));
        Assert.NotEqual(ready, LocalizationTests.English.GetString(
            HumanSandboxTrialLaunchFlow.InlineStatusKey(
                HumanSandboxTrialLaunchOutcome.BlockedByDialog)));
        var automationIds = xaml.Descendants()
            .Select(element => (string?)element.Attribute("AutomationProperties.AutomationId"))
            .Where(id => !string.IsNullOrWhiteSpace(id) &&
                !id.Contains("{x:Bind", StringComparison.Ordinal))
            .Cast<string>()
            .ToArray();
        Assert.Equal(automationIds.Length,
            automationIds.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(1, automationIds.Count(id =>
            id == "HumanSandboxTrialResultButton"));
        Assert.Equal(1, automationIds.Count(id =>
            id == "HumanSandboxTrialProgressHost"));
        Assert.Equal("HumanSandboxTrialResultButton",
            Assert.Single(automationIds, id => id == "HumanSandboxTrialResultButton"));
    }

    [Theory]
    [InlineData("null root")]
    [InlineData("dialog gate refusal")]
    public async Task UnshownResultStaysReachableForEveryPresenterRefusal(string cause)
    {
        var harness = TrialHarness.Create();
        var result = new HumanSandboxTrialResultState();
        var outcome = await HumanSandboxTrialLaunchFlow.RunAndShowResultAsync(
            harness.ViewModel, harness.Reference, result, () => false,
            (_, _) => Task.FromResult(false), CancellationToken.None);
        Assert.Equal(HumanSandboxTrialLaunchOutcome.NotPresented, outcome);
        Assert.True(result.HasTrial);
        Assert.True(result.CanStop);

        Assert.False(await result.OpenAsync((_, _) => Task.FromResult(false)));
        var recovered = await result.OpenAsync((trial, reference) =>
        {
            Assert.Same(harness.ViewModel, trial);
            Assert.Equal(harness.Reference, reference);
            Assert.True(trial.CanStop, cause);
            Assert.True(trial.StopCommand.CanExecute(null), cause);
            return Task.FromResult(true);
        });
        Assert.True(recovered);
        Assert.Equal(1, harness.Confirmation.Calls);
        Assert.Equal(1, harness.Manager.CreateCalls);
        Assert.Equal(1, harness.Manager.ExecuteCalls);
    }

    [Fact]
    public async Task PresentedResultReopensTheSameTrialAndKeepsStopReachable()
    {
        var harness = TrialHarness.Create();
        var result = new HumanSandboxTrialResultState();
        var outcome = await HumanSandboxTrialLaunchFlow.RunAndShowResultAsync(
            harness.ViewModel, harness.Reference, result, () => false,
            (_, _) => Task.FromResult(true), CancellationToken.None);

        Assert.Equal(HumanSandboxTrialLaunchOutcome.Presented, outcome);
        Assert.True(await result.OpenAsync((trial, reference) =>
        {
            Assert.Same(harness.ViewModel, trial);
            Assert.Equal(harness.Reference, reference);
            Assert.True(trial.CanStop);
            Assert.True(trial.StopCommand.CanExecute(null));
            return Task.FromResult(true);
        }));
        Assert.Equal(1, harness.Confirmation.Calls);
        Assert.Equal(1, harness.Manager.CreateCalls);
        Assert.Equal(1, harness.Manager.ExecuteCalls);
    }

    [Fact]
    public async Task ReentryGuardBlocksConcurrentRunAndReleasesAfterSuccess()
    {
        var entryPoint = new HumanSandboxTrialEntryPoint();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var first = entryPoint.TryRunAsync(async () =>
        {
            calls++;
            entered.TrySetResult();
            await release.Task;
        });
        await entered.Task;

        Assert.False(await entryPoint.TryRunAsync(() => { calls++; return Task.CompletedTask; }));
        release.TrySetResult();
        Assert.True(await first);
        Assert.Equal(1, calls);
        Assert.True(await entryPoint.TryRunAsync(() =>
        {
            calls++;
            return Task.CompletedTask;
        }));
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task ReentryGuardReleasesAfterThrowingRun()
    {
        var entryPoint = new HumanSandboxTrialEntryPoint();
        var calls = 0;

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            entryPoint.TryRunAsync(() =>
            {
                calls++;
                throw new InvalidOperationException("synthetic");
            }));

        Assert.True(await entryPoint.TryRunAsync(() =>
        {
            calls++;
            return Task.CompletedTask;
        }));
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task AppLifetimeCancellationAfterRunSkipsPresentation()
    {
        using var lifetime = new CancellationTokenSource();
        var harness = TrialHarness.Create();
        harness.Manager.OnExecute = lifetime.Cancel;
        var result = new HumanSandboxTrialResultState();
        var showed = false;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            HumanSandboxTrialLaunchFlow.RunAndShowResultAsync(
                harness.ViewModel, harness.Reference, result, () => false,
                (_, _) => { showed = true; return Task.FromResult(true); },
                lifetime.Token));

        Assert.False(showed);
        Assert.False(result.HasTrial);
        Assert.NotNull(harness.ViewModel.Result);
    }

    [Fact]
    public async Task FactoryIsComposedInBothChannelsAndReturnsFreshAttachedTrials()
    {
        var production = SourceTree.Read(
            @"src\PodWin.App\AppServices.Sandboxes.cs").ReplaceLineEndings("\n");
        var smoke = SourceTree.Read(@"src\PodWin.App\AppServices.cs").ReplaceLineEndings("\n");
        var composition = SourceTree.Read(@"src\PodWin.App\HumanSandboxTrialComposition.cs");
        Assert.Contains("services.AddTransient<HumanSandboxTrialViewModel>();\n" +
            "        services.AddHumanSandboxTrialFactory();", production);
        Assert.Contains("services.AddTransient<HumanSandboxTrialViewModel>();\n" +
            "        services.AddHumanSandboxTrialFactory();", smoke);
        Assert.Contains("viewModel.AttachConfirmation(", composition);

        var confirmation = new Confirmation();
        var services = new ServiceCollection();
        services.AddSingleton<ISandboxManager, CompositionManager>();
        services.AddSingleton(new AgentSandboxSession());
        services.AddSingleton<IAgentSandboxDialogs>(new Dialogs());
        services.AddSingleton<IAgentSandboxDispatcher>(new InlineDispatcher());
        services.AddSingleton<AgentSandboxConsent>();
        services.AddSingleton<IUiStrings>(LocalizationTests.English);
        services.AddSingleton(PodWinChannelCapabilities.Direct);
        services.AddSingleton<IHumanSandboxTrialConfirmation>(confirmation);
        services.AddSingleton<IHumanSandboxTrialAvailability>(
            FakeQualifiedHumanSandboxTrialAvailability.Instance);
        services.AddTransient<HumanSandboxTrialViewModel>();
        services.AddHumanSandboxTrialFactory();
        await using var provider = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

        var factory = provider.GetRequiredService<Func<HumanSandboxTrialViewModel>>();
        var first = factory();
        var second = factory();
        Assert.NotSame(first, second);
        Assert.True(first.IsAvailable);
        Assert.True(second.IsAvailable);
        Assert.Equal("Ready to run the bounded sandbox trial.", first.Status);
    }

    // Each trial is a fresh view model, so what the launch remembers lives in the one memory that the factory shares: the command
    // that was chosen last, and the sandbox that holds the slot.
    [Fact]
    public async Task TrialsOfTheFactoryShareTheLastChoiceAndTheSandboxThatHoldsTheSlot()
    {
        var confirmation = new ChoosingConfirmation(SandboxTrialProbeId.DiskSpace);
        var manager = new CompositionManager();
        var services = new ServiceCollection();
        services.AddSingleton<ISandboxManager>(manager);
        services.AddSingleton(new AgentSandboxSession());
        services.AddSingleton<IAgentSandboxDialogs>(new Dialogs());
        services.AddSingleton<IAgentSandboxDispatcher>(new InlineDispatcher());
        services.AddSingleton<AgentSandboxConsent>();
        services.AddSingleton<IUiStrings>(LocalizationTests.English);
        services.AddSingleton(PodWinChannelCapabilities.Direct);
        services.AddSingleton<IHumanSandboxTrialConfirmation>(confirmation);
        services.AddSingleton<IHumanSandboxTrialAvailability>(FakeQualifiedHumanSandboxTrialAvailability.Instance);
        services.AddTransient<HumanSandboxTrialViewModel>();
        services.AddHumanSandboxTrialFactory();
        await using var provider = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        var factory = provider.GetRequiredService<Func<HumanSandboxTrialViewModel>>();
        HumanSandboxTrialViewModel Next()
        {
            var trial = factory();
            trial.SelectedImage = new("sha256:" + new string('a', 64), "registry.example/pod", "latest", []);
            return trial;
        }

        var first = Next();
        await first.RunAsync(CancellationToken.None);
        Assert.False(first.HasError);
        Assert.Equal<SandboxTrialProbeId>([SandboxTrialProbeId.LinuxRelease], confirmation.Offered);

        // The sandbox of the first trial still runs, so the second one says so and shows no review.
        var second = Next();
        await second.RunAsync(CancellationToken.None);
        Assert.True(second.HasError);
        Assert.Equal(LocalizationTests.English.GetString("ImagesTrialResultStillLive"), second.Status);
        Assert.Single(confirmation.Offered);
        Assert.Equal(1, manager.CreateCalls);

        // When nothing holds the slot, the next review starts with the command that was chosen last.
        manager.Forget();
        await Next().RunAsync(CancellationToken.None);
        Assert.Equal<SandboxTrialProbeId>(
            [SandboxTrialProbeId.LinuxRelease, SandboxTrialProbeId.DiskSpace], confirmation.Offered);
    }

    [Fact]
    public void ProgressAndResourcesStayLocalizedAccessibleAndNonCancelable()
    {
        var progress = XDocument.Parse(SourceTree.Read(
            @"src\PodWin.App\HumanSandboxTrialProgressView.xaml"));
        Assert.Contains(progress.Descendants(), element =>
            element.Name.LocalName == "TextBlock" &&
            (string?)element.Attribute("Text") == "{x:Bind ViewModel.Status, Mode=OneWay}");
        Assert.Contains(progress.Descendants(), element =>
            (string?)element.Attribute("AutomationProperties.AutomationId") ==
            "HumanSandboxTrialRunProgress");
        Assert.Equal("{x:Bind ViewModel.IsBusy, Mode=OneWay}",
            (string?)progress.Descendants().Single(element =>
                (string?)element.Attribute("AutomationProperties.AutomationId") ==
                "HumanSandboxTrialRunProgress").Attribute("IsIndeterminate"));
        Assert.DoesNotContain(progress.Descendants(), element => element.Name.LocalName == "Button");
        foreach (var locale in new[] { "de-DE", "en-US", "es-ES", "fr-FR", "ja-JP" })
        {
            var resources = XDocument.Load(Path.Combine(
                SourceTree.Root(), "src", "PodWin.App", "Strings", locale, "Resources.resw"));
            foreach (var key in new[] { "ImageTryInSandboxAction.Text",
                         "ImageTryInSandboxAction.AutomationProperties.Name", "ImagesTrialResolvingReference",
                         "ImagesTrialRunInProgress", "ImagesTrialReferenceUnavailable",
                         "ImagesTrialDialogOpen", "ImagesTrialResultNotPresented",
                         "ImagesTrialResultStillLive", "ImagesTrialResultOpen.Content",
                         "ImagesTrialResultOpen.AutomationProperties.Name", "ImagesTrialResultOpen.AccessKey",
                         "ImagesTrialProgressHost.AutomationProperties.Name", "HumanSandboxTrialProgress.AutomationProperties.Name",
                         "HumanSandboxTrialRunProgress.AutomationProperties.Name" })
                Assert.True(resources.Root!.Elements("data").Any(element =>
                    (string?)element.Attribute("name") == key &&
                    !string.IsNullOrWhiteSpace((string?)element.Element("value"))), $"{locale}: {key}");
        }
    }

    private static ImageInspect Inspect(string id, string digest) => new()
    { Id = id, RepoDigests = [digest], Parent = "", Comment = "", Created = "", Author = "", Architecture = "", Os = "", Size = 0 };

    private static string MethodBody(string source, string start, string end)
    {
        var first = source.IndexOf(start, StringComparison.Ordinal);
        Assert.True(first >= 0);
        var last = source.IndexOf(end, first + start.Length, StringComparison.Ordinal);
        Assert.True(last >= 0);
        return source[first..last];
    }

    private sealed class TrialHarness(
        CompositionManager manager, TrialConfirmation confirmation, HumanSandboxTrialViewModel viewModel)
    {
        public string Reference { get; } = "registry.example/pod:latest";
        public CompositionManager Manager { get; } = manager;
        public TrialConfirmation Confirmation { get; } = confirmation;
        public HumanSandboxTrialViewModel ViewModel { get; } = viewModel;

        public static TrialHarness Create()
        {
            var manager = new CompositionManager();
            var consent = new AgentSandboxConsent(
                new AgentSandboxSession(), new Dialogs(), new InlineDispatcher());
            var confirmation = new TrialConfirmation();
            var viewModel = new HumanSandboxTrialViewModel(
                manager, consent, LocalizationTests.English, PodWinChannelCapabilities.Direct,
                availability: FakeQualifiedHumanSandboxTrialAvailability.Instance);
            viewModel.AttachConfirmation(confirmation);
            viewModel.SelectedImage = new(
                "sha256:" + new string('a', 64), "registry.example/pod", "latest", []);
            return new(manager, confirmation, viewModel);
        }
    }

    private sealed class TrialConfirmation : IHumanSandboxTrialConfirmation
    {
        public int Calls { get; private set; }
        public Func<CancellationToken, Task>? BeforeAccept { get; set; }

        public async Task<HumanSandboxTrialProposal?> ConfirmAsync(
            HumanSandboxTrialProposal proposal, CancellationToken token)
        {
            Calls++;
            if (BeforeAccept is not null)
                await BeforeAccept(token);
            token.ThrowIfCancellationRequested();
            return proposal;
        }
    }

    private sealed class Confirmation : IHumanSandboxTrialConfirmation
    {
        public Task<HumanSandboxTrialProposal?> ConfirmAsync(
            HumanSandboxTrialProposal proposal, CancellationToken token) =>
            Task.FromResult<HumanSandboxTrialProposal?>(null);
    }

    // Confirms the proposal for one fixed command, as a person who picks that command in the review does.
    private sealed class ChoosingConfirmation(SandboxTrialProbeId choice) : IHumanSandboxTrialConfirmation
    {
        public List<SandboxTrialProbeId> Offered { get; } = [];

        public Task<HumanSandboxTrialProposal?> ConfirmAsync(
            HumanSandboxTrialProposal proposal, CancellationToken token)
        {
            Offered.Add(proposal.Probe!.Id);
            var chosen = proposal.Choices.Single(item => item.Probe?.Id == choice);
            chosen.OnProbeChosen?.Invoke(chosen.Probe!);
            return Task.FromResult<HumanSandboxTrialProposal?>(chosen);
        }
    }

    private sealed class CompositionManager : ISandboxManager, ISandboxUserOperations
    {
        private static readonly Guid returnedId =
            Guid.Parse("abcdefab-cdef-cdef-cdef-abcdefabcdef");
        private SandboxInstance? snapshot;
        public event EventHandler? Changed { add { } remove { } }
        public int CreateCalls { get; private set; }
        public int ExecuteCalls { get; private set; }
        public Action? OnExecute { get; set; }
        // As a registry that no longer lists the sandbox, for example after it was removed.
        public void Forget() => snapshot = null;
        public Task<SandboxInstance> CreateAsync(SandboxConfig config, CancellationToken token) => throw new NotSupportedException();
        public Task<ExecResult> ExecuteAsync(Guid id, ImmutableArray<string> command, CancellationToken token) => throw new NotSupportedException();
        public Task<ImmutableArray<SandboxInstance>> ListAsync(CancellationToken token) =>
            Task.FromResult(snapshot is null ? [] : ImmutableArray.Create(snapshot));
        public Task KillAsync(Guid id, CancellationToken token) => Task.CompletedTask;
        public Task DestroyAsync(Guid id, CancellationToken token) => Task.CompletedTask;
        public async Task<SandboxInstance> CreateAsync(
            SandboxUserApproval approval, CancellationToken token)
        {
            CreateCalls++;
            await using var lease = approval.Consume(
                SandboxOperation.Create, approval.Config, Guid.NewGuid(), [], token);
            snapshot = Instance(SandboxState.Running);
            return snapshot;
        }
        public async Task<ExecResult> ExecuteAsync(
            SandboxUserApproval approval, CancellationToken token)
        {
            ExecuteCalls++;
            await using var lease = approval.Consume(
                SandboxOperation.Execute, approval.Config, approval.Id!.Value,
                approval.Argv, token);
            OnExecute?.Invoke();
            return new(0, "NAME=PodWin", "", false);
        }
        public Task DestroyAsync(SandboxUserApproval approval, CancellationToken token) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        private static SandboxInstance Instance(SandboxState state) => new(
            returnedId, "container", state, DateTimeOffset.UnixEpoch,
            DateTimeOffset.UnixEpoch, null);
    }

    private sealed class Dialogs : IAgentSandboxDialogs
    {
        public Task<bool> ConfirmEnableAsync(CancellationToken token) => Task.FromResult(false);
        public Task<bool> ConfirmOperationAsync(SandboxOperation operation, SandboxConfig config, Guid id,
            ImmutableArray<string> argv, CancellationToken token) => Task.FromResult(false);
    }

    private sealed class InlineDispatcher : IAgentSandboxDispatcher
    { public bool TryEnqueue(Action action) { action(); return true; } }
}

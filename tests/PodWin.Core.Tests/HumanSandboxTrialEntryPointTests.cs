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
        var events = new List<string>();

        var shown = await HumanSandboxTrialLaunchFlow.RunAndShowResultAsync(
            async () =>
            {
                Assert.False(dialogOpen);
                events.Add("run-start");
                dialogOpen = true;
                await Task.Yield();
                dialogOpen = false;
                events.Add("run-complete");
            },
            () => dialogOpen,
            () => { Assert.False(dialogOpen); events.Add("result"); return Task.CompletedTask; },
            CancellationToken.None);

        Assert.True(shown);
        Assert.Equal(["run-start", "run-complete", "result"], events);
    }

    [Fact]
    public async Task ADialogAlreadyOpenBlocksTheRun()
    {
        var ran = false;
        var showed = false;

        var shown = await HumanSandboxTrialLaunchFlow.RunAndShowResultAsync(
            () => { ran = true; return Task.CompletedTask; },
            () => true,
            () => { showed = true; return Task.CompletedTask; },
            CancellationToken.None);

        Assert.False(shown);
        Assert.False(ran);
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
        Assert.Contains("ContentDialogPresenter.IsShowing(root)", code);
        Assert.Contains("new HumanSandboxTrialDialog(", code);
        Assert.Contains("HumanSandboxTrialLaunchFlow.InlineStatusKey(outcome)", code);
        Assert.Contains("RestoreImageDetailsFocus(row)", code);
        Assert.DoesNotContain("RunCommand.Cancel", code);
        Assert.Contains("CreateHumanSandboxTrial", shell);
        Assert.Contains("CreateHumanSandboxTrial = createHumanSandboxTrial", main);
    }

    [Fact]
    public async Task UnavailableReasonsStillReachTheResultSurface()
    {
        foreach (var reason in new[] { "missing pullable reference", "slot busy",
                     "runtime not qualified", "confirmation unavailable", "channel unavailable" })
        {
            string? observed = null;
            var shown = await HumanSandboxTrialLaunchFlow.RunAndShowResultAsync(
                () => Task.CompletedTask,
                () => false,
                () => { observed = reason; return Task.CompletedTask; },
                CancellationToken.None);

            Assert.True(shown);
            Assert.Equal(reason, observed);
        }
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
                         "ImagesTrialProgressHost.AutomationProperties.Name", "HumanSandboxTrialProgress.AutomationProperties.Name",
                         "HumanSandboxTrialRunProgress.AutomationProperties.Name" })
                Assert.True(resources.Root!.Elements("data").Any(element =>
                    (string?)element.Attribute("name") == key &&
                    !string.IsNullOrWhiteSpace((string?)element.Element("value"))), $"{locale}: {key}");
        }
    }

    private static ImageInspect Inspect(string id, string digest) => new()
    { Id = id, RepoDigests = [digest], Parent = "", Comment = "", Created = "", Author = "", Architecture = "", Os = "", Size = 0 };

    private sealed class Confirmation : IHumanSandboxTrialConfirmation
    {
        public Task<HumanSandboxTrialProposal?> ConfirmAsync(
            HumanSandboxTrialProposal proposal, CancellationToken token) =>
            Task.FromResult<HumanSandboxTrialProposal?>(null);
    }

    private sealed class CompositionManager : ISandboxManager, ISandboxUserOperations
    {
        public event EventHandler? Changed { add { } remove { } }
        public Task<SandboxInstance> CreateAsync(SandboxConfig config, CancellationToken token) => throw new NotSupportedException();
        public Task<ExecResult> ExecuteAsync(Guid id, ImmutableArray<string> command, CancellationToken token) => throw new NotSupportedException();
        public Task<ImmutableArray<SandboxInstance>> ListAsync(CancellationToken token) => Task.FromResult(ImmutableArray<SandboxInstance>.Empty);
        public Task KillAsync(Guid id, CancellationToken token) => Task.CompletedTask;
        public Task DestroyAsync(Guid id, CancellationToken token) => Task.CompletedTask;
        public Task<SandboxInstance> CreateAsync(SandboxUserApproval approval, CancellationToken token) => throw new NotSupportedException();
        public Task<ExecResult> ExecuteAsync(SandboxUserApproval approval, CancellationToken token) => throw new NotSupportedException();
        public Task DestroyAsync(SandboxUserApproval approval, CancellationToken token) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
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

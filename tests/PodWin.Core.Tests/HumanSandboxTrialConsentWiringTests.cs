using System.Collections.Immutable;
using PodWin.Core;
using PodWin.Core.Contracts;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class HumanSandboxTrialConsentWiringTests
{
    [Fact]
    public void AppConsentUsesTheExistingDialogPresenterAndReturnsOnlyTheExactProposal()
    {
        var consent = SourceTree.Read(@"src\PodWin.App\AgentSandboxes\WinUiSandboxConsent.cs")
            .ReplaceLineEndings("\n");

        Assert.Contains("IHumanSandboxTrialConfirmation", consent, StringComparison.Ordinal);
        Assert.Contains("ContentDialogPresenter.ConfirmAsync(\n            xamlRoot, proposal.Confirmation",
            consent, StringComparison.Ordinal);
        Assert.Contains("HumanSandboxTrialConfirmationDecision.Select(\n            review.Current, xamlRoot is not null, accepted,\n            xamlRoot is not null && ReferenceEquals(root?.Invoke(), xamlRoot));",
            consent, StringComparison.Ordinal);
        Assert.Contains("nameof(IHumanSandboxTrialConfirmation)", consent, StringComparison.Ordinal);
        Assert.Contains("dialog.DefaultButton = Microsoft.UI.Xaml.Controls.ContentDialogButton.Close",
            consent, StringComparison.Ordinal);
        Assert.DoesNotContain("dialog.DefaultButton = Microsoft.UI.Xaml.Controls.ContentDialogButton.Primary",
            consent, StringComparison.Ordinal);
        Assert.Contains("DefaultButton = ContentDialogButton.Close",
            SourceTree.Read(@"src\PodWin.App\ContentDialogPresenter.cs"), StringComparison.Ordinal);

        var confirmMethod = ExtractMember(consent,
            "public async Task<HumanSandboxTrialProposal?> ConfirmAsync(");
        Assert.Equal(1, Count(confirmMethod, "return"));
        Assert.Equal(1, Count(confirmMethod, "ConfirmAsync("));
        Assert.Equal(1, Count(confirmMethod, "Select("));
        Assert.DoesNotContain("if (xamlRoot is null)", confirmMethod, StringComparison.Ordinal);
        // Only the proposal that the review shows when the person accepts can be confirmed, never the one that it started with.
        Assert.Contains("return HumanSandboxTrialConfirmationDecision.Select(\n            review.Current, xamlRoot is not null, accepted,\n            xamlRoot is not null && ReferenceEquals(root?.Invoke(), xamlRoot));",
            confirmMethod, StringComparison.Ordinal);
        Assert.Contains("var review = new HumanSandboxTrialReviewChoice(proposal);", confirmMethod, StringComparison.Ordinal);
        Assert.Contains("HumanSandboxTrialReview.Attach(dialog, review, strings);", confirmMethod, StringComparison.Ordinal);
        Assert.DoesNotContain("Select(\n            proposal,", confirmMethod, StringComparison.Ordinal);
        Assert.Equal(2, Count(confirmMethod, "accepted ="));
        Assert.Equal(1, Count(confirmMethod, "xamlRoot ="));
        Assert.Contains("throw new SandboxCapabilityUnavailableException(",
            confirmMethod, StringComparison.Ordinal);
    }

    private static string ExtractMember(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0);
        var openBrace = source.IndexOf('{', start);
        Assert.True(openBrace >= 0);
        var depth = 0;
        for (var index = openBrace; index < source.Length; index++)
        {
            if (source[index] == '{')
                depth++;
            else if (source[index] == '}' && --depth == 0)
                return source[(openBrace + 1)..index];
        }
        throw new Xunit.Sdk.XunitException("The ConfirmAsync member did not have a balanced brace body.");
    }

    private static int Count(string text, string value)
    {
        var count = 0;
        var index = 0;
        while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += value.Length;
        }
        return count;
    }

    [Fact]
    public void MissingRootAndNonAcceptingDialogNeverReturnApproval()
    {
        var proposal = new HumanSandboxTrialProposal(
            new SandboxConfig("registry.example/trial:latest", new NetworkPolicy([]), new SandboxLimits()),
            ["cat", "/etc/os-release"],
            AgentMcpText.Enable(LocalizationTests.English));

        Assert.Null(HumanSandboxTrialConfirmationDecision.Select(
            proposal, hadRoot: false, accepted: true, rootUnchanged: true));
        Assert.Null(HumanSandboxTrialConfirmationDecision.Select(
            proposal, hadRoot: true, accepted: false, rootUnchanged: true));
        Assert.Null(HumanSandboxTrialConfirmationDecision.Select(
            proposal, hadRoot: true, accepted: true, rootUnchanged: false));
        Assert.Same(proposal, HumanSandboxTrialConfirmationDecision.Select(
            proposal, hadRoot: true, accepted: true, rootUnchanged: true));
    }

    [Fact]
    public async Task DeclinedDismissedAndCanceledConfirmationDispatchNothing()
    {
        var manager = new WiringManager();
        var declined = new WiringConfirmation();
        var viewModel = ViewModel(manager, declined);
        viewModel.SelectedImage = Image();

        await viewModel.RunAsync(CancellationToken.None);
        Assert.Equal(0, manager.CreateCalls);

        using var cancellation = new CancellationTokenSource();
        declined.Action = () => cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => viewModel.RunAsync(cancellation.Token));
        Assert.Equal(0, manager.CreateCalls);
    }

    private static HumanSandboxTrialViewModel ViewModel(
        ISandboxManager manager, IHumanSandboxTrialConfirmation confirmation) =>
        new(manager,
            new AgentSandboxConsent(new AgentSandboxSession(), new RefusingDialogs(),
                new InlineDispatcher()),
            LocalizationTests.English, PodWinChannelCapabilities.Direct, confirmation,
            FakeQualifiedHumanSandboxTrialAvailability.Instance);

    private static HumanSandboxTrialImage Image() => new(
        "sha256:" + new string('a', 64), "registry.example/pod", "latest", []);

    private sealed class WiringConfirmation : IHumanSandboxTrialConfirmation
    {
        public Action? Action { get; set; }
        public Task<HumanSandboxTrialProposal?> ConfirmAsync(
            HumanSandboxTrialProposal proposal, CancellationToken token)
        {
            Action?.Invoke();
            token.ThrowIfCancellationRequested();
            return Task.FromResult<HumanSandboxTrialProposal?>(null);
        }
    }

    private sealed class RefusingDialogs : IAgentSandboxDialogs
    {
        public Task<bool> ConfirmEnableAsync(CancellationToken token) => Task.FromResult(false);
        public Task<bool> ConfirmOperationAsync(SandboxOperation operation, SandboxConfig config,
            Guid id, ImmutableArray<string> argv, CancellationToken token) => Task.FromResult(false);
    }

    private sealed class InlineDispatcher : IAgentSandboxDispatcher
    {
        public bool TryEnqueue(Action action) { action(); return true; }
    }

    private sealed class WiringManager : ISandboxManager, ISandboxUserOperations
    {
        public event EventHandler? Changed { add { } remove { } }
        public int CreateCalls { get; private set; }
        public Task<SandboxInstance> CreateAsync(SandboxUserApproval approval, CancellationToken token)
        {
            CreateCalls++;
            throw new NotSupportedException();
        }
        public Task<SandboxInstance> CreateAsync(SandboxConfig config, CancellationToken token) =>
            throw new NotSupportedException();
        public Task<ExecResult> ExecuteAsync(SandboxUserApproval approval, CancellationToken token) =>
            throw new NotSupportedException();
        public Task<ExecResult> ExecuteAsync(Guid id, ImmutableArray<string> command,
            CancellationToken token) => throw new NotSupportedException();
        public Task<ImmutableArray<SandboxInstance>> ListAsync(CancellationToken token) =>
            Task.FromResult<ImmutableArray<SandboxInstance>>([]);
        public Task KillAsync(Guid id, CancellationToken token) => Task.CompletedTask;
        public Task DestroyAsync(Guid id, CancellationToken token) => Task.CompletedTask;
        public Task DestroyAsync(SandboxUserApproval approval, CancellationToken token) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

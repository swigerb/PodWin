using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class RetainedSandboxStorageWiringTests
{
    [Fact]
    public void ProductionAndNativeSmokeGraphsRegisterTheSameUiOnlyService()
    {
        var production = SourceTree.Read(@"src\PodWin.App\AppServices.Sandboxes.cs");
        var app = SourceTree.Read(@"src\PodWin.App\AppServices.cs");
        var smoke = app[(app.IndexOf("#else", StringComparison.Ordinal) < 0 ? 0 :
            app.IndexOf("#else", StringComparison.Ordinal))..];
        Assert.Contains("services.AddSingleton<IRetainedSandboxStore>(_ => new PrivateSessionStorage.RetainedSandboxStore(",
            production, StringComparison.Ordinal);
        Assert.Contains("services.AddSingleton<IRetainedSandboxStorageReporter, RetainedSandboxStorageDiagnostics>();",
            production, StringComparison.Ordinal);
        Assert.Contains("services.AddSingleton<RetainedSandboxStorageService>();", production, StringComparison.Ordinal);
        Assert.Contains("services.AddSingleton<RetainedSandboxStorageViewModel>();", production, StringComparison.Ordinal);
        Assert.Contains("services.AddSingleton<IRetainedSandboxStore>(p => " +
            "p.GetRequiredService<NativeSmokeSandboxServices>());", smoke, StringComparison.Ordinal);
        Assert.Contains("services.AddSingleton<RetainedSandboxStorageService>();", smoke, StringComparison.Ordinal);
        Assert.Contains("services.AddSingleton<RetainedSandboxStorageViewModel>();", smoke, StringComparison.Ordinal);
        Assert.DoesNotContain("IRetainedSandboxStorageReporter", smoke, StringComparison.Ordinal);
    }

    [Fact]
    public void PageOwnsDialogAttachmentAndRemovalHasOneCaller()
    {
        var page = SourceTree.Read(@"src\PodWin.App\AgentSandboxesPage.xaml.cs")
            .ReplaceLineEndings("\n");
        Assert.Contains("retained.AttachConfirmation(new RetainedStorageConfirmation(this));",
            page, StringComparison.Ordinal);
        Assert.Contains("retained.AttachConfirmation(null);", page, StringComparison.Ordinal);
        Assert.Contains("retained.OperationEnded += RetainedStorage_OperationEnded;",
            page, StringComparison.Ordinal);
        Assert.Contains("retained.OperationEnded -= RetainedStorage_OperationEnded;",
            page, StringComparison.Ordinal);
        Assert.Contains("DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low", page, StringComparison.Ordinal);
        Assert.Contains("RetainedSandboxStorageItemViewModel.RemoveAutomationId(id)", page,
            StringComparison.Ordinal);
        Assert.Contains("FindButton(RetainedStorageList, removeId)", page, StringComparison.Ordinal);
        Assert.Contains("FocusRestorer.Restore(retainedFocus, target)", page, StringComparison.Ordinal);
        Assert.Contains("ContentDialogPresenter.ConfirmAsync(root, content, token)", page, StringComparison.Ordinal);
        var markup = SourceTree.Read(@"src\PodWin.App\AgentSandboxesPage.xaml");
        Assert.Contains("x:Name=\"RetainedStorageRefresh\"", markup, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"RetainedStorageList\"", markup, StringComparison.Ordinal);
        var callers = Directory.EnumerateFiles(Path.Combine(SourceTree.Root(), "src"), "*.cs",
                SearchOption.AllDirectories)
            .Where(path => !path.Contains(@"\bin\") && !path.Contains(@"\obj\"))
            .Select(path => (Path: path, Text: File.ReadAllText(path)))
            .Where(file => file.Text.Contains("RemoveConfirmedAsync(", StringComparison.Ordinal))
            .ToArray();
        Assert.Equal(3, callers.Length);
        Assert.Contains(callers, caller => caller.Path.EndsWith(
            @"src\PodWin.Presentation\RetainedSandboxStorageViewModel.cs", StringComparison.Ordinal));
        Assert.Contains(callers, caller => caller.Path.EndsWith(
            @"src\PodWin.Presentation\RetainedSandboxStorageViewModel.Selection.cs", StringComparison.Ordinal));
    }

    [Fact]
    public void DiagnosticReporterMapsFourFixedEventsInAppendOnlyOrder()
    {
        var names = Enum.GetNames<DiagnosticEvent>();
        Assert.Equal(["SandboxStorageInventoryFailed", "SandboxStorageRemoved",
            "SandboxStorageRemovalIncomplete", "SandboxStorageRemovalFailed"], names[24..28]);
        var reporter = SourceTree.Read(@"src\PodWin.Presentation\RetainedSandboxStorageDiagnostics.cs");
        Assert.DoesNotContain("SandboxId", reporter, StringComparison.Ordinal);
        Assert.DoesNotContain("Bytes", reporter, StringComparison.Ordinal);
    }

    [Fact]
    public void AgentCreateReporterRecordsThenSignalsWithoutRuntimePayload()
    {
        var source = SourceTree.Read(@"src\PodWin.App\AppServices.Sandboxes.cs");
        Assert.Contains("SandboxFailureOperation.AgentCreate", source, StringComparison.Ordinal);
        Assert.Contains("diagnostics.Record(DiagnosticEvent.AgentSandboxCreateFailed, errorCode);",
            source, StringComparison.Ordinal);
        Assert.Contains("session.ReportCreateFailure(cause);", source, StringComparison.Ordinal);
        Assert.Contains(
            "new SandboxFailureReporter(\n                provider.GetRequiredService<LocalDiagnostics>(),\n" +
            "                provider.GetRequiredService<AgentSandboxSession>())",
            source.ReplaceLineEndings("\n"), StringComparison.Ordinal);
    }

    [Fact]
    public void DevelopmentGuideDocumentsTheNativeRetainedStorageScenario()
    {
        var guide = SourceTree.Read(@"docs\development.rst");
        Assert.Contains("``-RetainedStorage`` launches ``--native-smoke-retained-sandbox-storage``",
            guide, StringComparison.Ordinal);
        Assert.Contains("retained-storage-consent-<theme>.png", guide, StringComparison.Ordinal);
        Assert.Contains("no additional calls", guide, StringComparison.Ordinal);
    }
}

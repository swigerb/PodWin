using System.Xml.Linq;
using PodWin.App;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class SessionLaunchVmUnavailableTests
{
    private const string englishMessage =
        "WSLc could not make this session's virtual machine available. PodWin could not confirm the session state. " +
        "Before trying again, check that Virtual Machine Platform is enabled and that Windows has no pending update or restart.";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClassifiedLaunchFailureUsesFixedTextPersistsOwnershipAndRecordsOnce(bool reconnect)
    {
        await using var fixture = new PodWinInventoryFailureFixture(
            PodWinInventoryFailureRoute.ImageList, reconnect);
        await WithDiagnosticsAsync(async (diagnostics, log) =>
        {
            var flow = CreateFlow(fixture, diagnostics);
            flow.AuthorizeConsolidatedConnect();

            var state = reconnect
                ? await flow.ReconnectAsync(fixture.Request, Accept, default)
                : await flow.CreateAsync(fixture.Request, Accept, default);

            Assert.Equal(SessionLaunchFlowState.OutcomeUnknown, state);
            Assert.Equal(SessionState.Unknown, flow.State);
            Assert.Equal(englishMessage, flow.StatusText);
            Assert.Null(flow.RecoveryText);
            Assert.NotNull(fixture.Service.Lifecycle);
            Assert.DoesNotContain("HCS_E_SERVICE_NOT_AVAILABLE", flow.StatusText, StringComparison.Ordinal);
            Assert.DoesNotContain(PodWinInventoryFailureFixture.PrivateSentinel,
                flow.StatusText, StringComparison.Ordinal);

            var persisted = 0;
            var completion = await OwnedSessionCreateCompletionPolicy.CompleteAsync(
                state, false, () => { persisted++; return Task.FromResult(true); },
                () => throw new InvalidOperationException("Should not connect."),
                () => throw new InvalidOperationException("Should not publish connected."), default);

            Assert.Equal(1, persisted);
            Assert.Equal(state, completion.State);
            Assert.Null(completion.ConnectionFailure);
            Assert.Single(log());
            Assert.EndsWith(" SessionVmUnavailable HResult=none", log()[0], StringComparison.Ordinal);
            AssertNoPrivatePayload(log());

            _ = flow.StatusText;
            _ = flow.RecoveryText;
            Assert.Single(log());
        });
    }

    [Fact]
    public async Task ClassifiedCheckStateUsesFixedTextAndRecordsOnce()
    {
        await using var fixture = new PodWinInventoryFailureFixture(PodWinInventoryFailureRoute.ImageList);
        var setup = await fixture.Launch.CreateAsync(fixture.Request, fixture.Request, default);
        Assert.True(setup.Succeeded);
        await WithDiagnosticsAsync(async (diagnostics, log) =>
        {
            var flow = CreateFlow(fixture, diagnostics);

            var state = await flow.ObserveAsync(Accept, default);

            Assert.Equal(SessionLaunchFlowState.OutcomeUnknown, state);
            Assert.Equal(SessionState.Unknown, flow.State);
            Assert.Equal(englishMessage, flow.StatusText);
            Assert.Null(flow.RecoveryText);
            Assert.Single(log());
            AssertNoPrivatePayload(log());
        });
    }

    [Fact]
    public async Task UnclassifiedCommandFailureKeepsGenericRecoveryAndNoDiagnostic()
    {
        const string privateFailure = "PRIVATE_UNCLASSIFIED_STDERR";
        await using var fixture = new PodWinInventoryFailureFixture(
            PodWinInventoryFailureRoute.ImageList, failureStderr: privateFailure);
        await WithDiagnosticsAsync(async (diagnostics, log) =>
        {
            var flow = CreateFlow(fixture, diagnostics);
            flow.AuthorizeConsolidatedConnect();

            var state = await flow.CreateAsync(fixture.Request, Accept, default);

            Assert.Equal(SessionLaunchFlowState.OutcomeUnknown, state);
            Assert.Equal(SessionState.Unknown, flow.State);
            Assert.Equal(LocalizationTests.English.GetString(
                "SessionLaunchOutcomeUnknown"), flow.StatusText);
            Assert.Equal(LocalizationTests.English.GetString(
                "SessionLaunchOutcomeUnknownRecovery"), flow.RecoveryText);
            Assert.Empty(log());
            Assert.DoesNotContain(privateFailure, flow.StatusText, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task LookAlikeServiceTokenKeepsGenericTextAndNoDiagnostic()
    {
        const string lookAlike = "XHCS_E_SERVICE_NOT_AVAILABLE";
        await using var fixture = new PodWinInventoryFailureFixture(
            PodWinInventoryFailureRoute.ImageList, failureStderr: lookAlike);
        await WithDiagnosticsAsync(async (diagnostics, log) =>
        {
            var flow = CreateFlow(fixture, diagnostics);
            flow.AuthorizeConsolidatedConnect();

            var state = await flow.CreateAsync(fixture.Request, Accept, default);

            Assert.Equal(SessionLaunchFlowState.OutcomeUnknown, state);
            Assert.Equal(LocalizationTests.English.GetString(
                "SessionLaunchOutcomeUnknown"), flow.StatusText);
            Assert.Equal(LocalizationTests.English.GetString(
                "SessionLaunchOutcomeUnknownRecovery"), flow.RecoveryText);
            Assert.Empty(log());
        });
    }

    [Fact]
    public void SessionVmUnavailableCopyMatchesEveryApprovedLocale()
    {
        var expected = new Dictionary<string, (string Value, string Feature)>
        {
            ["en-US"] = (englishMessage, "Virtual Machine Platform"),
            ["de-DE"] = (
                "WSLc konnte den virtuellen Computer dieser Sitzung nicht verfügbar machen. PodWin konnte den Sitzungszustand nicht bestätigen. Vor einem erneuten Versuch: Prüfen Sie, ob das Windows-Feature Virtual Machine Platform aktiviert ist und ob in Windows ein Update oder Neustart aussteht.",
                "Virtual Machine Platform"),
            ["es-ES"] = (
                "WSLc no pudo poner a disposición la máquina virtual de esta sesión. PodWin no pudo confirmar el estado de la sesión. Antes de volver a intentarlo, compruebe que la característica Plataforma de máquina virtual está habilitada en Windows y que Windows no tiene ninguna actualización ni reinicio pendiente.",
                "Plataforma de máquina virtual"),
            ["fr-FR"] = (
                "WSLc n'a pas pu rendre disponible la machine virtuelle de cette session. PodWin n'a pas pu confirmer l'état de la session. Avant de réessayer, vérifiez que la fonctionnalité Windows Plateforme de machine virtuelle est activée et qu'aucune mise à jour ni aucun redémarrage Windows n'est en attente.",
                "Plateforme de machine virtuelle"),
            ["ja-JP"] = (
                "WSLc はこのセッションの仮想マシンを利用できる状態にできませんでした。PodWin はセッションの状態を確認できませんでした。もう一度試す前に、Windows の仮想マシン プラットフォームが有効で、保留中の更新または再起動がないことを確認してください。",
                "仮想マシン プラットフォーム"),
        };
        var keySets = new List<HashSet<string>>(expected.Count);

        foreach (var (locale, copy) in expected)
        {
            var path = Path.Combine(
                SourceTree.Root(), "src", "PodWin.App", "Strings", locale, "Resources.resw");
            var values = XDocument.Load(path).Root!.Elements("data")
                .ToDictionary(element => (string)element.Attribute("name")!,
                    element => (string)element.Element("value")!);
            keySets.Add(values.Keys.ToHashSet(StringComparer.Ordinal));

            Assert.Equal(copy.Value, values["SessionLaunchVmUnavailable"]);
            Assert.Contains("WSLc", copy.Value, StringComparison.Ordinal);
            Assert.Contains("PodWin", copy.Value, StringComparison.Ordinal);
            Assert.Contains(copy.Feature, copy.Value, StringComparison.Ordinal);
            if (locale != "en-US")
                Assert.NotEqual(englishMessage, copy.Value);
        }

        Assert.All(keySets, keys => Assert.Equal(2071, keys.Count));
        Assert.All(keySets, keys => Assert.True(keySets[0].SetEquals(keys), "All locale key sets must match."));
    }

    private static SessionLaunchFlowViewModel CreateFlow(
        PodWinInventoryFailureFixture fixture, LocalDiagnostics diagnostics) =>
        new(new OwnedSessionLaunchFlowActions(fixture.Service, fixture.Launch),
            LocalizationTests.English, PodWinChannelCapabilities.Direct, diagnostics);

    private static Task<bool> Accept(SessionLaunchConfirmation confirmation, CancellationToken token) =>
        Task.FromResult(true);

    private static async Task WithDiagnosticsAsync(
        Func<LocalDiagnostics, Func<string[]>, Task> action)
    {
        var directory = Path.Combine(Path.GetTempPath(), "PodWin-vm-diag-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var diagnostics = new LocalDiagnostics(directory);
            await action(diagnostics, () =>
                File.Exists(Path.Combine(directory, "diagnostics.log"))
                    ? File.ReadAllLines(Path.Combine(directory, "diagnostics.log"))
                    : []);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, true);
        }
    }

    private static void AssertNoPrivatePayload(string[] lines)
    {
        var payload = string.Join(Environment.NewLine, lines);
        Assert.DoesNotContain("HCS_E_SERVICE_NOT_AVAILABLE", payload, StringComparison.Ordinal);
        Assert.DoesNotContain(PodWinInventoryFailureFixture.PrivateSentinel, payload, StringComparison.Ordinal);
        Assert.DoesNotContain("PodWin Exact & owned 300-A", payload, StringComparison.Ordinal);
        Assert.DoesNotContain("private-storage", payload, StringComparison.Ordinal);
    }
}

using System.Xml.Linq;

namespace PodWin.Core.Tests;

public class SessionCreateRefusalWiringTests
{
    [Fact]
    public void SdkFactoryRefusesWithTheDistinctExceptionFromTheSharedCapabilityEvaluation()
    {
        var text = ReadRepoFile("src", "PodWin.App", "SdkSessionOwnerFactory.cs");
        var start = text.IndexOf("public void EnsureCreateCapability()", StringComparison.Ordinal);
        Assert.True(start >= 0, "Missing EnsureCreateCapability.");
        var end = text.IndexOf("public ISessionOwner Create(", start, StringComparison.Ordinal);
        Assert.True(end > start, "EnsureCreateCapability must precede Create.");
        var body = text[start..end];
        Assert.Contains("EvaluateCapability(RuntimeOperation.CreateStartEnvironment, channelCapabilities)", body,
            StringComparison.Ordinal);
        Assert.Contains("if (!capability.IsAvailable)", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Architecture", body, StringComparison.Ordinal);
        Assert.Contains("throw new SessionCapabilityUnavailableException(", body, StringComparison.Ordinal);
        Assert.Contains("UnavailableReasons", body, StringComparison.Ordinal);
    }

    [Fact]
    public void SdkFactoryChecksHostBeforeRuntimeReadForCreateStart()
    {
        var text = ReadRepoFile("src", "PodWin.App", "SdkSessionOwnerFactory.cs").ReplaceLineEndings("\n");
        var start = text.IndexOf("public bool IsCreateQualifiedOnHost()", StringComparison.Ordinal);
        Assert.True(start >= 0, "Missing IsCreateQualifiedOnHost.");
        var end = text.IndexOf("public ISessionOwner Create(", start, StringComparison.Ordinal);
        Assert.True(end > start, "IsCreateQualifiedOnHost must precede Create.");
        var body = string.Concat(text[start..end].Where(character => !char.IsWhiteSpace(character)));
        Assert.Equal(
            "publicboolIsCreateQualifiedOnHost()=>RuntimeCapabilities.EvaluateBeforeRuntimeRead(" +
            "CapabilityContext(channelCapabilities),RuntimeOperation.CreateStartEnvironment).IsAvailable;",
            body);
    }

    [Fact]
    public void DefaultFactoryHostCheckIsQualifiedSoOtherFactoriesAreNotRefused()
    {
        ISessionOwnerFactory factory = new DefaultFactory();

        Assert.True(factory.IsCreateQualifiedOnHost());
    }

    [Fact]
    public void PresenterRefusesBeforeTheSetupDialogAndConsent()
    {
        var text = ReadRepoFile("src", "PodWin.App", "Shell", "SessionFlyoutPresenter.cs")
            .ReplaceLineEndings("\n");
        var start = text.IndexOf("public async Task CreateOwnedSessionAsync()", StringComparison.Ordinal);
        Assert.True(start >= 0, "Missing CreateOwnedSessionAsync.");
        var end = text.IndexOf("private async void ReconnectOwnedSession_Click", start, StringComparison.Ordinal);
        Assert.True(end > start);
        var body = text[start..end];
        var refusal = body.IndexOf("sessionFlow.RefuseUnqualifiedCreate()", StringComparison.Ordinal);
        var dialog = body.IndexOf("ConfigureOwnedSessionAsync()", StringComparison.Ordinal);
        var consent = body.IndexOf("sessionFlow.CreateAsync(", StringComparison.Ordinal);
        Assert.True(refusal >= 0, "The create entry must refuse an unqualified host.");
        Assert.True(refusal < dialog && dialog < consent);
    }

    [Fact]
    public void MutantR1PresenterCreateEntryPinsTheClosingGuardAndPrecedence()
    {
        var text = ReadRepoFile("src", "PodWin.App", "Shell", "SessionFlyoutPresenter.cs");
        var start = text.IndexOf("public async Task CreateOwnedSessionAsync()", StringComparison.Ordinal);
        Assert.True(start >= 0, "Missing CreateOwnedSessionAsync.");
        var end = text.IndexOf("private async void ReconnectOwnedSession_Click", start, StringComparison.Ordinal);
        Assert.True(end > start);

        var body = StripWhitespace(text[start..end]);
        Assert.True(body.Contains("if(disposed||callbacks.IsClosing())return;", StringComparison.Ordinal),
            "R1: the create entry must retain the closing guard.");
        Assert.True(
            body.IndexOf("if(sessionFlow.RefuseUnqualifiedCreate()", StringComparison.Ordinal) <
            body.IndexOf("ConfigureOwnedSessionAsync()", StringComparison.Ordinal),
            "R1: a refusal computed in the create entry must precede the setup dialog.");
    }

    [Fact]
    public void MutantR12PresenterCreateEntryPinsTheExactRefusalBlock()
    {
        var text = ReadRepoFile("src", "PodWin.App", "Shell", "SessionFlyoutPresenter.cs");
        var start = text.IndexOf("public async Task CreateOwnedSessionAsync()", StringComparison.Ordinal);
        Assert.True(start >= 0, "Missing CreateOwnedSessionAsync.");
        var end = text.IndexOf("private async void ReconnectOwnedSession_Click", start, StringComparison.Ordinal);
        Assert.True(end > start);

        var body = StripWhitespace(text[start..end]);
        Assert.True(body.Contains(
            "if(sessionFlow.RefuseUnqualifiedCreate()is{}refused){awaitRunOwnedOperationAsync(_=>Task.FromResult(refused));return;}",
            StringComparison.Ordinal),
            "R12: the computed refusal must run the owned operation and return before setup.");
    }

    [Fact]
    public void MutantR3ReconnectPresenterNeverCallsTheCreateRefusal()
    {
        var text = ReadRepoFile("src", "PodWin.App", "Shell", "SessionFlyoutPresenter.cs");
        var start = text.IndexOf("public Task ReconnectOwnedSessionAsync()", StringComparison.Ordinal);
        Assert.True(start >= 0, "Missing ReconnectOwnedSessionAsync.");
        var end = text.IndexOf("private async void ObserveOwnedSession_Click", start, StringComparison.Ordinal);
        Assert.True(end > start);

        var body = text[start..end];
        Assert.True(!body.Contains("RefuseUnqualifiedCreate", StringComparison.Ordinal),
            "R3: Reconnect must never apply the create-host refusal.");
    }

    [Theory]
    [InlineData(28000, RuntimeArchitecture.X64, RuntimeChannel.Direct, true)]
    [InlineData(28000, RuntimeArchitecture.Arm64, RuntimeChannel.Store, true)]
    [InlineData(28100, RuntimeArchitecture.Arm64, RuntimeChannel.Direct, true)]
    [InlineData(26100, RuntimeArchitecture.Arm64, RuntimeChannel.Store, true)]
    [InlineData(26100, RuntimeArchitecture.Unknown, RuntimeChannel.Store, false)]
    [InlineData(26099, RuntimeArchitecture.Arm64, RuntimeChannel.Store, false)]
    [InlineData(26100, RuntimeArchitecture.X64, RuntimeChannel.Unknown, false)]
    [InlineData(26100, RuntimeArchitecture.X64, RuntimeChannel.Store, true)]
    [InlineData(26200, RuntimeArchitecture.X64, RuntimeChannel.Direct, true)]
    public void HostSignalIsDecidedBeforeAnyRuntimeRead(
        int build, RuntimeArchitecture architecture, RuntimeChannel channel, bool expected)
    {
        var capability = RuntimeCapabilities.EvaluateBeforeRuntimeRead(
            new RuntimeCapabilityContext(null, null, WslcSdk.PackageVersion, build, architecture, channel),
            RuntimeOperation.CreateStartEnvironment);

        Assert.Equal(expected, capability.IsAvailable);
    }

    private sealed class DefaultFactory : ISessionOwnerFactory
    {
        public ISessionOwner Create(SessionCreationRequest request, string storagePath) =>
            throw new NotSupportedException();
    }

    [Fact]
    public void NotQualifiedMessageExistsInEveryMaintainedLocale()
    {
        foreach (var language in new[] { "en-US", "de-DE", "es-ES", "fr-FR", "ja-JP" })
        {
            var path = Path.Combine(RepositoryRoot(), "src", "PodWin.App", "Strings", language, "Resources.resw");
            var value = XDocument.Load(path).Root!.Elements("data")
                .Single(element => (string?)element.Attribute("name") == "SessionLaunchNotQualified")
                .Element("value")?.Value;
            Assert.False(string.IsNullOrWhiteSpace(value), language);
        }
    }

    private static string ReadRepoFile(params string[] segments) =>
        File.ReadAllText(Path.Combine([RepositoryRoot(), .. segments]));

    private static string StripWhitespace(string text) =>
        string.Concat(text.Where(character => !char.IsWhiteSpace(character)));

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "global.json")))
                return directory.FullName;
            directory = directory.Parent;
        }
        throw new DirectoryNotFoundException("Repository root not found.");
    }
}

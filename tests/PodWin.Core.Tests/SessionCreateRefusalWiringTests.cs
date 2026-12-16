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

using System.Text.RegularExpressions;

namespace PodWin.Core.Tests.Catalog;

public sealed class CatalogOfflineContractTests
{
    private static readonly Regex networkTypes = new(
        @"System\.Net|HttpClient|HttpMessageHandler|Socket|WebRequest|WebClient|TcpClient|Dns\.",
        RegexOptions.CultureInvariant);

    // Opening Pull image and browsing the starters make no request. The catalog is a file in the package, so no
    // catalog code may name a network type.
    [Fact]
    public void CatalogCodeNamesNoNetworkType()
    {
        var folder = Path.Combine(SourceTree.Root(), "src", "PodWin.Core", "Catalog");
        var files = Directory.GetFiles(folder, "*.cs");

        Assert.NotEmpty(files);
        var offenders = files
            .Where(file => networkTypes.IsMatch(SourceTree.StripCommentsAndLiterals(File.ReadAllText(file))))
            .Select(Path.GetFileName)
            .ToArray();
        Assert.Empty(offenders);
    }
}

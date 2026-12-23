using System.Text.RegularExpressions;
using PodWin.Core.RegistryLookup;

namespace PodWin.Core.Tests.RegistryLookup;

public sealed class RegistryLookupContractTests
{
    private static readonly string[] lookupNames =
    [
        "PodWin.Core.RegistryLookup", "RegistryLookups", "IRegistryLookup", "IMcrRegistry", "IDockerHubRegistry",
        "IQuayRegistry", "RegistryLookupException", "RegistryTagResult", "RegistryRepositoryResult", "DockerHubPullAllowance"
    ];

    private static readonly Regex logging = new(
        @"\b(ILogger\w*|LoggerMessage|Microsoft\.Extensions\.Logging|Console|Debug|Trace|EventSource|DiagnosticSource|LocalDiagnostics|DiagnosticEvent)\b",
        RegexOptions.CultureInvariant);

    private static readonly Regex disk = new(
        @"\b(File|Directory|FileInfo|DirectoryInfo|FileStream|StreamReader|StreamWriter|IsolatedStorageFile|FileSystemWatcher)\b|GetTempPath|GetFolderPath",
        RegexOptions.CultureInvariant);

    private static readonly string[] sourcePatterns = ["*.cs", "*.xaml"];

    private static string[] LookupFiles()
    {
        var files = Directory.GetFiles(
            Path.Combine(SourceTree.Root(), "src", "PodWin.Core", "RegistryLookup"), "*.cs", SearchOption.AllDirectories);
        Assert.NotEmpty(files);
        return files;
    }

    // Part 2 replaces this guard with one that proves the first-use notice comes before the first request.
    [Fact]
    public void NoPodWinCodeOutsideTheLookupsCallsThemYet()
    {
        var root = SourceTree.Root();
        var source = Path.Combine(root, "src");
        var own = Path.Combine(source, "PodWin.Core", "RegistryLookup") + Path.DirectorySeparatorChar;

        var offenders = sourcePatterns
            .SelectMany(pattern => Directory.EnumerateFiles(source, pattern, SearchOption.AllDirectories))
            .Where(path => !path.Contains(@"\bin\") && !path.Contains(@"\obj\") && !path.StartsWith(own, StringComparison.OrdinalIgnoreCase))
            .Where(path => File.ReadAllText(path) is var text && lookupNames.Any(name => text.Contains(name, StringComparison.Ordinal)))
            .Select(path => Path.GetRelativePath(root, path))
            .ToArray();

        Assert.Empty(offenders);
    }

    [Fact]
    public void TheLookupCodeLogsNothing()
    {
        var offenders = LookupFiles()
            .Where(file => logging.IsMatch(SourceTree.StripCommentsAndLiterals(File.ReadAllText(file))))
            .Select(Path.GetFileName)
            .ToArray();

        Assert.Empty(offenders);
    }

    [Fact]
    public void TheLookupCodeKeepsNothingOnDisk()
    {
        var offenders = LookupFiles()
            .Where(file => disk.IsMatch(SourceTree.StripCommentsAndLiterals(File.ReadAllText(file))))
            .Select(Path.GetFileName)
            .ToArray();

        Assert.Empty(offenders);
    }

    [Fact]
    public void EveryAddressInTheLookupCodeIsHttpsOnAHostOfThePolicy()
    {
        var hosts = string.Join('|', RegistryHttp.Hosts.Select(Regex.Escape));
        var allowed = new Regex($@"https://(?:{hosts})(?=[/""?#])", RegexOptions.CultureInvariant);
        var anyAddress = new Regex("https?://", RegexOptions.CultureInvariant);

        foreach (var file in LookupFiles())
        {
            var text = File.ReadAllText(file);
            Assert.True(
                anyAddress.Count(text) == allowed.Count(text),
                $"{Path.GetFileName(file)} has an address that is not HTTPS on a host of the policy.");
        }
    }

    [Fact]
    public void DockerHubKeepsNoAddressHeaderAndHasNoSearchAddress()
    {
        var all = string.Join('\n', LookupFiles().Select(File.ReadAllText));
        Assert.DoesNotContain("ratelimit-source", all, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ratelimit-ip", all, StringComparison.OrdinalIgnoreCase);

        var hub = File.ReadAllText(Path.Combine(SourceTree.Root(), "src", "PodWin.Core", "RegistryLookup", "DockerHubRegistry.cs"));
        var addresses = Regex.Matches(hub, @"https://[^""\s]+").Select(match => match.Value).ToArray();
        Assert.NotEmpty(addresses);
        Assert.DoesNotContain(addresses, address => address.Contains("search", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void CreatingTheLookupsAndReadingWhatTheyCanDoMakesNoRequest()
    {
        using var fixture = new LookupFixture();

        Assert.Equal(new RegistryCapabilities(CanSearch: true, CanFilterTags: true), fixture.Lookups.Mcr.Capabilities);
        // Docker's published specification has no search and no tag filter, only paging.
        Assert.Equal(new RegistryCapabilities(CanSearch: false, CanFilterTags: false), fixture.Lookups.DockerHub.Capabilities);
        // Quay.io documents the search and the tag filter filter_tag_name.
        Assert.Equal(new RegistryCapabilities(CanSearch: true, CanFilterTags: true), fixture.Lookups.Quay.Capabilities);

        Assert.Empty(fixture.Handler.Requests);
    }

    // Docker documents page and page_size for a tag list and nothing else, so no other parameter may be used.
    [Fact]
    public void DockerHubAsksForATagListOnlyWithTheParametersThatItsSpecificationDocuments()
    {
        var hub = File.ReadAllText(Path.Combine(SourceTree.Root(), "src", "PodWin.Core", "RegistryLookup", "DockerHubRegistry.cs"));
        var tagListAddresses = Regex.Matches(hub, @"https://hub\.docker\.com/[^""\s]*\?[^""\s]*").Select(match => match.Value).ToArray();

        Assert.NotEmpty(tagListAddresses);
        var names = tagListAddresses
            .SelectMany(address => address[(address.IndexOf('?') + 1)..].Split('&'))
            .Select(pair => pair.Split('=')[0])
            .Distinct()
            .Order()
            .ToArray();
        Assert.Equal(["page", "page_size"], names);
    }
}

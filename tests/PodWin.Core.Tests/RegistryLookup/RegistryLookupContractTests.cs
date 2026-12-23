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

        Assert.True(fixture.Lookups.Mcr.Capabilities.CanSearch);
        Assert.False(fixture.Lookups.DockerHub.Capabilities.CanSearch);
        Assert.True(fixture.Lookups.Quay.Capabilities.CanSearch);

        Assert.Empty(fixture.Handler.Requests);
    }
}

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

    // Two classes call the lookups: the picker, and the check for updates. The files that name them are these, the two that hold what they
    // return, the one that hands them over and the two registrations: the app's, which makes the real ones, and NativeSmoke's,
    // which makes fakes that answer from memory.
    [Fact]
    public void OnlyAFewFilesOutsideTheLookupsNameThemAndOnlyTwoViewModelsCallThem()
    {
        var root = SourceTree.Root();
        var source = Path.Combine(root, "src");
        var own = Path.Combine(source, "PodWin.Core", "RegistryLookup") + Path.DirectorySeparatorChar;
        var outside = sourcePatterns
            .SelectMany(pattern => Directory.EnumerateFiles(source, pattern, SearchOption.AllDirectories))
            .Where(path => !path.Contains(@"\bin\") && !path.Contains(@"\obj\") && !path.StartsWith(own, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        var named = outside
            .Where(path => lookupNames.Any(name => File.ReadAllText(path).Contains(name, StringComparison.Ordinal)))
            .Select(path => Path.GetRelativePath(root, path))
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(
            [
                @"src\PodWin.App\AppServices.ImagePicker.cs",
                @"src\PodWin.App\NativeSmokeRegistries.cs",
                @"src\PodWin.Presentation\ImagePickerLiveModels.cs",
                @"src\PodWin.Presentation\ImagePickerViewModel.Lookups.cs",
                @"src\PodWin.Presentation\ImageRegistries.cs",
                @"src\PodWin.Presentation\ImageUpdatesViewModel.cs"
            ],
            named);

        // A lookup is called with its arguments. The picker's own Search has none, so the dialog's calls of it are not lookups.
        var calls = new Regex(@"\.(SearchAsync|ListTagsAsync|GetTagAsync|GetPlatformsAsync)\(\s*[^\s)]|\.GetPullAllowanceAsync\(", RegexOptions.CultureInvariant);
        var callers = outside
            .Where(path => calls.IsMatch(SourceTree.StripCommentsAndLiterals(File.ReadAllText(path))))
            .Select(path => Path.GetRelativePath(root, path))
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(
            [@"src\PodWin.Presentation\ImagePickerViewModel.Lookups.cs", @"src\PodWin.Presentation\ImageUpdatesViewModel.cs"], callers);
    }

    // The check for updates asks nothing before the person selects Check, and never a registry that the policy blocks.
    [Fact]
    public void TheCheckForUpdatesReachesALookupInOneMethodAfterItAskedThePolicy()
    {
        var text = File.ReadAllText(Path.Combine(SourceTree.Root(), "src", "PodWin.Presentation", "ImageUpdatesViewModel.cs"));
        var code = SourceTree.StripCommentsAndLiterals(text);

        Assert.Equal(1, Regex.Count(code, @"\.Lookup\b"));
        Assert.Equal(1, Regex.Count(code, @"\.GetTagAsync\("));
        Assert.True(code.IndexOf("Refusal(source)", StringComparison.Ordinal) is var refusal and >= 0 &&
            refusal < code.IndexOf(".Lookup", StringComparison.Ordinal));
    }

    // The registry of a lookup is read in one place, and that is the method that first asks whether the person allowed it.
    [Fact]
    public void TheLookupOfARegistryIsReachedOnlyThroughTheMethodThatChecksThePermissionFirst()
    {
        var text = File.ReadAllText(Path.Combine(SourceTree.Root(), "src", "PodWin.Presentation", "ImagePickerViewModel.Lookups.cs"));
        var code = SourceTree.StripCommentsAndLiterals(text);
        var start = code.IndexOf("Task<LookupOutcome<T>> LookupAsync<T>(", StringComparison.Ordinal);
        var end = code.IndexOf("private void StopRunning()", StringComparison.Ordinal);

        Assert.True(start > 0 && end > start);
        var gate = code[start..end];
        Assert.Equal(1, Regex.Count(code, @"\bregistry\.Lookup\b"));
        Assert.Equal(1, Regex.Count(gate, @"\bregistry\.Lookup\b"));
        Assert.True(gate.IndexOf("IsAllowed(registry)", StringComparison.Ordinal) is var allowed and >= 0 &&
            allowed < gate.IndexOf("registry.Lookup", StringComparison.Ordinal));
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

        Assert.Equal(new RegistryCapabilities(CanSearch: true, CanFilterTags: true, CanReadDigest: true), fixture.Lookups.Mcr.Capabilities);
        // Docker's published specification has no search and no tag filter, only paging.
        Assert.Equal(new RegistryCapabilities(CanSearch: false, CanFilterTags: false), fixture.Lookups.DockerHub.Capabilities);
        // Quay.io documents the search and the tag filter filter_tag_name.
        Assert.Equal(new RegistryCapabilities(CanSearch: true, CanFilterTags: true, CanReadDigest: true), fixture.Lookups.Quay.Capabilities);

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

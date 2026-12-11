using System.Text.RegularExpressions;

namespace PodWin.Core.Tests;

public sealed class ReleaseStringGuardTests
{
    [Fact]
    public void PackagedSupportAndResourcesHaveNoHardCodedReleaseStrings()
    {
        var regex = new Regex(@"\bPodWin\s+1(?:\.\d+)*\b", RegexOptions.IgnoreCase);
        var support = SourceTree.Read("SUPPORT.rst");

        Assert.DoesNotMatch(regex, support);

        var stringsRoot = Path.Combine(SourceTree.Root(), "src", "PodWin.App", "Strings");
        var resourceFiles = Directory.EnumerateFiles(stringsRoot, "Resources.resw",
            SearchOption.AllDirectories);

        Assert.NotEmpty(resourceFiles);
        foreach (var resourceFile in resourceFiles)
            Assert.DoesNotMatch(regex, File.ReadAllText(resourceFile));
    }
}

using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PodWin.Core.Tests;

public sealed class WslcSdkTests
{
    [Fact]
    public void CodeNamesThePackageVersionThatIsRestored()
    {
        var pin = Assert.Single(
            XDocument.Parse(SourceTree.Read("Directory.Packages.props")).Descendants("PackageVersion"),
            item => (string?)item.Attribute("Include") == "Microsoft.WSL.Containers");
        Assert.Equal(WslcSdk.PackageVersion, (string?)pin.Attribute("Version"));
    }

    [Fact]
    public void RuntimeContextsTakeTheSdkVersionFromOnePlace()
    {
        // In every runtime context the SDK version sits next to the Windows build or the architecture.
        var literal = new Regex(
            @"""\d+\.\d+\.\d+""\s*,\s*(?:(?:System\.)?Environment\.OSVersion|\d{5}\b)|" +
            @"HostArchitecture\.Current\(\)\s*,\s*""\d+\.\d+");
        var source = Path.Combine(SourceTree.Root(), "src");
        var offenders = Directory.EnumerateFiles(source, "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj"))
            .Where(file => literal.IsMatch(File.ReadAllText(file)))
            .Select(file => Path.GetRelativePath(source, file));
        Assert.Empty(offenders);
    }
}

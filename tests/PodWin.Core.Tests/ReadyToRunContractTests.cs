using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PodWin.Core.Tests;

public sealed class ReadyToRunContractTests
{
    // The release uses "dotnet build", so only the check of the packaged files proves that the compiled ones arrive there.
    [Fact]
    public void ThePayloadCheckRequiresNativeCodeInExactlyTheFilesThatTheStoreBuildCompiles()
    {
        var project = XDocument.Parse(SourceTree.Read("src/PodWin.App/PodWin.App.csproj"));
        var compiled = Assert.Single(project.Descendants("_PodWinCompiledFile")).Attribute("Include")!.Value.Split(';');
        var enabled = Assert.Single(project.Descendants("PublishReadyToRun"));
        Assert.Equal("true", enabled.Value);
        Assert.Equal("'$(PodWinChannel)' == 'Store'", enabled.Parent!.Attribute("Condition")!.Value);

        var check = Regex.Match(
            SourceTree.Read("tools/Test-StorePayload.ps1"), @"\(#403\)\.\s+foreach \(\$name in (?<names>[^)]+)\)");
        Assert.True(check.Success);
        Assert.Equal(compiled, check.Groups["names"].Value.Split(", ").Select(name => name.Trim('\'')));
    }
}

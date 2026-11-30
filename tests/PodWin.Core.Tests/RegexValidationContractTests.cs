using System.Text.RegularExpressions;

namespace PodWin.Core.Tests;

public sealed class RegexValidationContractTests
{
    private static DirectoryInfo Root()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine([directory.FullName, "PodWin.slnx"])))
                return directory;
        }
        throw new DirectoryNotFoundException("PodWin.slnx");
    }

    [Fact]
    public void CoreValidatorsNeverUseTheStaticRegexIsMatchOverload()
    {
        var core = Path.Combine([Root().FullName, "src", "PodWin.Core"]);
        var offenders = new DirectoryInfo(core).EnumerateFiles("*.cs", SearchOption.AllDirectories)
            .Where(file => !file.FullName.Split(Path.DirectorySeparatorChar).Any(part => part is "obj" or "bin"))
            .Where(file => Regex.IsMatch(File.ReadAllText(file.FullName), @"Regex\.IsMatch\s*\("))
            .Select(file => file.Name).ToArray();
        Assert.Empty(offenders);
    }

    [Theory]
    [InlineData("alpine", true)]
    [InlineData("registry.example.com:5000/team/app:1.2.3", true)]
    [InlineData("repo@sha256:0000000000000000000000000000000000000000000000000000000000000000", true)]
    [InlineData("Upper/Case", false)]
    [InlineData("repo//double", false)]
    [InlineData("repo:", false)]
    [InlineData("", false)]
    public void ImageReferenceValidatorKeepsItsGrammarAfterTheRegexIsCached(string value, bool valid) =>
        Assert.Equal(valid, ImageReferenceValidator.IsValid(value));
}

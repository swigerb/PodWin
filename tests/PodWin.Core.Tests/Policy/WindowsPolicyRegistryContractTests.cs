using System.Text.RegularExpressions;

namespace PodWin.Core.Tests.Policy;

public sealed class WindowsPolicyRegistryContractTests
{
    private static readonly Regex writes = new(
        @"SetValue|CreateSubKey|DeleteValue|DeleteSubKey|writable\s*:\s*true|ReadWriteSubTree|Registry\.(?:CurrentUser|LocalMachine|ClassesRoot|Users)|RegistryHive\.(?!LocalMachine)",
        RegexOptions.CultureInvariant);

    [Fact]
    public void ThePolicyKeyIsOpenedInTheSixtyFourBitViewForReadingOnly()
    {
        var source = SourceTree.ReadCode(@"src\PodWin.Core\Policy\WindowsPolicyRegistry.cs");
        var raw = SourceTree.Read(@"src\PodWin.Core\Policy\WindowsPolicyRegistry.cs");

        Assert.Contains("RegistryView.Registry64", source, StringComparison.Ordinal);
        Assert.Contains("RegistryHive.LocalMachine", source, StringComparison.Ordinal);
        Assert.Contains("writable: false", raw, StringComparison.Ordinal);
        Assert.Contains(@"Software\Policies\WSL", raw, StringComparison.Ordinal);
    }

    [Fact]
    public void NoPolicyCodeWritesCreatesOrDeletesAnythingInTheRegistry()
    {
        var folder = Path.Combine(SourceTree.Root(), "src", "PodWin.Core", "Policy");
        var files = Directory.GetFiles(folder, "*.cs");

        Assert.NotEmpty(files);
        var offenders = files
            .Where(file => writes.IsMatch(SourceTree.StripCommentsAndLiterals(File.ReadAllText(file))))
            .Select(Path.GetFileName)
            .ToArray();
        Assert.Empty(offenders);
    }
}

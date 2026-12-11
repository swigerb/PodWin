using System.Text.RegularExpressions;

namespace PodWin.Core.Tests;

public sealed class VolumesOpenDetailsTests
{
    [Fact]
    public void OpenDetailsAsyncPerformsExactlyOneVolumeInspect()
    {
        var source = SourceTree.ReadCode(@"src\PodWin.App\VolumesPage.xaml.cs");
        var start = source.IndexOf("private async Task OpenDetailsAsync", StringComparison.Ordinal);
        Assert.True(start >= 0, "OpenDetailsAsync was not found.");
        var openBrace = source.IndexOf('{', start);
        Assert.True(openBrace >= 0, "OpenDetailsAsync body was not found.");
        var depth = 0;
        var closeBrace = openBrace;
        for (; closeBrace < source.Length; closeBrace++)
        {
            if (source[closeBrace] == '{')
                depth++;
            else if (source[closeBrace] == '}' && --depth == 0)
                break;
        }
        Assert.True(closeBrace < source.Length, "OpenDetailsAsync body was unterminated.");
        var body = source.Substring(openBrace, closeBrace - openBrace + 1);

        Assert.Single(Regex.Matches(body, @"\bInspectVolumeAsync\b"));

        var pagesMembers = Regex.Matches(body, @"\b(?:this\.)?pages\s*[?!]?\.\s*(\w+)")
            .Cast<Match>()
            .Select(match => match.Groups[1].Value)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var allowedPagesMembers = new[]
        {
            "Strings",
            "InspectVolumeAsync",
            "AppLifetimeToken",
            "DeleteVolumeAsync"
        };
        Assert.All(pagesMembers, member => Assert.Contains(member, allowedPagesMembers));

        var viewModelMembers = Regex.Matches(body, @"\b(?:this\.)?ViewModel\s*[?!]?\.\s*(\w+)")
            .Cast<Match>()
            .Select(match => match.Groups[1].Value)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        Assert.All(viewModelMembers, member => Assert.Equal("CanUseIdentity", member));

        var freeCalls = Regex.Matches(body, @"(?<![\w.?!])([A-Za-z_]\w*)\s*\(")
            .Cast<Match>()
            .Select(match => match.Groups[1].Value)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var allowedFreeCalls = new[] { "if", "new", "VolumeDetailsDialog" };
        Assert.All(freeCalls, name => Assert.Contains(name, allowedFreeCalls));
        Assert.Empty(Regex.Matches(body, @"\bthis\s*\.\s*[A-Za-z_]\w*\s*\("));
    }
}

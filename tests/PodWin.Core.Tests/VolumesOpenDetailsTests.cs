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

        var inspectCount = 0;
        var searchStart = 0;
        while ((searchStart = body.IndexOf("InspectVolumeAsync", searchStart, StringComparison.Ordinal)) >= 0)
        {
            inspectCount++;
            searchStart += "InspectVolumeAsync".Length;
        }
        Assert.Equal(1, inspectCount);
        Assert.DoesNotContain("RefreshVolumesAsync", body, StringComparison.Ordinal);
        Assert.DoesNotContain("ReadInventory", body, StringComparison.Ordinal);
        Assert.DoesNotContain("ReadMutationInventoryAsync", body, StringComparison.Ordinal);
        Assert.DoesNotContain("ListVolumes", body, StringComparison.Ordinal);
    }
}

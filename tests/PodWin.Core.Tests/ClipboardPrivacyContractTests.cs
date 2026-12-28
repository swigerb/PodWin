using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PodWin.Core.Tests;

public sealed class ClipboardPrivacyContractTests
{
    [Fact]
    public void WindowsAdapterMapsBothPrivacyFlagsIntoSetContentWithOptions()
    {
        string adapter = Compact(ReadAppSource("WindowsClipboardWriter.cs"));

        Assert.Contains("internalsealedclassWindowsClipboardWriter:IClipboardTextWriter", adapter);
        Assert.Contains("returnClipboard.SetContentWithOptions(data,newClipboardContentOptions{", adapter);
        Assert.Contains("IsAllowedInHistory=options.IsAllowedInHistory,", adapter);
        Assert.Contains("IsRoamable=options.IsRoamable,", adapter);
        Assert.DoesNotContain("=true", adapter);
        Assert.DoesNotMatch(@"Clipboard\.SetContent\(", adapter);
    }

    [Theory]
    [InlineData("ContainerDetailsDialog.xaml.cs")]
    [InlineData("VolumeDetailsDialog.xaml.cs")]
    [InlineData("ContainerLogsView.xaml.cs")]
    [InlineData("AgentSandboxesPage.xaml.cs")]
    [InlineData("EnvironmentPage.xaml.cs")]
    [InlineData("ImagesPage.xaml.cs")]
    [InlineData("ImageDetailsDialog.xaml.cs")]
    [InlineData("SessionEventsDialog.xaml.cs")]
    [InlineData("LogViewerDialog.xaml.cs")]
    public void SensitiveCopySurfacesNeverWriteTheClipboardDirectly(string fileName)
    {
        string source = ReadAppSource(fileName);

        Assert.DoesNotMatch(@"Clipboard\s*\.\s*SetContent", source);
        Assert.DoesNotContain("new DataPackage", source);
        Assert.DoesNotContain("ClipboardContentOptions", source);
        Assert.DoesNotContain("new ClipboardWriteOptions", source);
    }

    [Fact]
    public void SandboxContainerIdCopyIsPrivateAndReportsThroughTheViewModel()
    {
        var source = ReadAppSource("AgentSandboxesPage.xaml.cs");
        var copy = Compact(MethodBody(source, "private void CopyContainerId_Click",
            "private void KillButton_Loading"));

        Assert.Contains("ViewModel.ReportContainerIdCopied", copy);
        Assert.Contains("ClipboardCopy.TryCopy(WindowsClipboardWriter.Instance,()=>item.ContainerId," +
            "ClipboardWriteOptions.Private)", copy);
        Assert.DoesNotContain("KillAsync", copy);
        Assert.DoesNotContain("manager", copy, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void DetailsCopiesUseThePrivateInspectPolicyOutsideNativeSmoke()
    {
        string source = ReadAppSource("ContainerDetailsDialog.xaml.cs");
        string copy = Compact(MethodBody(source, "private void Copy(Func<string> getText)", "\n    }\n}"));

        Assert.Contains("#elsereturnClipboardCopy.TryCopy(WindowsClipboardWriter.Instance,getText," +
            "ClipboardCopy.ForInspect());#endif", copy);
        Assert.Contains("ViewModel.SetActionStatus(strings.GetString(TryCopy(getText)?\"ContainerDetailsCopied\"" +
            ":\"ContainerDetailsClipboardUnavailable\"));", copy);
    }

    [Fact]
    public void VolumeMountpointCopyUsesThePrivateInspectPolicyAndReportsTheResult()
    {
        string source = ReadAppSource("VolumeDetailsDialog.xaml.cs");
        string copy = Compact(MethodBody(source, "private void Overview_CopyRequested",
            "public ValueTask DisposeAsync"));

        Assert.Contains("#ifPODWIN_UI_SMOKENativeSmokeRuntime.Instance.CopyInspectText(row.Value);" +
            "copied=true;#elsecopied=ClipboardCopy.TryCopy(WindowsClipboardWriter.Instance," +
            "()=>row.Value,ClipboardCopy.ForInspect());#endif", copy);
        Assert.Contains("ViewModel.ReportCopyResult(copied);", copy);
    }

    [Fact]
    public void ImageOverviewCopyUsesThePropertyGridHostAndPrivateInspectPolicy()
    {
        string source = ReadAppSource("ImageDetailsDialog.xaml.cs");
        string copy = Compact(MethodBody(source, "private void Overview_CopyRequested",
            "private void ViewInContainers_Click"));

        Assert.Contains("#ifPODWIN_UI_SMOKENativeSmokeRuntime.Instance.CopyInspectText(row.Value);" +
            "copied=true;#elsecopied=ClipboardCopy.TryCopy(WindowsClipboardWriter.Instance," +
            "()=>row.Value,ClipboardCopy.ForInspect());#endif", copy);
        Assert.Contains("ViewModel.ReportCopy(copied);", copy);
    }

    [Fact]
    public void LogsCopiesUseThePrivateLogsPolicyAfterSecretsAcknowledgment()
    {
        string source = ReadAppSource("ContainerLogsView.xaml.cs");
        string copy = Compact(MethodBody(source, "private void Copy_Click", "private async void Save_Click"));
        const string Write = "if(ClipboardCopy.TryCopy(WindowsClipboardWriter.Instance," +
            "()=>ViewModel.BuildCopyText(true),ClipboardCopy.ForLogs()))" +
            "SetActionStatus(Strings.GetString(\"ContainerLogsCopied\"));" +
            "elseSetActionStatus(Strings.GetString(\"ContainerLogsClipboardUnavailable\"));";

        int acknowledgment = copy.IndexOf("if(!RequireSecretsAcknowledgment())return;", StringComparison.Ordinal);
        int write = copy.IndexOf(Write, StringComparison.Ordinal);
        Assert.True(acknowledgment >= 0 && write > acknowledgment, "Logs Copy must acknowledge secrets, then copy privately.");
    }

    [Theory]
    [InlineData("ContainerDetailsCopied")]
    [InlineData("ContainerLogsCopied")]
    [InlineData("VolumeDetailsMountpointCopied")]
    [InlineData("EnvironmentCopyDiagnosticsCopied")]
    [InlineData("ImagesActionIdCopied")]
    [InlineData("ImagesActionReferenceCopied")]
    [InlineData("ImageDetailsCopyIdCopied")]
    public void SuccessStatusTellsUsersTheCopyIsExcludedFromHistoryAndSync(string key)
    {
        var resources = XDocument.Load(FindSourceFile("src", "PodWin.App", "Strings", "en-US", "Resources.resw"))
            .Root!.Elements("data").ToDictionary(
                element => (string)element.Attribute("name")!, element => (string)element.Element("value")!);

        Assert.Contains("excluded from clipboard history", resources[key], StringComparison.Ordinal);
        Assert.Contains("not synced to other devices", resources[key], StringComparison.Ordinal);
    }

    private static string ReadAppSource(string fileName) =>
        File.ReadAllText(FindSourceFile("src", "PodWin.App", fileName)).ReplaceLineEndings("\n");

    private static string Compact(string source) => Regex.Replace(source, @"\s+", "");

    private static string MethodBody(string source, string start, string end)
    {
        int startIndex = source.IndexOf(start, StringComparison.Ordinal);
        int endIndex = startIndex < 0 ? -1 : source.IndexOf(end, startIndex + start.Length, StringComparison.Ordinal);
        Assert.True(startIndex >= 0 && endIndex > startIndex, $"Could not locate {start}.");
        return source[startIndex..endIndex];
    }

    private static string FindSourceFile(params string[] parts)
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            string path = Path.Combine([directory.FullName, .. parts]);
            if (File.Exists(path))
                return path;
        }
        throw new FileNotFoundException($"Could not locate source file {Path.Combine(parts)}.");
    }
}

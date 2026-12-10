using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PodWin.Core.Tests;

public sealed class CrashReporterContractTests
{
    [Fact]
    public void ApplicationManifestActivatesCommonControlsSixForEveryChannel()
    {
        var manifest = XDocument.Parse(SourceTree.Read("src/PodWin.App/app.manifest"));
        XNamespace assembly = "urn:schemas-microsoft-com:asm.v1";
        var identity = Assert.Single(
            manifest.Descendants(assembly + "assemblyIdentity"),
            element => (string?)element.Attribute("name") == "Microsoft.Windows.Common-Controls");

        Assert.Equal("win32", (string?)identity.Attribute("type"));
        Assert.Equal("6.0.0.0", (string?)identity.Attribute("version"));
        Assert.Equal("*", (string?)identity.Attribute("processorArchitecture"));
        Assert.Equal("6595b64144ccf1df", (string?)identity.Attribute("publicKeyToken"));
        Assert.Equal("*", (string?)identity.Attribute("language"));

        var project = XDocument.Parse(SourceTree.Read("src/PodWin.App/PodWin.App.csproj"));
        var applicationManifest = Assert.Single(project.Descendants("ApplicationManifest"));
        Assert.Equal("app.manifest", applicationManifest.Value);
        Assert.Null((string?)applicationManifest.Parent!.Attribute("Condition"));
        Assert.Contains(project.Descendants("PropertyGroup"),
            group => (string?)group.Attribute("Condition") == "'$(PodWinChannel)' == 'Direct'");
        Assert.Contains(project.Descendants("PropertyGroup"),
            group => (string?)group.Attribute("Condition") == "'$(PodWinChannel)' == 'Store'");
    }

    [Fact]
    public void ReporterUsesTaskDialogSafelyAndFallsBackToMessageBox()
    {
        var source = SourceTree.Read("src/PodWin.App/CrashReporter.cs").ReplaceLineEndings("\n");

        Assert.Equal(2, Regex.Count(source,
            Regex.Escape("[StructLayout(LayoutKind.Sequential, Pack = 1, CharSet = CharSet.Unicode)]")));
        Assert.Contains("private static extern int TaskDialogIndirect", source, StringComparison.Ordinal);
        Assert.Contains("Flags = TDF_ALLOW_DIALOG_CANCELLATION", source, StringComparison.Ordinal);
        Assert.Contains("TDF_ALLOW_DIALOG_CANCELLATION | TDF_SIZE_TO_CONTENT", source,
            StringComparison.Ordinal);
        Assert.Contains("TDCBF_CLOSE_BUTTON = 0x0020", source, StringComparison.Ordinal);
        Assert.Contains("CommonButtons = TDCBF_CLOSE_BUTTON", source, StringComparison.Ordinal);
        Assert.Contains("MainIcon = TD_ERROR_ICON", source, StringComparison.Ordinal);
        Assert.Contains("DefaultButton = IDCLOSE", source, StringComparison.Ordinal);
        Assert.Contains(
            "if (useDarkTheme && DarkCrashDialog.TryShow(guidance, out var darkChoice))",
            source,
            StringComparison.Ordinal);
        Assert.DoesNotContain("EntryPoint = \"#", source, StringComparison.Ordinal);
        Assert.DoesNotContain("SetPreferredAppMode", source, StringComparison.Ordinal);
        Assert.DoesNotContain("AllowDarkModeForWindow", source, StringComparison.Ordinal);
        Assert.Contains("thread.SetApartmentState(ApartmentState.STA)", source, StringComparison.Ordinal);
        Assert.Contains("thread.Join();", source, StringComparison.Ordinal);
        Assert.Contains("catch (EntryPointNotFoundException)", source, StringComparison.Ordinal);
        Assert.Contains("catch (DllNotFoundException)", source, StringComparison.Ordinal);
        Assert.Contains("return result == 0;", source, StringComparison.Ordinal);
        Assert.Contains("return ShowMessageBox(guidance);", source, StringComparison.Ordinal);
        Assert.Single(Regex.Matches(source, @"CrashGuidance\.OpenFolderCommand\("));
        Assert.Contains(
            "CrashGuidance.OpenFolderCommand(\n                    guidance.FolderToOpen, Environment.GetFolderPath",
            source,
            StringComparison.Ordinal);

        var openCall = source.IndexOf("CrashGuidance.OpenFolderCommand(", StringComparison.Ordinal);
        var openGuard = source[..openCall].LastIndexOf("if (choice", StringComparison.Ordinal);
        Assert.True(openGuard >= 0, "The folder command must be guarded by a dialog result.");
        Assert.Contains("choice == CrashGuidance.OpenFolderButtonId",
            source[openGuard..openCall], StringComparison.Ordinal);
        Assert.DoesNotContain("CrashGuidance.IdOk", source[openGuard..openCall], StringComparison.Ordinal);
        Assert.Contains("finally\n        {\n            Environment.Exit(1);", source, StringComparison.Ordinal);

        var fallback = SourceTree.Read("src/PodWin.App/DarkCrashDialog.cs")
            .ReplaceLineEndings("\n");
        Assert.Contains("WS_CAPTION | WS_SYSMENU | DS_MODALFRAME | DS_CENTER", fallback,
            StringComparison.Ordinal);
        Assert.Matches(
            new Regex("WriteControl\\(\\s+writer,.*?BS_OWNERDRAW,.*?closeControlId, buttonClass, \"Close\"\\);",
                RegexOptions.Singleline),
            fallback);
        Assert.DoesNotContain("RegisterHotKey", fallback, StringComparison.Ordinal);
        Assert.Contains("private static readonly HookProc messageHookProc", fallback,
            StringComparison.Ordinal);
        Assert.Contains("GetCurrentThreadId()", fallback, StringComparison.Ordinal);
        Assert.Contains("if (threadId == 0)", fallback, StringComparison.Ordinal);
        Assert.Contains("SetWindowsHookExW(WH_GETMESSAGE, messageHookProc, 0, threadId)",
            fallback, StringComparison.Ordinal);
        Assert.Matches(
            new Regex(
                "MessageHookProcedure\\(.*?try.*?message\\.Message = WM_NULL;.*?" +
                "Marshal\\.StructureToPtr\\(message, lParam, fDeleteOld: false\\);" +
                ".*?catch \\{ \\}.*?CallNextHookEx",
                RegexOptions.Singleline),
            fallback);
        Assert.Matches(
            new Regex("finally\\s+\\{.*?if \\(hook != 0\\).*?UnhookWindowsHookEx\\(hook\\)",
                RegexOptions.Singleline),
            fallback);
        Assert.Contains("SendMessageW(window, DM_SETDEFID, closeControlId, 0)",
            fallback, StringComparison.Ordinal);
        Assert.Contains("SetFocus(GetDlgItem(window, closeControlId))",
            fallback, StringComparison.Ordinal);
        Assert.Contains("SetFocus(GetDlgItem(window, closeControlId));\n                    return 0;",
            fallback, StringComparison.Ordinal);
        Assert.Contains("SystemParametersInfoForDpi", fallback, StringComparison.Ordinal);
        Assert.Contains("MeasureButtonWidth(close, \"Close\"", fallback, StringComparison.Ordinal);
        Assert.Matches(
            new Regex("112, 148, 104, 18,\\s+CrashGuidance\\.OpenFolderButtonId"),
            fallback);
        Assert.Contains("EndDialog(window, closeControlId)", fallback, StringComparison.Ordinal);
        Assert.Contains("CF_UNICODETEXT", fallback, StringComparison.Ordinal);
    }

    [Fact]
    public void CrashDialogDocumentationDescribesTheNewSafeDismissal()
    {
        var troubleshooting = SourceTree.Read("docs/troubleshooting.rst").ReplaceLineEndings("\n");
        var development = SourceTree.Read("docs/development.rst").ReplaceLineEndings("\n");

        Assert.Contains("Open diagnostics folder", troubleshooting, StringComparison.Ordinal);
        Assert.Contains("Close", troubleshooting, StringComparison.Ordinal);
        Assert.Contains("Esc", troubleshooting, StringComparison.Ordinal);
        Assert.Contains("Saved`` writes", development, StringComparison.Ordinal);
        Assert.Contains("chooses Close", development, StringComparison.Ordinal);
        Assert.Contains("single Close button", development, StringComparison.Ordinal);
        Assert.DoesNotContain("Choose OK to open", troubleshooting, StringComparison.Ordinal);
        Assert.DoesNotContain("Choose OK to open", development, StringComparison.Ordinal);
    }

    [Fact]
    public void HighContrastUsesNativeSystemColorsAndTaskDialogButtons()
    {
        var source = SourceTree.Read("src/PodWin.App/CrashReporter.cs")
            .ReplaceLineEndings("\n");

        Assert.Contains(
            "CrashDialogAppearance.ShouldUseSystemColors(highContrastFlags)",
            source,
            StringComparison.Ordinal);
        Assert.Contains("DarkCrashDialog.TryShow", source, StringComparison.Ordinal);
        Assert.Contains("Control Panel\\Accessibility\\HighContrast", source,
            StringComparison.Ordinal);
        Assert.Contains("highContrastFlags |= registryFlags", source,
            StringComparison.Ordinal);
        Assert.Contains(
            "if (TryShowTaskDialog(guidance, out var choice))",
            source,
            StringComparison.Ordinal);
    }
}

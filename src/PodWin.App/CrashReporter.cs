using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using PodWin.Presentation;

namespace PodWin.App;

internal static class CrashReporter
{
#pragma warning disable IDE1006
    private const int IDCLOSE = 8;
    private const ushort TD_ERROR_ICON = 65534;
    private const uint TDN_CREATED = 0;
    private const uint DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const uint TDF_ALLOW_DIALOG_CANCELLATION = 0x0008;
    private const uint TDF_SIZE_TO_CONTENT = 0x01000000;
    private const uint TDCBF_CLOSE_BUTTON = 0x0020;
    private const uint SPI_GETHIGHCONTRAST = 0x004A;
    private const uint HCF_HIGHCONTRASTON = 0x0001;
    private const uint GW_CHILD = 5;
    private const uint GW_HWNDNEXT = 2;
#pragma warning restore IDE1006
    private const int expectedTaskDialogConfigSize = 160;
    private static int reporting;
    private static string? configuredSettingsDirectory;

    internal static void ConfigureSettingsDirectory(string? settingsDirectory) =>
        Interlocked.Exchange(ref configuredSettingsDirectory, settingsDirectory);

    internal static void Report(
        LocalDiagnostics diagnostics,
        DiagnosticEvent operation,
        Exception? exception,
        string? settingsDirectory = null)
    {
        if (Interlocked.Exchange(ref reporting, 1) != 0)
            Environment.Exit(1);

        try
        {
            var saved = diagnostics.Record(operation, exception?.HResult);
            var guidance = CrashGuidance.Create(saved, diagnostics.DirectoryPath, Directory.Exists);
            var choice = ShowDialog(
                guidance, ShouldUseDarkDialog(settingsDirectory ?? configuredSettingsDirectory));
            if (choice == CrashGuidance.OpenFolderButtonId)
            {
                var open = CrashGuidance.OpenFolderCommand(
                    guidance.FolderToOpen, Environment.GetFolderPath(Environment.SpecialFolder.Windows));
                if (open is not null)
                {
                    try { using var _ = Process.Start(open); }
                    catch { }
                }
            }
        }
        finally
        {
            Environment.Exit(1);
        }
    }

    private static int ShowDialog(CrashGuidance guidance, bool useDarkTheme)
    {
        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
            return ShowDialogOnStaThread(guidance, useDarkTheme);

        var choice = 0;
        var thread = new Thread(() => { choice = ShowDialogOnStaThread(guidance, useDarkTheme); })
        {
            IsBackground = false,
            Name = "PodWin crash dialog"
        };
        try
        {
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            return choice;
        }
        catch
        {
            return ShowMessageBox(guidance);
        }
    }

    private static int ShowDialogOnStaThread(CrashGuidance guidance, bool useDarkTheme)
    {
        try
        {
            if (TryShowTaskDialog(guidance, useDarkTheme, out var choice))
                return choice;
        }
        catch (EntryPointNotFoundException) { }
        catch (DllNotFoundException) { }
        catch { return ShowMessageBox(guidance); }

        return ShowMessageBox(guidance);
    }

    private static bool TryShowTaskDialog(CrashGuidance guidance, bool useDarkTheme, out int choice)
    {
        choice = 0;
        if (Marshal.SizeOf<TaskDialogConfig>() != expectedTaskDialogConfigSize)
            return false;

        nint buttons = 0;
        var buttonsMarshaled = false;
        TaskDialogCallback? callback = null;
        try
        {
            if (guidance.OffersFolder)
            {
                var button = new TaskDialogButton
                {
                    ButtonId = CrashGuidance.OpenFolderButtonId,
                    ButtonText = "Open diagnostics folder"
                };
                buttons = Marshal.AllocHGlobal(Marshal.SizeOf<TaskDialogButton>());
                Marshal.StructureToPtr(button, buttons, false);
                buttonsMarshaled = true;
            }

            if (useDarkTheme)
            {
                TryEnableDarkModeForApp();
                callback = OnTaskDialogNotification;
            }

            var config = new TaskDialogConfig
            {
                Size = (uint)Marshal.SizeOf<TaskDialogConfig>(),
                Flags = TDF_ALLOW_DIALOG_CANCELLATION | TDF_SIZE_TO_CONTENT,
                CommonButtons = TDCBF_CLOSE_BUTTON,
                WindowTitle = "PodWin",
                MainIcon = TD_ERROR_ICON,
                MainInstruction = guidance.MainInstruction,
                Content = guidance.Content,
                ButtonCount = guidance.OffersFolder ? 1u : 0u,
                Buttons = buttons,
                DefaultButton = IDCLOSE,
                Footer = string.IsNullOrEmpty(guidance.Footer) ? null : guidance.Footer,
                Callback = callback is null ? 0 : Marshal.GetFunctionPointerForDelegate(callback)
            };

            var result = TaskDialogIndirect(
                ref config, out choice, out _, out _);
            GC.KeepAlive(callback);
            return result == 0;
        }
        finally
        {
            if (buttonsMarshaled)
                Marshal.DestroyStructure<TaskDialogButton>(buttons);
            if (buttons != 0)
                Marshal.FreeHGlobal(buttons);
        }
    }

    private static int ShowMessageBox(CrashGuidance guidance)
    {
        try
        {
            var choice = MessageBoxW(0, guidance.MessageBoxText, "PodWin", guidance.MessageBoxStyle);
            return guidance.OffersFolder && choice == CrashGuidance.IdOk
                ? CrashGuidance.OpenFolderButtonId
                : choice;
        }
        catch
        {
            return 0;
        }
    }

    private static bool ShouldUseDarkDialog(string? settingsDirectory)
    {
        try
        {
            if (!TryReadHighContrast(out var highContrast) ||
                CrashDialogAppearance.ShouldUseSystemColors(highContrast))
                return false;
            var windowsDark = WindowsAppsUseDarkTheme();
            return CrashDialogAppearance.ShouldUseDark(
                CrashDialogAppearance.Read(settingsDirectory), windowsDark, highContrast);
        }
        catch
        {
            return false;
        }
    }

    private static bool TryReadHighContrast(out bool highContrast)
    {
        var contrast = new HighContrast
        {
            Size = (uint)Marshal.SizeOf<HighContrast>()
        };
        try
        {
            if (!SystemParametersInfoW(
                    SPI_GETHIGHCONTRAST, contrast.Size, ref contrast, 0))
            {
                highContrast = false;
                return false;
            }

            highContrast = (contrast.Flags & HCF_HIGHCONTRASTON) != 0;
            return true;
        }
        catch
        {
            highContrast = false;
            return false;
        }
    }

    private static bool WindowsAppsUseDarkTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                writable: false);
            return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
        }
        catch
        {
            return false;
        }
    }

    private static void TryEnableDarkModeForApp()
    {
        try { _ = SetPreferredAppMode(2); }
        catch (EntryPointNotFoundException) { }
        catch (DllNotFoundException) { }
        catch { }
    }

    private static int OnTaskDialogNotification(
        nint window, uint notification, nint wParam, nint lParam, nint callbackData)
    {
        try
        {
            if (notification == TDN_CREATED)
                ApplyDarkTheme(window);
        }
        catch { }
        return 0;
    }

    private static void ApplyDarkTheme(nint window)
    {
        if (window == 0)
            return;

        var enabled = 1;
        try { _ = DwmSetWindowAttribute(window, DWMWA_USE_IMMERSIVE_DARK_MODE, ref enabled, sizeof(int)); }
        catch (EntryPointNotFoundException) { }
        catch (DllNotFoundException) { }
        catch { }

        try { _ = SetWindowTheme(window, "DarkMode_Explorer", null); }
        catch { }
        try { _ = AllowDarkModeForWindow(window, 1); }
        catch (EntryPointNotFoundException) { }
        catch (DllNotFoundException) { }
        catch { }
        for (var child = GetWindow(window, GW_CHILD);
             child != 0;
             child = GetWindow(child, GW_HWNDNEXT))
        {
            ApplyDarkTheme(child);
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int TaskDialogCallback(
        nint window, uint notification, nint wParam, nint lParam, nint callbackData);

    [StructLayout(LayoutKind.Sequential, Pack = 1, CharSet = CharSet.Unicode)]
    private struct TaskDialogButton
    {
        public int ButtonId;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? ButtonText;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1, CharSet = CharSet.Unicode)]
    private struct TaskDialogConfig
    {
        public uint Size;
        public nint Parent;
        public nint Instance;
        public uint Flags;
        public uint CommonButtons;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? WindowTitle;
        public nint MainIcon;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? MainInstruction;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? Content;
        public uint ButtonCount;
        public nint Buttons;
        public int DefaultButton;
        public uint RadioButtonCount;
        public nint RadioButtons;
        public int DefaultRadioButton;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? VerificationText;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? ExpandedInformation;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? ExpandedControlText;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? CollapsedControlText;
        public nint FooterIcon;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? Footer;
        public nint Callback;
        public nint CallbackData;
        public uint Width;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct HighContrast
    {
        public uint Size;
        public uint Flags;
        public nint DefaultScheme;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int MessageBoxW(nint owner, string text, string caption, uint type);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfoW(
        uint action, uint parameter, ref HighContrast contrast, uint init);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint GetWindow(nint window, uint command);

    [DllImport("dwmapi.dll", ExactSpelling = true)]
    private static extern int DwmSetWindowAttribute(
        nint window, uint attribute, ref int value, int size);

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SetWindowTheme(nint window, string? subAppName, string? subIdList);

    [DllImport("uxtheme.dll", EntryPoint = "#135", ExactSpelling = true)]
    private static extern int SetPreferredAppMode(int mode);

    [DllImport("uxtheme.dll", EntryPoint = "#133", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowDarkModeForWindow(nint window, int enabled);

    [DllImport("comctl32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int TaskDialogIndirect(
        ref TaskDialogConfig config,
        out int button,
        out int radioButton,
        out int verificationFlag);

}

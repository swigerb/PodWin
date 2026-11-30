using System.Diagnostics;
using System.Runtime.InteropServices;
using PodWin.Presentation;

namespace PodWin.App;

internal static class CrashReporter
{
#pragma warning disable IDE1006
    private const int IDCLOSE = 8;
    private const ushort TD_ERROR_ICON = 65534;
    private const uint TDF_ALLOW_DIALOG_CANCELLATION = 0x0008;
    private const uint TDCBF_CLOSE_BUTTON = 0x0020;
#pragma warning restore IDE1006
    private const int expectedTaskDialogConfigSize = 160;
    private static int reporting;

    internal static void Report(LocalDiagnostics diagnostics, DiagnosticEvent operation, Exception? exception)
    {
        if (Interlocked.Exchange(ref reporting, 1) != 0)
            Environment.Exit(1);

        try
        {
            var saved = diagnostics.Record(operation, exception?.HResult);
            var guidance = CrashGuidance.Create(saved, diagnostics.DirectoryPath, Directory.Exists);
            var choice = ShowDialog(guidance);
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

    private static int ShowDialog(CrashGuidance guidance)
    {
        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
            return ShowDialogOnStaThread(guidance);

        var choice = 0;
        var thread = new Thread(() => { choice = ShowDialogOnStaThread(guidance); })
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

    private static int ShowDialogOnStaThread(CrashGuidance guidance)
    {
        try
        {
            if (TryShowTaskDialog(guidance, out var choice))
                return choice;
        }
        catch (EntryPointNotFoundException) { }
        catch (DllNotFoundException) { }
        catch { return ShowMessageBox(guidance); }

        return ShowMessageBox(guidance);
    }

    private static bool TryShowTaskDialog(CrashGuidance guidance, out int choice)
    {
        choice = 0;
        if (Marshal.SizeOf<TaskDialogConfig>() != expectedTaskDialogConfigSize)
            return false;

        nint buttons = 0;
        var buttonsMarshaled = false;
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

            var config = new TaskDialogConfig
            {
                Size = (uint)Marshal.SizeOf<TaskDialogConfig>(),
                Flags = TDF_ALLOW_DIALOG_CANCELLATION,
                CommonButtons = TDCBF_CLOSE_BUTTON,
                WindowTitle = "PodWin",
                MainIcon = TD_ERROR_ICON,
                MainInstruction = guidance.MainInstruction,
                Content = guidance.Content,
                ButtonCount = guidance.OffersFolder ? 1u : 0u,
                Buttons = buttons,
                DefaultButton = IDCLOSE,
                Footer = string.IsNullOrEmpty(guidance.Footer) ? null : guidance.Footer
            };

            var result = TaskDialogIndirect(
                ref config, out choice, out _, out _);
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

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int MessageBoxW(nint owner, string text, string caption, uint type);

    [DllImport("comctl32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int TaskDialogIndirect(
        ref TaskDialogConfig config,
        out int button,
        out int radioButton,
        out int verificationFlag);
}

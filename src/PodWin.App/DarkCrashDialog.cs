using System.Runtime.InteropServices;
using System.Text;
using PodWin.Presentation;

namespace PodWin.App;

internal static class DarkCrashDialog
{
#pragma warning disable IDE1006
    private const uint DS_MODALFRAME = 0x0080;
    private const uint DS_CENTER = 0x0800;
    private const uint WS_CHILD = 0x40000000;
    private const uint WS_VISIBLE = 0x10000000;
    private const uint WS_CAPTION = 0x00C00000;
    private const uint WS_SYSMENU = 0x00080000;
    private const uint WS_POPUP = 0x80000000;
    private const uint WS_TABSTOP = 0x00010000;
    private const uint BS_DEFPUSHBUTTON = 0x00000001;
    private const uint SS_NOPREFIX = 0x00000080;
    private const uint WM_INITDIALOG = 0x0110;
    private const uint WM_COMMAND = 0x0111;
    private const uint WM_CLOSE = 0x0010;
    private const uint WM_DESTROY = 0x0002;
    private const uint WM_HOTKEY = 0x0312;
    private const uint WM_KEYDOWN = 0x0100;
    private const uint WM_CTLCOLORDLG = 0x0136;
    private const uint WM_CTLCOLORSTATIC = 0x0138;
    private const uint DM_SETDEFID = 0x0401;
    private const uint MOD_CONTROL = 0x0002;
    private const uint VK_C = 0x43;
    private const uint VK_ESCAPE = 0x1B;
    private const uint DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const uint CF_UNICODETEXT = 13;
    private const uint GMEM_MOVEABLE = 0x0002;
    private const uint darkBackgroundColor = 0x00202020;
    private const uint darkForegroundColor = 0x00FFFFFF;
#pragma warning restore IDE1006
    private const ushort staticClass = 0x0082;
    private const ushort buttonClass = 0x0080;
    private const int contentControlId = 1;
    private const int closeControlId = 8;
    private const int hotKeyId = 1;
    private const int messageButtonNotification = 0;
    private static readonly DialogProc dialogProc = DialogProcedure;
    private static nint darkBackgroundBrush;
    private static CrashGuidance? activeGuidance;
    private static string activeText = "";

    internal static bool TryShow(CrashGuidance guidance, out int choice)
    {
        choice = 0;
        nint template = 0;
        try
        {
            var bytes = BuildTemplate(guidance.OffersFolder);
            template = Marshal.AllocHGlobal(bytes.Length);
            Marshal.Copy(bytes, 0, template, bytes.Length);
            activeGuidance = guidance;
            activeText = string.Join(
                "\n\n",
                new[]
                {
                    guidance.MainInstruction,
                    guidance.Content,
                    guidance.Footer
                }.Where(text => !string.IsNullOrEmpty(text)));

            var result = DialogBoxIndirectParamW(
                GetModuleHandleW(null), template, 0, dialogProc, 0);
            choice = (int)result;
            return result >= 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (template != 0)
                Marshal.FreeHGlobal(template);
            activeGuidance = null;
            activeText = "";
        }
    }

    private static byte[] BuildTemplate(bool offersFolder)
    {
        using var memory = new MemoryStream();
        using var writer = new BinaryWriter(memory, Encoding.Unicode, leaveOpen: true);
        writer.Write(WS_POPUP | WS_VISIBLE | WS_CAPTION | WS_SYSMENU | DS_MODALFRAME | DS_CENTER);
        writer.Write(0u);
        writer.Write((ushort)(offersFolder ? 3 : 2));
        writer.Write((short)0);
        writer.Write((short)0);
        writer.Write((short)320);
        writer.Write((short)176);
        writer.Write((ushort)0);
        writer.Write((ushort)0);
        WriteString(writer, "PodWin");

        WriteControl(
            writer,
            WS_CHILD | WS_VISIBLE | SS_NOPREFIX,
            12, 12, 296, 128,
            contentControlId, staticClass, "");
        if (offersFolder)
        {
            WriteControl(
                writer,
                WS_CHILD | WS_VISIBLE | WS_TABSTOP,
                151, 148, 78, 14,
                CrashGuidance.OpenFolderButtonId, buttonClass, "Open diagnostics folder");
        }
        WriteControl(
            writer,
            WS_CHILD | WS_VISIBLE | WS_TABSTOP | BS_DEFPUSHBUTTON,
            235, 148, 73, 14,
            closeControlId, buttonClass, "Close");

        writer.Flush();
        return memory.ToArray();
    }

    private static void WriteControl(
        BinaryWriter writer,
        uint style,
        short x,
        short y,
        short width,
        short height,
        int id,
        ushort windowClass,
        string text)
    {
        while (writer.BaseStream.Position % 4 != 0)
            writer.Write((byte)0);
        writer.Write(style);
        writer.Write(0u);
        writer.Write(x);
        writer.Write(y);
        writer.Write(width);
        writer.Write(height);
        writer.Write((ushort)id);
        writer.Write((ushort)0xFFFF);
        writer.Write(windowClass);
        WriteString(writer, text);
        writer.Write((ushort)0);
    }

    private static void WriteString(BinaryWriter writer, string value)
    {
        foreach (var character in value)
            writer.Write(character);
        writer.Write('\0');
    }

    private static nint DialogProcedure(
        nint window, uint message, nint wParam, nint lParam)
    {
        try
        {
            switch (message)
            {
                case WM_INITDIALOG:
                    try
                    {
                        var enabled = 1;
                        _ = DwmSetWindowAttribute(
                            window, DWMWA_USE_IMMERSIVE_DARK_MODE, ref enabled, sizeof(int));
                    }
                    catch (EntryPointNotFoundException) { }
                    catch (DllNotFoundException) { }
                    try { _ = SetWindowTheme(window, "DarkMode_Explorer", null); }
                    catch (DllNotFoundException) { }
                    catch (EntryPointNotFoundException) { }
                    SetDialogItemTheme(window, contentControlId);
                    if (activeGuidance?.OffersFolder == true)
                        SetDialogItemTheme(window, CrashGuidance.OpenFolderButtonId);
                    SetDialogItemTheme(window, closeControlId);
                    SetDlgItemTextW(window, contentControlId, activeText);
                    _ = SendMessageW(window, DM_SETDEFID, closeControlId, 0);
                    _ = SetFocus(GetDlgItem(window, closeControlId));
                    _ = RegisterHotKey(window, hotKeyId, MOD_CONTROL, VK_C);
                    return 0;
                case WM_CTLCOLORDLG:
                case WM_CTLCOLORSTATIC:
                    _ = SetTextColor(wParam, darkForegroundColor);
                    _ = SetBkColor(wParam, darkBackgroundColor);
                    return GetDarkBrush();
                case WM_HOTKEY when wParam.ToInt32() == hotKeyId:
                    CopyToClipboard(window, activeText);
                    return 1;
                case WM_KEYDOWN when wParam == (nint)VK_C &&
                    (GetKeyState(unchecked((int)0x11)) & 0x8000) != 0:
                    CopyToClipboard(window, activeText);
                    return 1;
                case WM_KEYDOWN when wParam == (nint)VK_ESCAPE:
                case WM_CLOSE:
                    EndDialog(window, closeControlId);
                    return 1;
                case WM_COMMAND:
                    var command = wParam.ToInt32() & 0xFFFF;
                    var notification = (wParam.ToInt32() >> 16) & 0xFFFF;
                    if (notification == messageButtonNotification &&
                        command is closeControlId or CrashGuidance.OpenFolderButtonId)
                    {
                        EndDialog(window, command);
                        return 1;
                    }
                    if (command == 2)
                    {
                        EndDialog(window, closeControlId);
                        return 1;
                    }
                    break;
                case WM_DESTROY:
                    _ = UnregisterHotKey(window, hotKeyId);
                    break;
            }
        }
        catch { }

        return 0;
    }

    private static void SetDialogItemTheme(nint dialog, int itemId)
    {
        var item = GetDlgItem(dialog, itemId);
        if (item == 0)
            return;
        _ = SetWindowTheme(item, "DarkMode_Explorer", null);
    }

    private static nint GetDarkBrush()
    {
        if (darkBackgroundBrush == 0)
            darkBackgroundBrush = CreateSolidBrush(darkBackgroundColor);
        return darkBackgroundBrush;
    }

    private static void CopyToClipboard(nint owner, string text)
    {
        if (string.IsNullOrEmpty(text) || !OpenClipboard(owner))
            return;

        nint memory = 0;
        var ownedByClipboard = false;
        try
        {
            if (!EmptyClipboard())
                return;
            var bytes = Encoding.Unicode.GetBytes(text + "\0");
            memory = GlobalAlloc(GMEM_MOVEABLE, (nuint)bytes.Length);
            if (memory == 0)
                return;
            var target = GlobalLock(memory);
            if (target == 0)
                return;
            try { Marshal.Copy(bytes, 0, target, bytes.Length); }
            finally { _ = GlobalUnlock(memory); }
            if (SetClipboardData(CF_UNICODETEXT, memory) != 0)
                ownedByClipboard = true;
        }
        finally
        {
            _ = CloseClipboard();
            if (memory != 0 && !ownedByClipboard)
                _ = GlobalFree(memory);
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate nint DialogProc(
        nint window, uint message, nint wParam, nint lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint DialogBoxIndirectParamW(
        nint instance, nint template, nint owner, DialogProc dialogProcedure, nint parameter);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetDlgItemTextW(nint dialog, int itemId, string text);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint GetDlgItem(nint dialog, int itemId);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint SetFocus(nint window);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint SendMessageW(nint window, uint message, nint wParam, nint lParam);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EndDialog(nint dialog, nint result);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(nint window, int id);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern short GetKeyState(int key);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenClipboard(nint owner);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EmptyClipboard();

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseClipboard();

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint SetClipboardData(uint format, nint memory);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint GetModuleHandleW(string? moduleName);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern nint GlobalAlloc(uint flags, nuint bytes);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern nint GlobalLock(nint memory);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalUnlock(nint memory);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern nint GlobalFree(nint memory);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern uint SetTextColor(nint deviceContext, uint color);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern uint SetBkColor(nint deviceContext, uint color);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern nint CreateSolidBrush(uint color);

    [DllImport("dwmapi.dll", ExactSpelling = true)]
    private static extern int DwmSetWindowAttribute(
        nint window, uint attribute, ref int value, int size);

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SetWindowTheme(nint window, string? subAppName, string? subIdList);
}

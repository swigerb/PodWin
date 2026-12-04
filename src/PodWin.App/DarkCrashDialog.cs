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
    private const uint WM_KEYDOWN = 0x0100;
    private const uint WM_SETFONT = 0x0030;
    private const uint WM_APP_LAYOUT = 0x8000;
    private const uint WM_CTLCOLORDLG = 0x0136;
    private const uint WM_CTLCOLORSTATIC = 0x0138;
    private const uint DM_SETDEFID = 0x0401;
    private const uint VK_C = 0x43;
    private const uint VK_CONTROL = 0x11;
    private const uint DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const uint CF_UNICODETEXT = 13;
    private const uint GMEM_MOVEABLE = 0x0002;
    private const uint SPI_GETNONCLIENTMETRICS = 0x0029;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint GA_ROOT = 2;
    private const int WH_GETMESSAGE = 3;
    // Win32 has no documented dark system color before the crash dialog can initialize WinUI.
    private const uint darkBackgroundColor = 0x00202020;
    private const uint darkForegroundColor = 0x00FFFFFF;
#pragma warning restore IDE1006
    private const ushort staticClass = 0x0082;
    private const ushort buttonClass = 0x0080;
    private const int contentControlId = 1;
    private const int closeControlId = 8;
    private const int messageButtonNotification = 0;
    private static readonly DialogProc dialogProc = DialogProcedure;
    private static readonly HookProc messageHookProc = MessageHookProcedure;
    private static nint darkBackgroundBrush;
    private static nint messageFont;
    private static nint activeDialogWindow;
    private static CrashGuidance? activeGuidance;
    private static string activeText = "";

    internal static bool TryShow(CrashGuidance guidance, out int choice)
    {
        choice = 0;
        nint template = 0;
        nint hook = 0;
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

            var threadId = GetCurrentThreadId();
            if (threadId == 0)
                return false;
            hook = SetWindowsHookExW(WH_GETMESSAGE, messageHookProc, 0, threadId);
            if (hook == 0)
                return false;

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
            activeDialogWindow = 0;
            if (hook != 0)
                _ = UnhookWindowsHookEx(hook);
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
                112, 148, 104, 18,
                CrashGuidance.OpenFolderButtonId, buttonClass, "Open diagnostics folder");
        }
        WriteControl(
            writer,
            WS_CHILD | WS_VISIBLE | WS_TABSTOP | BS_DEFPUSHBUTTON,
            224, 148, 84, 18,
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
        nint window, uint dialogMessage, nint wParam, nint lParam)
    {
        try
        {
            switch (dialogMessage)
            {
                case WM_INITDIALOG:
                    activeDialogWindow = window;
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
                    ApplyMessageFontAndLayout(window);
                    SetDlgItemTextW(window, contentControlId, activeText);
                    _ = SendMessageW(window, DM_SETDEFID, closeControlId, 0);
                    _ = PostMessageW(window, WM_APP_LAYOUT, 0, 0);
                    _ = SetFocus(GetDlgItem(window, closeControlId));
                    return 0;
                case WM_APP_LAYOUT:
                    ApplyMessageFontAndLayout(window);
                    return 1;
                case WM_CTLCOLORDLG:
                case WM_CTLCOLORSTATIC:
                    _ = SetTextColor(wParam, darkForegroundColor);
                    _ = SetBkColor(wParam, darkBackgroundColor);
                    return GetDarkBrush();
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
                    activeDialogWindow = 0;
                    if (messageFont != 0)
                    {
                        _ = DeleteObject(messageFont);
                        messageFont = 0;
                    }
                    if (darkBackgroundBrush != 0)
                    {
                        _ = DeleteObject(darkBackgroundBrush);
                        darkBackgroundBrush = 0;
                    }
                    break;
            }
        }
        catch { }

        return 0;
    }

    private static nint MessageHookProcedure(int code, nint wParam, nint lParam)
    {
        if (code >= 0 && lParam != 0 && activeDialogWindow != 0)
        {
            var message = Marshal.PtrToStructure<NativeMessage>(lParam);
            if (message.Message == WM_KEYDOWN && message.WParam == (nint)VK_C &&
                (GetKeyState((int)VK_CONTROL) & 0x8000) != 0 &&
                GetAncestor(message.Window, GA_ROOT) == activeDialogWindow)
            {
                CopyToClipboard(activeDialogWindow, activeText);
                return 1;
            }
        }
        return CallNextHookEx(0, code, wParam, lParam);
    }

    private static void ApplyMessageFontAndLayout(nint dialog)
    {
        if (messageFont != 0)
        {
            _ = DeleteObject(messageFont);
            messageFont = 0;
        }
        var metrics = new NonClientMetrics
        {
            Size = (uint)Marshal.SizeOf<NonClientMetrics>()
        };
        var dpi = Math.Max(96u, GetDpiForWindow(dialog));
        if (!SystemParametersInfoForDpi(
                SPI_GETNONCLIENTMETRICS, metrics.Size, ref metrics, 0, dpi))
            return;

        messageFont = CreateFontIndirectW(ref metrics.MessageFont);
        if (messageFont == 0)
            return;

        _ = SendMessageW(GetDlgItem(dialog, contentControlId), WM_SETFONT, messageFont, 1);
        if (activeGuidance?.OffersFolder == true)
            _ = SendMessageW(GetDlgItem(dialog, CrashGuidance.OpenFolderButtonId), WM_SETFONT, messageFont, 1);
        _ = SendMessageW(GetDlgItem(dialog, closeControlId), WM_SETFONT, messageFont, 1);
        SizeButtonsToText(dialog, dpi);
    }

    private static void SizeButtonsToText(nint dialog, uint dpi)
    {
        var close = GetDlgItem(dialog, closeControlId);
        var folder = activeGuidance?.OffersFolder == true
            ? GetDlgItem(dialog, CrashGuidance.OpenFolderButtonId)
            : 0;
        var closeWidth = MeasureButtonWidth(close, "Close", out var closeHeight);
        var folderWidth = MeasureButtonWidth(folder, "Open diagnostics folder", out var folderHeight);
        var gap = Math.Max(1, (int)(8 * dpi / 96));
        var margin = Math.Max(1, (int)(12 * dpi / 96));

        _ = GetClientRect(dialog, out var client);
        var requiredWidth = margin * 2 + (folder == 0 ? 0 : folderWidth + gap) + closeWidth;
        var buttonHeight = Math.Max(closeHeight, folderHeight);
        var haveOriginalButton = GetWindowRect(close, out var originalButton);
        if (requiredWidth > client.Width || !haveOriginalButton ||
            buttonHeight > originalButton.Height)
        {
            if (GetWindowRect(dialog, out var outer))
            {
                var width = Math.Max(outer.Width, outer.Width + requiredWidth - client.Width);
                var heightDelta = haveOriginalButton
                    ? Math.Max(0, buttonHeight - originalButton.Height)
                    : 0;
                var height = outer.Height + heightDelta;
                var left = outer.Left - Math.Max(0, width - outer.Width) / 2;
                _ = SetWindowPos(dialog, 0, left, outer.Top, width, height, SWP_NOZORDER);
                _ = GetClientRect(dialog, out client);
            }
        }

        var y = Math.Max(margin, client.Bottom - margin - buttonHeight);
        var closeLeft = client.Right - margin - closeWidth;
        _ = MoveWindow(close, closeLeft, y, closeWidth, buttonHeight, true);
        if (folder != 0)
        {
            var folderLeft = closeLeft - gap - folderWidth;
            _ = MoveWindow(folder, folderLeft, y, folderWidth, buttonHeight, true);
        }
    }

    private static int MeasureButtonWidth(nint button, string text, out int buttonHeight)
    {
        if (button == 0 || !GetWindowRect(button, out var bounds))
        {
            buttonHeight = 0;
            return 0;
        }
        buttonHeight = bounds.Height;

        var deviceContext = GetDC(button);
        if (deviceContext == 0)
            return Math.Max(1, bounds.Width);
        try
        {
            var previous = SelectObject(deviceContext, messageFont);
            try
            {
                if (GetTextExtentPoint32W(deviceContext, text, text.Length, out var size))
                {
                    buttonHeight = Math.Max(bounds.Height, size.Height + 10);
                    return Math.Max(bounds.Width, size.Width + 24);
                }
            }
            finally { _ = SelectObject(deviceContext, previous); }
        }
        finally { _ = ReleaseDC(button, deviceContext); }

        buttonHeight = bounds.Height;
        return bounds.Width;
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

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate nint HookProc(int code, nint wParam, nint lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeMessage
    {
        public nint Window;
        public uint Message;
        public nint WParam;
        public nint LParam;
        public uint Time;
        public Point Point;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Size
    {
        public int Width;
        public int Height;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
        public readonly int Width => Right - Left;
        public readonly int Height => Bottom - Top;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct LogFont
    {
        public int Height;
        public int Width;
        public int Escapement;
        public int Orientation;
        public int Weight;
        public byte Italic;
        public byte Underline;
        public byte StrikeOut;
        public byte CharacterSet;
        public byte OutPrecision;
        public byte ClipPrecision;
        public byte Quality;
        public byte PitchAndFamily;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string? FaceName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NonClientMetrics
    {
        public uint Size;
        public int BorderWidth;
        public int ScrollWidth;
        public int ScrollHeight;
        public int CaptionWidth;
        public int CaptionHeight;
        public LogFont CaptionFont;
        public int SmallCaptionWidth;
        public int SmallCaptionHeight;
        public LogFont SmallCaptionFont;
        public int MenuWidth;
        public int MenuHeight;
        public LogFont MenuFont;
        public int StatusFontWidth;
        public int StatusFontHeight;
        public LogFont StatusFont;
        public int MessageFontWidth;
        public int MessageFontHeight;
        public LogFont MessageFont;
        public int PaddedBorderWidth;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint DialogBoxIndirectParamW(
        nint instance, nint template, nint owner, DialogProc dialogProcedure, nint parameter);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint SetWindowsHookExW(int idHook, HookProc function, nint module, uint threadId);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(nint hook);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint CallNextHookEx(nint hook, int code, nint wParam, nint lParam);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint GetAncestor(nint window, uint flags);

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
    private static extern bool PostMessageW(nint window, uint message, nint wParam, nint lParam);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EndDialog(nint dialog, nint result);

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

    [DllImport("gdi32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(nint graphicsObject);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint CreateFontIndirectW(ref LogFont font);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetTextExtentPoint32W(nint deviceContext, string text, int length, out Size size);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern nint SelectObject(nint deviceContext, nint graphicsObject);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint GetDC(nint window);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int ReleaseDC(nint window, nint deviceContext);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetClientRect(nint window, out Rect rectangle);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint window, out Rect rectangle);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MoveWindow(
        nint window, int x, int y, int width, int height, bool repaint);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(
        nint window, nint insertAfter, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetDpiForWindow(nint window);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfoForDpi(
        uint action, uint parameter, ref NonClientMetrics metrics, uint update, uint dpi);

    [DllImport("dwmapi.dll", ExactSpelling = true)]
    private static extern int DwmSetWindowAttribute(
        nint window, uint attribute, ref int value, int size);

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SetWindowTheme(nint window, string? subAppName, string? subIdList);
}

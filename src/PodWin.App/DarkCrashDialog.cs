using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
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
    private const uint BS_OWNERDRAW = 0x0000000B;
    private const uint SS_ICON = 0x00000003;
    private const uint SS_NOPREFIX = 0x00000080;
    private const uint WM_INITDIALOG = 0x0110;
    private const uint WM_COMMAND = 0x0111;
    private const uint WM_CLOSE = 0x0010;
    private const uint WM_DESTROY = 0x0002;
    private const uint WM_DRAWITEM = 0x002B;
    private const uint WM_KEYDOWN = 0x0100;
    private const uint WM_NULL = 0x0000;
    private const uint WM_SETFONT = 0x0030;
    private const uint STM_SETIMAGE = 0x0172;
    private const uint WM_CTLCOLORDLG = 0x0136;
    private const uint WM_CTLCOLORSTATIC = 0x0138;
    private const uint DM_SETDEFID = 0x0401;
    private const uint BM_CLICK = 0x00F5;
    private const uint VK_C = 0x43;
    private const uint VK_CONTROL = 0x11;
    private const uint VK_RETURN = 0x0D;
    private const uint DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const uint CF_UNICODETEXT = 13;
    private const uint GMEM_MOVEABLE = 0x0002;
    private const uint SPI_GETNONCLIENTMETRICS = 0x0029;
    private const uint SWP_NOZORDER = 0x0004;
    private const int SW_SHOWNORMAL = 1;
    private const uint GA_ROOT = 2;
    private const uint DT_CALCRECT = 0x00000400;
    private const uint DT_CENTER = 0x00000001;
    private const uint DT_SINGLELINE = 0x00000020;
    private const uint DT_VCENTER = 0x00000004;
    private const uint DT_WORDBREAK = 0x00000010;
    private const uint ODS_SELECTED = 0x00000001;
    private const uint ODS_FOCUS = 0x00000010;
    private const uint ODS_DISABLED = 0x00000004;
    private const uint TRANSPARENT = 1;
    private const uint MONITOR_DEFAULTTONEAREST = 2;
    private const nint IMAGE_ICON = 1;
    private const nint IDI_ERROR = 32513;
    private const int WH_GETMESSAGE = 3;
    // Win32 has no documented dark system color before the crash dialog can initialize WinUI.
    private const uint darkBackgroundColor = 0x00202020;
    private const uint darkForegroundColor = 0x00FFFFFF;
#pragma warning restore IDE1006
    private const ushort staticClass = 0x0082;
    private const ushort buttonClass = 0x0080;
    private const int contentControlId = 1;
    private const int closeControlId = 8;
    private const int iconControlId = 9;
    private const int messageButtonNotification = 0;
    private static readonly DialogProc dialogProc = DialogProcedure;
    private static readonly HookProc messageHookProc = MessageHookProcedure;
    private static nint darkBackgroundBrush;
    private static nint messageIcon;
    private static nint messageFont;
    private static bool ownsMessageIcon;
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
        writer.Write(WS_POPUP | WS_CAPTION | WS_SYSMENU | DS_MODALFRAME | DS_CENTER);
        writer.Write(0u);
        writer.Write((ushort)(offersFolder ? 4 : 3));
        writer.Write((short)0);
        writer.Write((short)0);
        writer.Write((short)320);
        writer.Write((short)176);
        writer.Write((ushort)0);
        writer.Write((ushort)0);
        WriteString(writer, "PodWin");

        WriteControl(
            writer,
            WS_CHILD | WS_VISIBLE | SS_ICON,
            12, 12, 16, 16,
            iconControlId, staticClass, "");
        WriteControl(
            writer,
            WS_CHILD | WS_VISIBLE | SS_NOPREFIX,
            44, 12, 264, 128,
            contentControlId, staticClass, "");
        if (offersFolder)
        {
            WriteControl(
                writer,
                WS_CHILD | WS_VISIBLE | WS_TABSTOP | BS_OWNERDRAW,
                112, 148, 104, 18,
                CrashGuidance.OpenFolderButtonId, buttonClass, "Open diagnostics folder");
        }
        WriteControl(
            writer,
            WS_CHILD | WS_VISIBLE | WS_TABSTOP | BS_OWNERDRAW,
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
                    SetDlgItemTextW(window, contentControlId, activeText);
                    ApplyMessageFontAndLayout(window);
                    SetMessageIcon(window);
                    _ = SendMessageW(window, DM_SETDEFID, closeControlId, 0);
                    _ = ShowWindow(window, SW_SHOWNORMAL);
                    _ = SetFocus(GetDlgItem(window, closeControlId));
                    return 0;
                case WM_DRAWITEM:
                    return DrawButton(lParam) ? 1 : 0;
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
                    if (ownsMessageIcon && messageIcon != 0)
                    {
                        _ = DestroyIcon(messageIcon);
                    }
                    messageIcon = 0;
                    ownsMessageIcon = false;
                    break;
            }
        }
        catch { }

        return 0;
    }

    private static nint MessageHookProcedure(int code, nint wParam, nint lParam)
    {
        try
        {
            if (code >= 0 && lParam != 0 && activeDialogWindow != 0)
            {
                var message = Marshal.PtrToStructure<NativeMessage>(lParam);
                if (message.Message == WM_KEYDOWN &&
                    GetAncestor(message.Window, GA_ROOT) == activeDialogWindow)
                {
                    var handled = false;
                    if (message.WParam == (nint)VK_RETURN)
                    {
                        var focused = GetFocus();
                        if (focused != 0)
                        {
                            var id = (int)GetDlgCtrlID(focused);
                            if (id is closeControlId or CrashGuidance.OpenFolderButtonId)
                            {
                                _ = SendMessageW(focused, BM_CLICK, 0, 0);
                                handled = true;
                            }
                        }
                    }
                    if (message.WParam == (nint)VK_C &&
                        (GetKeyState((int)VK_CONTROL) & 0x8000) != 0)
                    {
                        CopyToClipboard(activeDialogWindow, activeText);
                        handled = true;
                    }
                    if (handled)
                    {
                        message.Message = WM_NULL;
                        Marshal.StructureToPtr(message, lParam, fDeleteOld: false);
                    }
                }
            }
        }
        catch { }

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

        var textScale = ReadTextScale();
        var originalHeight = metrics.MessageFont.Height;
        var scaledHeight = (int)Math.Ceiling(Math.Abs(originalHeight) * textScale);
        metrics.MessageFont.Height = originalHeight < 0 ? -scaledHeight : scaledHeight;
        if (metrics.MessageFont.Width != 0)
            metrics.MessageFont.Width = (int)Math.Ceiling(metrics.MessageFont.Width * textScale);
        messageFont = CreateFontIndirectW(ref metrics.MessageFont);
        if (messageFont == 0)
            return;

        _ = SendMessageW(GetDlgItem(dialog, contentControlId), WM_SETFONT, messageFont, 1);
        if (activeGuidance?.OffersFolder == true)
            _ = SendMessageW(GetDlgItem(dialog, CrashGuidance.OpenFolderButtonId), WM_SETFONT, messageFont, 1);
        _ = SendMessageW(GetDlgItem(dialog, closeControlId), WM_SETFONT, messageFont, 1);
        SizeDialogToText(dialog, dpi, textScale);
    }

    private static void SizeDialogToText(nint dialog, uint dpi, double textScale)
    {
        var close = GetDlgItem(dialog, closeControlId);
        var folder = activeGuidance?.OffersFolder == true
            ? GetDlgItem(dialog, CrashGuidance.OpenFolderButtonId)
            : 0;
        var closeWidth = MeasureButtonWidth(close, "Close", dpi, textScale, out var closeHeight);
        var folderWidth = MeasureButtonWidth(
            folder, "Open diagnostics folder", dpi, textScale, out var folderHeight);
        var buttonHeight = Math.Max(closeHeight, folderHeight);
        var buttonRowWidth = closeWidth +
            (folder == 0 ? 0 : folderWidth + CrashDialogLayout.Metrics(dpi, textScale).ButtonGap);
        var metrics = CrashDialogLayout.Metrics(dpi, textScale);

        if (!GetClientRect(dialog, out var client) ||
            !GetWindowRect(dialog, out var outer))
            return;

        var monitorInfo = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfoW(MonitorFromWindow(dialog, MONITOR_DEFAULTTONEAREST), ref monitorInfo))
            return;

        var chromeWidth = outer.Width - client.Width;
        var chromeHeight = outer.Height - client.Height;
        var workWidth = monitorInfo.Work.Right - monitorInfo.Work.Left;
        var workHeight = monitorInfo.Work.Bottom - monitorInfo.Work.Top;
        var initialArea = CrashDialogLayout.FitClientArea(
            Math.Max(metrics.PreferredClientWidth, buttonRowWidth + metrics.Margin * 2),
            client.Height,
            workWidth,
            workHeight,
            chromeWidth,
            chromeHeight);
        var contentLeft = metrics.Margin + metrics.IconSize + metrics.IconGap;
        var contentWidth = Math.Max(1, initialArea.Width - contentLeft - metrics.Margin);
        var bodyHeight = MeasureBodyHeight(contentWidth);
        var contentBottom = Math.Max(metrics.IconSize, bodyHeight);
        var desiredClientHeight =
            metrics.Margin + contentBottom + metrics.ButtonGap + buttonHeight + metrics.Margin;
        var area = CrashDialogLayout.FitClientArea(
            initialArea.Width, desiredClientHeight, workWidth, workHeight, chromeWidth, chromeHeight);
        var outerWidth = area.Width + chromeWidth;
        var outerHeight = area.Height + chromeHeight;
        var left = Math.Max(
            monitorInfo.Work.Left,
            monitorInfo.Work.Left + (workWidth - outerWidth) / 2);
        var top = Math.Max(
            monitorInfo.Work.Top,
            monitorInfo.Work.Top + (workHeight - outerHeight) / 2);

        _ = SetWindowPos(dialog, 0, left, top, outerWidth, outerHeight, SWP_NOZORDER);
        var content = GetDlgItem(dialog, contentControlId);
        var buttonY = Math.Max(metrics.Margin, area.Height - metrics.Margin - buttonHeight);
        var textHeight = Math.Max(1, buttonY - metrics.Margin - metrics.ButtonGap);
        _ = MoveWindow(
            GetDlgItem(dialog, iconControlId), metrics.Margin, metrics.Margin,
            metrics.IconSize, metrics.IconSize, true);
        _ = MoveWindow(
            content, contentLeft, metrics.Margin, contentWidth, textHeight, true);
        var closeLeft = Math.Max(metrics.Margin, area.Width - metrics.Margin - closeWidth);
        _ = MoveWindow(close, closeLeft, buttonY, closeWidth, buttonHeight, true);
        if (folder != 0)
        {
            var folderLeft = Math.Max(metrics.Margin, closeLeft - metrics.ButtonGap - folderWidth);
            _ = MoveWindow(folder, folderLeft, buttonY, folderWidth, buttonHeight, true);
        }
    }

    private static int MeasureButtonWidth(
        nint button,
        string text,
        uint dpi,
        double textScale,
        out int buttonHeight)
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
                    buttonHeight = CrashDialogLayout.ButtonHeight(
                        size.Height, bounds.Height, dpi, textScale);
                    return CrashDialogLayout.ButtonWidth(
                        size.Width, bounds.Width, dpi, textScale);
                }
            }
            finally { _ = SelectObject(deviceContext, previous); }
        }
        finally { _ = ReleaseDC(button, deviceContext); }

        buttonHeight = bounds.Height;
        return bounds.Width;
    }

    private static int MeasureBodyHeight(int width)
    {
        var content = GetDlgItem(activeDialogWindow, contentControlId);
        var deviceContext = GetDC(content);
        if (deviceContext == 0)
            return 1;
        try
        {
            var previous = SelectObject(deviceContext, messageFont);
            try
            {
                var bounds = new Rect { Right = width };
                var height = DrawTextW(
                    deviceContext, activeText, activeText.Length, ref bounds,
                    DT_CALCRECT | DT_WORDBREAK);
                return height > 0 ? Math.Max(1, height) : 1;
            }
            finally { _ = SelectObject(deviceContext, previous); }
        }
        finally { _ = ReleaseDC(content, deviceContext); }
    }

    private static bool DrawButton(nint pointer)
    {
        if (pointer == 0)
            return false;
        var item = Marshal.PtrToStructure<DrawItemStruct>(pointer);
        var background = (item.State & ODS_SELECTED) != 0
            ? 0x004A4A4Au
            : 0x00383838u;
        var hasFocus = (item.State & ODS_FOCUS) != 0;
        var border = hasFocus || item.ControlId == closeControlId
            ? darkForegroundColor
            : 0x00808080u;
        var foreground = (item.State & ODS_DISABLED) != 0
            ? 0x00A0A0A0u
            : darkForegroundColor;
        var backgroundBrush = CreateSolidBrush(background);
        var borderBrush = CreateSolidBrush(border);
        try
        {
            _ = FillRect(item.DeviceContext, ref item.Bounds, backgroundBrush);
            _ = FrameRect(item.DeviceContext, ref item.Bounds, borderBrush);
            if (hasFocus)
            {
                var inner = item.Bounds;
                _ = InflateRect(ref inner, -1, -1);
                _ = FrameRect(item.DeviceContext, ref inner, borderBrush);
            }
            var textLength = GetWindowTextLengthW(item.Window);
            var textBuffer = new char[textLength + 1];
            _ = GetWindowTextW(item.Window, textBuffer, textBuffer.Length);
            var text = new string(textBuffer).TrimEnd('\0');
            var previousBackground = SetBkMode(item.DeviceContext, TRANSPARENT);
            var previousForeground = SetTextColor(item.DeviceContext, foreground);
            try
            {
                var textBounds = item.Bounds;
                _ = DrawTextW(
                    item.DeviceContext, text, text.Length, ref textBounds,
                    DT_CENTER | DT_SINGLELINE | DT_VCENTER);
            }
            finally
            {
                _ = SetTextColor(item.DeviceContext, previousForeground);
                _ = SetBkMode(item.DeviceContext, (uint)previousBackground);
            }
            return true;
        }
        finally
        {
            if (borderBrush != 0)
                _ = DeleteObject(borderBrush);
            if (backgroundBrush != 0)
                _ = DeleteObject(backgroundBrush);
        }
    }

    private static double ReadTextScale()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Accessibility", writable: false);
            if (key?.GetValue("TextScaleFactor") is int percent && percent > 0)
                return Math.Clamp(percent / 100d, 1, 4);
        }
        catch { }
        return 1;
    }

    private static void SetMessageIcon(nint dialog)
    {
        var dpi = Math.Max(96u, GetDpiForWindow(dialog));
        var size = CrashDialogLayout.Metrics(dpi, ReadTextScale()).IconSize;
        nint icon = 0;
        try
        {
            var result = LoadIconWithScaleDown(
                0, IDI_ERROR, size, size, out icon);
            ownsMessageIcon = result >= 0 && icon != 0;
        }
        catch (EntryPointNotFoundException) { }
        catch (DllNotFoundException) { }
        if (!ownsMessageIcon && icon != 0)
        {
            _ = DestroyIcon(icon);
            icon = 0;
        }
        messageIcon = ownsMessageIcon ? icon : LoadIconW(0, IDI_ERROR);
        _ = SendMessageW(
            GetDlgItem(dialog, iconControlId), STM_SETIMAGE, IMAGE_ICON, messageIcon);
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

    [StructLayout(LayoutKind.Sequential)]
    private struct DrawItemStruct
    {
        public uint ControlType;
        public uint ControlId;
        public uint ItemId;
        public uint Action;
        public uint State;
        public nint Window;
        public nint DeviceContext;
        public Rect Bounds;
        public nuint ItemData;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public uint Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;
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
    private static extern nint LoadIconW(nint instance, nint icon);

    [DllImport("comctl32.dll", ExactSpelling = true)]
    private static extern int LoadIconWithScaleDown(
        nint instance, nint name, int width, int height, out nint icon);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(nint icon);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint SetFocus(nint window);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint GetFocus();

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint GetDlgCtrlID(nint window);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(nint window, int command);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint SendMessageW(nint window, uint message, nint wParam, nint lParam);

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
    private static extern int SetBkMode(nint deviceContext, uint mode);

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
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FillRect(nint deviceContext, ref Rect rectangle, nint brush);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int FrameRect(nint deviceContext, ref Rect rectangle, nint brush);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool InflateRect(ref Rect rectangle, int x, int y);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int DrawTextW(
        nint deviceContext, string text, int length, ref Rect rectangle, uint format);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetWindowTextLengthW(nint window);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetWindowTextW(
        nint window, [Out] char[] text, int maximumCount);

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

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint MonitorFromWindow(nint window, uint flags);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfoW(nint monitor, ref MonitorInfo information);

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

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace MonitorSpaces.Windows;

internal static partial class NativeMethods
{
    internal const uint WM_NULL = 0x0000;
    internal const uint WM_DESTROY = 0x0002;
    internal const uint WM_PAINT = 0x000F;
    internal const uint WM_ERASEBKGND = 0x0014;
    internal const uint WM_SETTINGCHANGE = 0x001A;
    internal const uint WM_DISPLAYCHANGE = 0x007E;
    internal const uint WM_CONTEXTMENU = 0x007B;
    internal const uint WM_DEVICECHANGE = 0x0219;
    internal const uint WM_POWERBROADCAST = 0x0218;
    internal const uint WM_HOTKEY = 0x0312;
    internal const uint WM_TIMER = 0x0113;
    internal const uint WM_USER = 0x0400;
    internal const uint WM_APP = 0x8000;
    internal const uint WM_RBUTTONUP = 0x0205;
    internal const uint NIN_SELECT = WM_USER;
    internal const uint PBT_APMRESUMEAUTOMATIC = 0x0012;

    internal const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
    internal const uint EVENT_SYSTEM_MOVESIZEEND = 0x000B;
    internal const uint EVENT_OBJECT_CREATE = 0x8000;
    internal const uint EVENT_OBJECT_DESTROY = 0x8001;
    internal const uint EVENT_OBJECT_SHOW = 0x8002;
    internal const uint EVENT_OBJECT_HIDE = 0x8003;
    internal const uint EVENT_OBJECT_LOCATIONCHANGE = 0x800B;
    internal const int OBJID_WINDOW = 0;
    internal const int CHILDID_SELF = 0;
    internal const uint WINEVENT_OUTOFCONTEXT = 0x0000;
    internal const uint WINEVENT_SKIPOWNPROCESS = 0x0002;

    internal const uint MONITORINFOF_PRIMARY = 0x0001;
    internal const uint MONITOR_DEFAULTTONEAREST = 0x0002;
    internal const uint DISPLAY_DEVICE_ACTIVE = 0x00000001;

    internal const uint GA_ROOT = 2;
    internal const uint GW_OWNER = 4;
    internal const int GWL_STYLE = -16;
    internal const int GWL_EXSTYLE = -20;
    internal const long WS_CHILD = 0x40000000L;
    internal const long WS_POPUP = 0x80000000L;
    internal const long WS_CAPTION = 0x00C00000L;
    internal const long WS_EX_TOOLWINDOW = 0x00000080L;
    internal const long WS_EX_APPWINDOW = 0x00040000L;
    internal const uint WS_EX_TOPMOST = 0x00000008;
    internal const uint WS_EX_TOOLWINDOW_U = 0x00000080;
    internal const uint WS_EX_LAYERED = 0x00080000;
    internal const uint WS_EX_NOACTIVATE = 0x08000000;
    internal const uint SWP_NOACTIVATE = 0x0010;
    internal const uint SWP_SHOWWINDOW = 0x0040;
    internal const uint LWA_ALPHA = 0x00000002;
    internal const int TRANSPARENT = 1;
    internal const uint DT_CENTER = 0x00000001;
    internal const uint DT_VCENTER = 0x00000004;
    internal const uint DT_SINGLELINE = 0x00000020;
    internal const uint DT_END_ELLIPSIS = 0x00008000;
    internal const uint DT_NOPREFIX = 0x00000800;
    internal const uint DWMWA_CLOAKED = 14;

    internal const int SW_HIDE = 0;
    internal const int SW_SHOWNORMAL = 1;
    internal const int SW_SHOWMINIMIZED = 2;
    internal const int SW_SHOWMAXIMIZED = 3;
    internal const int SW_SHOWNOACTIVATE = 4;
    internal const int SW_SHOW = 5;
    internal const int SW_SHOWMINNOACTIVE = 7;
    internal const int SW_SHOWNA = 8;

    internal const uint MOD_ALT = 0x0001;
    internal const uint MOD_CONTROL = 0x0002;
    internal const uint MOD_SHIFT = 0x0004;
    internal const uint MOD_NOREPEAT = 0x4000;
    internal const uint VK_LEFT = 0x25;
    internal const uint VK_RIGHT = 0x27;
    internal const uint VK_1 = 0x31;

    internal const uint NIM_ADD = 0x00000000;
    internal const uint NIM_MODIFY = 0x00000001;
    internal const uint NIM_DELETE = 0x00000002;
    internal const uint NIM_SETVERSION = 0x00000004;
    internal const uint NOTIFYICON_VERSION_4 = 4;
    internal const uint NIF_MESSAGE = 0x00000001;
    internal const uint NIF_ICON = 0x00000002;
    internal const uint NIF_TIP = 0x00000004;
    internal const uint NIF_SHOWTIP = 0x00000080;
    internal const int IDI_APPLICATION = 32512;

    internal const uint MF_STRING = 0x00000000;
    internal const uint MF_GRAYED = 0x00000001;
    internal const uint MF_CHECKED = 0x00000008;
    internal const uint MF_POPUP = 0x00000010;
    internal const uint MF_SEPARATOR = 0x00000800;
    internal const uint TPM_RIGHTBUTTON = 0x0002;
    internal const uint TPM_RETURNCMD = 0x0100;

    internal static readonly nint HwndMessage = new(-3);
    internal static readonly nint DpiAwarenessPerMonitorV2 = new(-4);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial int SetProcessDpiAwarenessContext(nint dpiContext);

    [LibraryImport("kernel32.dll", EntryPoint = "GetModuleHandleW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint GetModuleHandle(string? moduleName);

    [LibraryImport("user32.dll", EntryPoint = "RegisterClassExW", SetLastError = true)]
    internal static partial ushort RegisterClassEx(in NativeWindowClass windowClass);

    [LibraryImport("user32.dll", EntryPoint = "UnregisterClassW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int UnregisterClass(string className, nint instance);

    [LibraryImport("user32.dll", EntryPoint = "CreateWindowExW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint CreateWindowEx(
        uint extendedStyle,
        string className,
        string windowName,
        uint style,
        int x,
        int y,
        int width,
        int height,
        nint parent,
        nint menu,
        nint instance,
        nint parameter);

    [LibraryImport("user32.dll", EntryPoint = "FindWindowW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint FindWindow(string className, string? windowName);

    [LibraryImport("user32.dll", EntryPoint = "SetPropW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int SetProp(nint window, string propertyName, nint data);

    [LibraryImport("user32.dll", EntryPoint = "GetPropW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint GetProp(nint window, string propertyName);

    [LibraryImport("user32.dll", EntryPoint = "RemovePropW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint RemoveProp(nint window, string propertyName);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial int DestroyWindow(nint window);

    [LibraryImport("user32.dll", EntryPoint = "DefWindowProcW")]
    internal static partial nint DefWindowProc(nint window, uint message, nuint wParam, nint lParam);

    [LibraryImport("user32.dll", EntryPoint = "GetMessageW", SetLastError = true)]
    internal static partial int GetMessage(out NativeMessage message, nint window, uint minimum, uint maximum);

    [LibraryImport("user32.dll")]
    internal static partial int TranslateMessage(in NativeMessage message);

    [LibraryImport("user32.dll", EntryPoint = "DispatchMessageW")]
    internal static partial nint DispatchMessage(in NativeMessage message);

    [LibraryImport("user32.dll")]
    internal static partial void PostQuitMessage(int exitCode);

    [LibraryImport("user32.dll", EntryPoint = "PostMessageW", SetLastError = true)]
    internal static partial int PostMessage(nint window, uint message, nuint wParam, nint lParam);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial nuint SetTimer(nint window, nuint timerId, uint milliseconds, nint timerProcedure);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial int KillTimer(nint window, nuint timerId);

    [LibraryImport("user32.dll", EntryPoint = "RegisterWindowMessageW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint RegisterWindowMessage(string value);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial int RegisterHotKey(nint window, int id, uint modifiers, uint virtualKey);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial int UnregisterHotKey(nint window, int id);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial nint SetWinEventHook(
        uint eventMinimum,
        uint eventMaximum,
        nint module,
        nint callback,
        uint processId,
        uint threadId,
        uint flags);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial int UnhookWinEvent(nint hook);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial int EnumWindows(nint callback, nint lParam);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial int EnumDisplayMonitors(nint deviceContext, nint clipRect, nint callback, nint data);

    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW", SetLastError = true)]
    internal static partial int GetMonitorInfo(nint monitor, ref NativeMonitorInfo info);

    [LibraryImport("user32.dll", EntryPoint = "EnumDisplayDevicesW", SetLastError = true)]
    internal static unsafe partial int EnumDisplayDevices(char* device, uint deviceNumber, ref NativeDisplayDevice displayDevice, uint flags);

    [LibraryImport("user32.dll")]
    internal static partial nint MonitorFromWindow(nint window, uint flags);

    [LibraryImport("user32.dll")]
    internal static partial nint MonitorFromPoint(NativePoint point, uint flags);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial int GetWindowRect(nint window, out NativeRect rect);

    [LibraryImport("user32.dll")]
    internal static partial int GetCursorPos(out NativePoint point);

    [LibraryImport("user32.dll")]
    internal static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll")]
    internal static partial int SetForegroundWindow(nint window);

    [LibraryImport("user32.dll")]
    internal static partial int IsWindow(nint window);

    [LibraryImport("user32.dll")]
    internal static partial int IsWindowVisible(nint window);

    [LibraryImport("user32.dll")]
    internal static partial int IsIconic(nint window);

    [LibraryImport("user32.dll")]
    internal static partial nint GetAncestor(nint window, uint flags);

    [LibraryImport("user32.dll")]
    internal static partial nint GetWindow(nint window, uint command);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    internal static partial nint GetWindowLongPtr(nint window, int index);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial uint GetWindowThreadProcessId(nint window, out uint processId);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowTextW", SetLastError = true)]
    internal static unsafe partial int GetWindowText(nint window, char* text, int maximumCount);

    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW", SetLastError = true)]
    internal static unsafe partial int GetClassName(nint window, char* className, int maximumCount);

    [LibraryImport("dwmapi.dll")]
    internal static partial int DwmGetWindowAttribute(nint window, uint attribute, out int value, uint size);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial int GetWindowPlacement(nint window, ref NativeWindowPlacement placement);

    [LibraryImport("user32.dll")]
    internal static partial int ShowWindow(nint window, int command);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial int SetWindowPos(
        nint window,
        nint insertAfter,
        int x,
        int y,
        int width,
        int height,
        uint flags);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial int SetLayeredWindowAttributes(nint window, uint colorKey, byte alpha, uint flags);

    [LibraryImport("user32.dll")]
    internal static partial uint GetDpiForWindow(nint window);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial int InvalidateRect(nint window, nint rect, int erase);

    [LibraryImport("user32.dll")]
    internal static partial nint BeginPaint(nint window, out NativePaintStruct paint);

    [LibraryImport("user32.dll")]
    internal static partial int EndPaint(nint window, in NativePaintStruct paint);

    [LibraryImport("user32.dll")]
    internal static partial int GetClientRect(nint window, out NativeRect rect);

    [LibraryImport("user32.dll")]
    internal static partial int FillRect(nint deviceContext, in NativeRect rect, nint brush);

    [LibraryImport("user32.dll", EntryPoint = "DrawTextW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int DrawText(nint deviceContext, string text, int count, ref NativeRect rect, uint format);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial int SetWindowRgn(nint window, nint region, int redraw);

    [LibraryImport("gdi32.dll")]
    internal static partial nint CreateSolidBrush(uint color);

    [LibraryImport("gdi32.dll")]
    internal static partial nint CreateRoundRectRgn(int left, int top, int right, int bottom, int width, int height);

    [LibraryImport("gdi32.dll")]
    internal static partial nint SelectObject(nint deviceContext, nint value);

    [LibraryImport("gdi32.dll")]
    internal static partial uint SetTextColor(nint deviceContext, uint color);

    [LibraryImport("gdi32.dll")]
    internal static partial int SetBkMode(nint deviceContext, int mode);

    [LibraryImport("gdi32.dll", EntryPoint = "CreateFontW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint CreateFont(
        int height,
        int width,
        int escapement,
        int orientation,
        int weight,
        uint italic,
        uint underline,
        uint strikeOut,
        uint characterSet,
        uint outputPrecision,
        uint clipPrecision,
        uint quality,
        uint pitchAndFamily,
        string faceName);

    [LibraryImport("gdi32.dll")]
    internal static partial int DeleteObject(nint value);

    [LibraryImport("shell32.dll", EntryPoint = "Shell_NotifyIconW", SetLastError = true)]
    internal static partial int ShellNotifyIcon(uint message, ref NativeNotifyIconData data);

    [LibraryImport("user32.dll", EntryPoint = "LoadIconW")]
    internal static partial nint LoadIcon(nint instance, nint iconName);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial nint CreatePopupMenu();

    [LibraryImport("user32.dll", EntryPoint = "AppendMenuW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int AppendMenu(nint menu, uint flags, nuint item, string? text);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial uint TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint window, nint parameters);

    [LibraryImport("user32.dll")]
    internal static partial int DestroyMenu(nint menu);

    [LibraryImport("user32.dll", EntryPoint = "MessageBoxW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int MessageBox(nint window, string text, string caption, uint type);

    [LibraryImport("shell32.dll", EntryPoint = "ShellExecuteW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint ShellExecute(nint window, string operation, string file, string? parameters, string? directory, int showCommand);

    internal static int LastError => Marshal.GetLastWin32Error();
}

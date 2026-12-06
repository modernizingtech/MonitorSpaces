using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace MonitorSpaces.Windows;

/// <summary>
/// A short-lived, non-activating confirmation surface. It deliberately uses a
/// tiny Win32 window so enabling it does not keep a UI framework resident.
/// </summary>
public sealed unsafe class WorkspaceIndicatorWindow : IDisposable
{
    private const string WindowClassName = "MonitorSpaces.WorkspaceIndicator.v1";
    private const int WidthAt96Dpi = 320;
    private const int HeightAt96Dpi = 82;
    private const uint DrawFlags = NativeMethods.DT_CENTER | NativeMethods.DT_VCENTER |
                                   NativeMethods.DT_SINGLELINE | NativeMethods.DT_END_ELLIPSIS |
                                   NativeMethods.DT_NOPREFIX;
    private static WorkspaceIndicatorWindow? s_instance;

    private readonly nint _messageWindow;
    private readonly nint _module;
    private nint _backgroundBrush;
    private nint _accentBrush;
    private nint _titleFont;
    private nint _detailFont;
    private uint _fontDpi;
    private string _title = string.Empty;
    private string _detail = string.Empty;
    private bool _classRegistered;
    private bool _disposed;

    public WorkspaceIndicatorWindow(nint messageWindow)
    {
        if (Interlocked.CompareExchange(ref s_instance, this, null) is not null)
        {
            throw new InvalidOperationException("Only one workspace indicator may exist per process.");
        }

        _messageWindow = messageWindow;
        _module = NativeMethods.GetModuleHandle(null);
        _backgroundBrush = NativeMethods.CreateSolidBrush(ColorRef(40, 36, 70));
        _accentBrush = NativeMethods.CreateSolidBrush(ColorRef(124, 92, 252));
        if (_backgroundBrush == 0 || _accentBrush == 0)
        {
            Dispose();
            throw new InvalidOperationException("Could not allocate workspace-indicator brushes.");
        }

        fixed (char* className = WindowClassName)
        {
            var windowClass = new NativeWindowClass
            {
                Size = (uint)sizeof(NativeWindowClass),
                WindowProcedure = (nint)(delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nint>)&WindowProcedure,
                Instance = _module,
                BackgroundBrush = _backgroundBrush,
                ClassName = (nint)className,
            };
            if (NativeMethods.RegisterClassEx(in windowClass) == 0)
            {
                Dispose();
                throw new InvalidOperationException($"Could not register the workspace indicator ({NativeMethods.LastError}).");
            }

            _classRegistered = true;
        }

        WindowHandle = NativeMethods.CreateWindowEx(
            NativeMethods.WS_EX_TOPMOST | NativeMethods.WS_EX_TOOLWINDOW_U |
            NativeMethods.WS_EX_LAYERED | NativeMethods.WS_EX_NOACTIVATE,
            WindowClassName,
            string.Empty,
            unchecked((uint)NativeMethods.WS_POPUP),
            0,
            0,
            WidthAt96Dpi,
            HeightAt96Dpi,
            0,
            0,
            _module,
            0);
        if (WindowHandle == 0)
        {
            Dispose();
            throw new InvalidOperationException($"Could not create the workspace indicator ({NativeMethods.LastError}).");
        }

        _ = NativeMethods.SetLayeredWindowAttributes(WindowHandle, 0, 242, NativeMethods.LWA_ALPHA);
    }

    public nint WindowHandle { get; private set; }

    public bool IsVisible => WindowHandle != 0 && NativeMethods.IsWindowVisible(WindowHandle) != 0;

    public nint CurrentMonitorHandle => WindowHandle == 0
        ? 0
        : NativeMethods.MonitorFromWindow(WindowHandle, NativeMethods.MONITOR_DEFAULTTONEAREST);

    public uint CurrentDpi => WindowHandle == 0 ? 0 : NativeMethods.GetDpiForWindow(WindowHandle);

    public void Show(PhysicalMonitor monitor, string workspaceName, int workspaceNumber)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _title = string.IsNullOrWhiteSpace(workspaceName) ? $"Workspace {workspaceNumber}" : workspaceName;
        _detail = monitor.DisplayName;

        // Move while hidden first so GetDpiForWindow resolves the target display.
        _ = NativeMethods.SetWindowPos(
            WindowHandle,
            new nint(-1),
            monitor.WorkArea.Left,
            monitor.WorkArea.Top,
            WidthAt96Dpi,
            HeightAt96Dpi,
            NativeMethods.SWP_NOACTIVATE);
        var dpi = NativeMethods.GetDpiForWindow(WindowHandle);
        if (dpi == 0) { dpi = 96; }
        EnsureFonts(dpi);

        var width = Scale(WidthAt96Dpi, dpi);
        var height = Scale(HeightAt96Dpi, dpi);
        var x = monitor.WorkArea.Left + (((monitor.WorkArea.Right - monitor.WorkArea.Left) - width) / 2);
        var y = monitor.WorkArea.Top + Scale(38, dpi);
        var radius = Scale(16, dpi);
        var region = NativeMethods.CreateRoundRectRgn(0, 0, width + 1, height + 1, radius, radius);
        if (region != 0 && NativeMethods.SetWindowRgn(WindowHandle, region, 0) == 0)
        {
            _ = NativeMethods.DeleteObject(region);
        }

        _ = NativeMethods.InvalidateRect(WindowHandle, 0, 1);
        _ = NativeMethods.SetWindowPos(
            WindowHandle,
            new nint(-1),
            x,
            y,
            width,
            height,
            NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
        _ = NativeMethods.ShowWindow(WindowHandle, NativeMethods.SW_SHOWNOACTIVATE);
        _ = NativeMethods.KillTimer(_messageWindow, DesktopMessages.WorkspaceIndicatorTimerId);
        _ = NativeMethods.SetTimer(_messageWindow, DesktopMessages.WorkspaceIndicatorTimerId, 1_250, 0);
    }

    public void Hide()
    {
        if (_disposed) { return; }
        _ = NativeMethods.KillTimer(_messageWindow, DesktopMessages.WorkspaceIndicatorTimerId);
        if (WindowHandle != 0)
        {
            _ = NativeMethods.ShowWindow(WindowHandle, NativeMethods.SW_HIDE);
        }
    }

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        _ = NativeMethods.KillTimer(_messageWindow, DesktopMessages.WorkspaceIndicatorTimerId);
        if (WindowHandle != 0)
        {
            _ = NativeMethods.DestroyWindow(WindowHandle);
            WindowHandle = 0;
        }

        if (_classRegistered && _module != 0)
        {
            _ = NativeMethods.UnregisterClass(WindowClassName, _module);
            _classRegistered = false;
        }

        // The class owns the background-brush reference until it is unregistered.
        DeleteFont(ref _titleFont);
        DeleteFont(ref _detailFont);
        DeleteObject(ref _backgroundBrush);
        DeleteObject(ref _accentBrush);

        Interlocked.CompareExchange(ref s_instance, null, this);
    }

    private void Paint(nint window)
    {
        var deviceContext = NativeMethods.BeginPaint(window, out var paint);
        if (deviceContext == 0) { return; }
        try
        {
            _ = NativeMethods.GetClientRect(window, out var client);
            _ = NativeMethods.FillRect(deviceContext, in client, _backgroundBrush);
            var dpi = NativeMethods.GetDpiForWindow(window);
            if (dpi == 0) { dpi = 96; }
            EnsureFonts(dpi);

            var accent = new NativeRect(0, 0, Scale(5, dpi), client.Bottom);
            _ = NativeMethods.FillRect(deviceContext, in accent, _accentBrush);
            _ = NativeMethods.SetBkMode(deviceContext, NativeMethods.TRANSPARENT);

            var titleRect = new NativeRect(
                Scale(18, dpi),
                Scale(10, dpi),
                client.Right - Scale(18, dpi),
                Scale(49, dpi));
            var previousFont = NativeMethods.SelectObject(deviceContext, _titleFont);
            _ = NativeMethods.SetTextColor(deviceContext, ColorRef(255, 255, 255));
            _ = NativeMethods.DrawText(deviceContext, _title, -1, ref titleRect, DrawFlags);

            var detailRect = new NativeRect(
                Scale(18, dpi),
                Scale(43, dpi),
                client.Right - Scale(18, dpi),
                client.Bottom - Scale(7, dpi));
            _ = NativeMethods.SelectObject(deviceContext, _detailFont);
            _ = NativeMethods.SetTextColor(deviceContext, ColorRef(205, 201, 224));
            _ = NativeMethods.DrawText(deviceContext, _detail, -1, ref detailRect, DrawFlags);
            _ = NativeMethods.SelectObject(deviceContext, previousFont);
        }
        finally
        {
            _ = NativeMethods.EndPaint(window, in paint);
        }
    }

    private void EnsureFonts(uint dpi)
    {
        if (_fontDpi == dpi && _titleFont != 0 && _detailFont != 0) { return; }
        DeleteFont(ref _titleFont);
        DeleteFont(ref _detailFont);
        _titleFont = NativeMethods.CreateFont(-Scale(20, dpi), 0, 0, 0, 600, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI Variable Display");
        _detailFont = NativeMethods.CreateFont(-Scale(12, dpi), 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI Variable Text");
        _fontDpi = dpi;
    }

    private static int Scale(int value, uint dpi) => unchecked((int)((value * dpi + 48) / 96));

    private static uint ColorRef(byte red, byte green, byte blue) =>
        red | ((uint)green << 8) | ((uint)blue << 16);

    private static void DeleteFont(ref nint font) => DeleteObject(ref font);

    private static void DeleteObject(ref nint value)
    {
        if (value == 0) { return; }
        _ = NativeMethods.DeleteObject(value);
        value = 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint WindowProcedure(nint window, uint message, nuint wParam, nint lParam)
    {
        try
        {
            if (message == NativeMethods.WM_PAINT)
            {
                s_instance?.Paint(window);
                return 0;
            }

            if (message == NativeMethods.WM_ERASEBKGND)
            {
                return 1;
            }
        }
        catch
        {
            // Exceptions cannot cross a native window-procedure boundary.
        }

        return NativeMethods.DefWindowProc(window, message, wParam, lParam);
    }
}

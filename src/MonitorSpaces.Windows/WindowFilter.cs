namespace MonitorSpaces.Windows;

public sealed record WindowFilterResult(bool IsEligible, string Reason, string ClassName, string Title, uint ProcessId);

public sealed class WindowFilter
{
    private static readonly HashSet<string> ExcludedClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "#32768",                         // Native menus.
        "tooltips_class32",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "Progman",
        "WorkerW",
        "DV2ControlHost",
        "MultitaskingViewFrame",
        "TaskListThumbnailWnd",
        "XamlExplorerHostIslandWindow",
        "Windows.UI.Core.CoreWindow",    // Start/search/notification surfaces.
        "IndependentDesktops.MessageWindow.v1",
    };

    private readonly uint _ownProcessId = (uint)Environment.ProcessId;
    private readonly IDesktopLogger _logger;

    public WindowFilter(IDesktopLogger? logger = null)
    {
        _logger = logger ?? NullDesktopLogger.Instance;
    }

    public unsafe WindowFilterResult Evaluate(nint window, bool ownerIsManaged)
    {
        var className = GetClassName(window);
        var title = GetWindowTitle(window);
        NativeMethods.GetWindowThreadProcessId(window, out var processId);

        WindowFilterResult Exclude(string reason)
        {
            if (_logger.IsDebugEnabled)
            {
                _logger.Debug($"Excluded HWND 0x{window:X} pid={processId} class='{className}' title='{title}': {reason}");
            }

            return new(false, reason, className, title, processId);
        }

        if (window == 0 || NativeMethods.IsWindow(window) == 0)
        {
            return Exclude("not a surviving window");
        }

        if (NativeMethods.GetAncestor(window, NativeMethods.GA_ROOT) != window)
        {
            return Exclude("not a root top-level window");
        }

        if (processId == _ownProcessId)
        {
            return Exclude("owned by MonitorSpaces");
        }

        if (NativeWindowApi.IsInfrastructureWindow(window))
        {
            return Exclude("MonitorSpaces infrastructure window");
        }

        var style = NativeMethods.GetWindowLongPtr(window, NativeMethods.GWL_STYLE).ToInt64();
        if ((style & NativeMethods.WS_CHILD) != 0)
        {
            return Exclude("WS_CHILD window");
        }

        if (IsLikelyBorderlessFullscreen(window, style))
        {
            return Exclude("borderless fullscreen popup; conservatively unmanaged");
        }

        if (ExcludedClasses.Contains(className))
        {
            return Exclude("shell or transient infrastructure class");
        }

        if (NativeMethods.DwmGetWindowAttribute(window, NativeMethods.DWMWA_CLOAKED, out var cloaked, sizeof(int)) == 0 &&
            cloaked != 0)
        {
            return Exclude("DWM-cloaked window");
        }

        var extendedStyle = NativeMethods.GetWindowLongPtr(window, NativeMethods.GWL_EXSTYLE).ToInt64();
        if ((extendedStyle & NativeMethods.WS_EX_TOOLWINDOW) != 0 &&
            (extendedStyle & NativeMethods.WS_EX_APPWINDOW) == 0 &&
            !ownerIsManaged)
        {
            return Exclude("unowned tool/helper window");
        }

        if (NativeMethods.IsWindowVisible(window) == 0)
        {
            return Exclude("not currently visible and not already managed");
        }

        if (string.IsNullOrWhiteSpace(title) && !ownerIsManaged)
        {
            return Exclude("untitled unowned window");
        }

        return new(true, "eligible user-facing top-level window", className, title, processId);
    }

    public unsafe bool IsLikelyBorderlessFullscreen(nint window)
    {
        var style = NativeMethods.GetWindowLongPtr(window, NativeMethods.GWL_STYLE).ToInt64();
        return IsLikelyBorderlessFullscreen(window, style);
    }

    public static unsafe string GetWindowTitle(nint window)
    {
        Span<char> buffer = stackalloc char[512];
        fixed (char* text = buffer)
        {
            var length = NativeMethods.GetWindowText(window, text, buffer.Length);
            return length > 0 ? new string(text, 0, length) : string.Empty;
        }
    }

    public static unsafe string GetClassName(nint window)
    {
        Span<char> buffer = stackalloc char[256];
        fixed (char* text = buffer)
        {
            var length = NativeMethods.GetClassName(window, text, buffer.Length);
            return length > 0 ? new string(text, 0, length) : string.Empty;
        }
    }

    private static unsafe bool IsLikelyBorderlessFullscreen(nint window, long style)
    {
        if ((style & NativeMethods.WS_POPUP) == 0 || (style & NativeMethods.WS_CAPTION) != 0 ||
            NativeMethods.GetWindowRect(window, out var windowRect) == 0)
        {
            return false;
        }

        var monitorHandle = NativeMethods.MonitorFromWindow(window, NativeMethods.MONITOR_DEFAULTTONEAREST);
        var monitor = new NativeMonitorInfo { Size = (uint)sizeof(NativeMonitorInfo) };
        if (monitorHandle == 0 || NativeMethods.GetMonitorInfo(monitorHandle, ref monitor) == 0)
        {
            return false;
        }

        const int tolerance = 2;
        return Math.Abs(windowRect.Left - monitor.Monitor.Left) <= tolerance &&
               Math.Abs(windowRect.Top - monitor.Monitor.Top) <= tolerance &&
               Math.Abs(windowRect.Right - monitor.Monitor.Right) <= tolerance &&
               Math.Abs(windowRect.Bottom - monitor.Monitor.Bottom) <= tolerance;
    }
}

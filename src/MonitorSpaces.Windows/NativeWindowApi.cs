using MonitorSpaces.Core;

namespace MonitorSpaces.Windows;

public static class NativeWindowApi
{
    private const string MessageWindowClass = "IndependentDesktops.MessageWindow.v1";
    private const string InfrastructureWindowProperty = "MonitorSpaces.Infrastructure.v1";

    public static void EnablePerMonitorDpiAwareness() =>
        NativeMethods.SetProcessDpiAwarenessContext(NativeMethods.DpiAwarenessPerMonitorV2);

    public static WindowId? GetForegroundWindow()
    {
        var window = NativeMethods.GetForegroundWindow();
        return window == 0 ? null : WindowId.FromIntPtr(window);
    }

    public static WindowId? GetOwner(WindowId id)
    {
        var owner = NativeMethods.GetWindow(id.ToIntPtr(), NativeMethods.GW_OWNER);
        return owner == 0 ? null : WindowId.FromIntPtr(owner);
    }

    public static bool IsWindow(WindowId id) => NativeMethods.IsWindow(id.ToIntPtr()) != 0;

    public static bool IsVisible(WindowId id) => NativeMethods.IsWindowVisible(id.ToIntPtr()) != 0;

    public static bool MarkInfrastructureWindow(nint window) =>
        window != 0 && NativeMethods.SetProp(window, InfrastructureWindowProperty, new nint(1)) != 0;

    public static void UnmarkInfrastructureWindow(nint window)
    {
        if (window != 0)
        {
            _ = NativeMethods.RemoveProp(window, InfrastructureWindowProperty);
        }
    }

    public static bool IsInfrastructureWindow(nint window) =>
        window != 0 && NativeMethods.GetProp(window, InfrastructureWindowProperty) != 0;

    public static uint GetProcessId(WindowId id)
    {
        NativeMethods.GetWindowThreadProcessId(id.ToIntPtr(), out var processId);
        return processId;
    }

    public static void DebounceTopologyRefresh(nint messageWindow, uint milliseconds = 500)
    {
        NativeMethods.KillTimer(messageWindow, DesktopMessages.TopologyTimerId);
        NativeMethods.SetTimer(messageWindow, DesktopMessages.TopologyTimerId, milliseconds, 0);
    }

    public static void CancelTopologyRefresh(nint messageWindow) =>
        NativeMethods.KillTimer(messageWindow, DesktopMessages.TopologyTimerId);

    public static bool PostMessage(nint window, uint message) =>
        NativeMethods.PostMessage(window, message, 0, 0) != 0;

    public static bool TrySignalExistingInstance(uint message, int waitMilliseconds = 0)
    {
        var deadline = Environment.TickCount64 + Math.Max(0, waitMilliseconds);
        do
        {
            var window = NativeMethods.FindWindow(MessageWindowClass, "Independent Desktops");
            if (window != 0 && NativeMethods.PostMessage(window, message, 0, 0) != 0)
            {
                return true;
            }

            if (Environment.TickCount64 >= deadline)
            {
                return false;
            }

            // Used only by short-lived --restore/--exit clients while the owner
            // process is between mutex acquisition and message-window creation.
            Thread.Sleep(50);
        }
        while (true);
    }
}

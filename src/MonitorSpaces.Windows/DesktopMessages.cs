namespace MonitorSpaces.Windows;

public static class DesktopMessages
{
    public const uint WindowEvent = NativeMethods.WM_APP + 10;
    public const uint TrayCallback = NativeMethods.WM_APP + 11;
    public const uint ExitRequested = NativeMethods.WM_APP + 12;
    public const uint RestoreRequested = NativeMethods.WM_APP + 13;
    public const uint OpenSettingsRequested = NativeMethods.WM_APP + 14;
    public const uint ControlCommand = NativeMethods.WM_APP + 15;
    public const nuint TopologyTimerId = 42;
    public const nuint WorkspaceIndicatorTimerId = 43;
    public const uint Hotkey = NativeMethods.WM_HOTKEY;
    public const uint Timer = NativeMethods.WM_TIMER;
    public const uint DisplayChange = NativeMethods.WM_DISPLAYCHANGE;
    public const uint DeviceChange = NativeMethods.WM_DEVICECHANGE;
    public const uint SettingChange = NativeMethods.WM_SETTINGCHANGE;
    public const uint PowerBroadcast = NativeMethods.WM_POWERBROADCAST;
    public const uint AutomaticResume = NativeMethods.PBT_APMRESUMEAUTOMATIC;

    public const uint EventForeground = NativeMethods.EVENT_SYSTEM_FOREGROUND;
    public const uint EventMoveSizeEnd = NativeMethods.EVENT_SYSTEM_MOVESIZEEND;
    public const uint EventWindowCreate = NativeMethods.EVENT_OBJECT_CREATE;
    public const uint EventWindowDestroy = NativeMethods.EVENT_OBJECT_DESTROY;
    public const uint EventWindowShow = NativeMethods.EVENT_OBJECT_SHOW;
    public const uint EventWindowHide = NativeMethods.EVENT_OBJECT_HIDE;
    public const uint EventWindowLocationChange = NativeMethods.EVENT_OBJECT_LOCATIONCHANGE;
}

public interface IWin32MessageHandler
{
    bool TryHandleMessage(nint window, uint message, nuint wParam, nint lParam, out nint result);
}

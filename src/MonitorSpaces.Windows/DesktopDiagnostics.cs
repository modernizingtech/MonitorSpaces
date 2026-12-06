namespace MonitorSpaces.Windows;

public static class DesktopDiagnostics
{
    public static void Show(nint owner, string message) =>
        NativeMethods.MessageBox(owner, message, "MonitorSpaces — Diagnostics", 0x00000040);

    public static bool OpenLogFile(nint owner, string path)
    {
        var result = NativeMethods.ShellExecute(owner, "open", path, null, null, NativeMethods.SW_SHOWNORMAL);
        return result.ToInt64() > 32;
    }
}

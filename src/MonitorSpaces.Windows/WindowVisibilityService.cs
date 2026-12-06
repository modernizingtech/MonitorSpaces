using MonitorSpaces.Core;

namespace MonitorSpaces.Windows;

public sealed class WindowVisibilityService
{
    private const string RecoveryPropertyName = "IndependentDesktops.Hidden.v1";

    public bool TryCapture(WindowId id, out WindowPlacementSnapshot placement)
    {
        var native = new NativeWindowPlacement { Length = (uint)System.Runtime.InteropServices.Marshal.SizeOf<NativeWindowPlacement>() };
        if (NativeMethods.GetWindowPlacement(id.ToIntPtr(), ref native) == 0)
        {
            placement = default!;
            return false;
        }

        placement = ToSnapshot(native);
        return true;
    }

    public bool TryHide(WindowId id)
    {
        var window = id.ToIntPtr();
        if (NativeMethods.IsWindow(window) == 0)
        {
            return false;
        }

        _ = NativeMethods.ShowWindow(window, NativeMethods.SW_HIDE);
        return NativeMethods.IsWindowVisible(window) == 0;
    }

    /// <summary>
    /// Re-exposes a window without applying WINDOWPLACEMENT. ShowWindow(SW_HIDE)
    /// leaves the native geometry and state intact; writing the captured normal
    /// rectangle back during every switch is both unnecessary and destructive to
    /// Windows 11's separately-maintained snap state.
    /// </summary>
    public bool TryRestore(WindowId id, WindowPlacementSnapshot placement)
    {
        _ = placement;
        return TryShowPreservingState(id);
    }

    public bool TryShowPreservingState(WindowId id)
    {
        var window = id.ToIntPtr();
        if (NativeMethods.IsWindow(window) == 0)
        {
            return false;
        }

        // The placement is still durably captured for recovery evidence and
        // diagnostics. SW_SHOWNA exposes the window in its current native size,
        // position, minimized/maximized state, and snap state without activation.
        _ = NativeMethods.ShowWindow(window, NativeMethods.SW_SHOWNA);
        return NativeMethods.IsWindowVisible(window) != 0;
    }

    public bool TryEmergencyShow(WindowId id)
    {
        var window = id.ToIntPtr();
        if (NativeMethods.IsWindow(window) == 0)
        {
            return false;
        }

        _ = NativeMethods.ShowWindow(window, NativeMethods.SW_SHOW);
        return NativeMethods.IsWindowVisible(window) != 0;
    }

    public bool TryFocus(WindowId id)
    {
        var window = id.ToIntPtr();
        return NativeMethods.IsWindow(window) != 0 &&
               NativeMethods.IsWindowVisible(window) != 0 &&
               NativeMethods.IsIconic(window) == 0 &&
               NativeMethods.SetForegroundWindow(window) != 0;
    }

    public bool IsVisible(WindowId id) => NativeMethods.IsWindowVisible(id.ToIntPtr()) != 0;

    public bool TryMarkForRecovery(WindowId id) =>
        NativeMethods.SetProp(id.ToIntPtr(), RecoveryPropertyName, new nint(1)) != 0;

    public bool HasRecoveryMarker(WindowId id) =>
        NativeMethods.GetProp(id.ToIntPtr(), RecoveryPropertyName) != 0;

    public void ClearRecoveryMarker(WindowId id)
    {
        if (NativeMethods.IsWindow(id.ToIntPtr()) != 0)
        {
            NativeMethods.RemoveProp(id.ToIntPtr(), RecoveryPropertyName);
        }
    }

    public static uint GetProcessId(WindowId id)
    {
        NativeMethods.GetWindowThreadProcessId(id.ToIntPtr(), out var processId);
        return processId;
    }

    private static WindowPlacementSnapshot ToSnapshot(NativeWindowPlacement placement) =>
        new(
            placement.Flags,
            placement.ShowCommand,
            placement.MinPosition.X,
            placement.MinPosition.Y,
            placement.MaxPosition.X,
            placement.MaxPosition.Y,
            placement.NormalPosition.Left,
            placement.NormalPosition.Top,
            placement.NormalPosition.Right,
            placement.NormalPosition.Bottom);

}

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace MonitorSpaces.Windows;

public static unsafe class WindowEnumerator
{
    private static List<nint>? s_target;

    public static IReadOnlyList<nint> EnumerateTopLevelWindows()
    {
        var windows = new List<nint>();
        if (Interlocked.CompareExchange(ref s_target, windows, null) is not null)
        {
            throw new InvalidOperationException("Window enumeration is already active.");
        }

        try
        {
            var callback = (nint)(delegate* unmanaged[Stdcall]<nint, nint, int>)&EnumCallback;
            if (NativeMethods.EnumWindows(callback, 0) == 0 && NativeMethods.LastError != 0)
            {
                throw new InvalidOperationException($"EnumWindows failed ({NativeMethods.LastError}).");
            }
        }
        finally
        {
            s_target = null;
        }

        return windows;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int EnumCallback(nint window, nint data)
    {
        s_target?.Add(window);
        return 1;
    }
}

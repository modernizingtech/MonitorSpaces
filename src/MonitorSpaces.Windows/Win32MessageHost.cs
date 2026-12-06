using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace MonitorSpaces.Windows;

public sealed unsafe class Win32MessageHost : IDisposable
{
    private const string WindowClassName = "IndependentDesktops.MessageWindow.v1";
    private static IWin32MessageHandler? s_handler;
    private readonly nint _instance;
    private bool _disposed;

    public Win32MessageHost(IWin32MessageHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        if (Interlocked.CompareExchange(ref s_handler, handler, null) is not null)
        {
            throw new InvalidOperationException("Only one MonitorSpaces message host may exist per process.");
        }

        _instance = NativeMethods.GetModuleHandle(null);
        fixed (char* className = WindowClassName)
        {
            var windowClass = new NativeWindowClass
            {
                Size = (uint)sizeof(NativeWindowClass),
                WindowProcedure = (nint)(delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nint>)&WindowProcedure,
                Instance = _instance,
                ClassName = (nint)className,
            };

            if (NativeMethods.RegisterClassEx(in windowClass) == 0)
            {
                s_handler = null;
                throw new InvalidOperationException($"RegisterClassEx failed ({NativeMethods.LastError}).");
            }
        }

        WindowHandle = NativeMethods.CreateWindowEx(
            0,
            WindowClassName,
            "Independent Desktops",
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            _instance,
            0);

        if (WindowHandle == 0)
        {
            NativeMethods.UnregisterClass(WindowClassName, _instance);
            s_handler = null;
            throw new InvalidOperationException($"CreateWindowEx failed ({NativeMethods.LastError}).");
        }
    }

    public nint WindowHandle { get; }

    public int RunMessageLoop()
    {
        while (true)
        {
            var result = NativeMethods.GetMessage(out var message, 0, 0, 0);
            if (result == 0)
            {
                return unchecked((int)message.WParam);
            }

            if (result < 0)
            {
                throw new InvalidOperationException($"GetMessage failed ({NativeMethods.LastError}).");
            }

            NativeMethods.TranslateMessage(in message);
            NativeMethods.DispatchMessage(in message);
        }
    }

    public void RequestExit(int exitCode = 0)
    {
        NativeMethods.PostQuitMessage(exitCode);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (WindowHandle != 0 && NativeMethods.IsWindow(WindowHandle) != 0)
        {
            NativeMethods.DestroyWindow(WindowHandle);
        }

        NativeMethods.UnregisterClass(WindowClassName, _instance);
        s_handler = null;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint WindowProcedure(nint window, uint message, nuint wParam, nint lParam)
    {
        try
        {
            if (s_handler?.TryHandleMessage(window, message, wParam, lParam, out var result) == true)
            {
                return result;
            }
        }
        catch
        {
            // Exceptions cannot cross the native callback boundary. The handler's
            // outer lifecycle logs recoverable errors and ProcessExit restores.
        }

        if (message == NativeMethods.WM_DESTROY)
        {
            NativeMethods.PostQuitMessage(0);
            return 0;
        }

        return NativeMethods.DefWindowProc(window, message, wParam, lParam);
    }
}

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Collections.Concurrent;

namespace MonitorSpaces.Windows;

public sealed unsafe class WindowEventHook : IDisposable
{
    private static nint s_targetWindow;
    private static readonly ConcurrentQueue<NativeWindowEvent> s_events = new();
    private readonly List<nint> _hooks = [];

    public WindowEventHook(nint targetWindow, IDesktopLogger? logger = null)
    {
        var log = logger ?? NullDesktopLogger.Instance;
        s_targetWindow = targetWindow;
        var callback = (nint)(delegate* unmanaged[Stdcall]<nint, uint, nint, int, int, uint, uint, void>)&EventCallback;
        const uint flags = NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS;

        AddHook(NativeMethods.EVENT_SYSTEM_FOREGROUND, NativeMethods.EVENT_SYSTEM_FOREGROUND, callback, flags, log);
        AddHook(NativeMethods.EVENT_SYSTEM_MOVESIZEEND, NativeMethods.EVENT_SYSTEM_MOVESIZEEND, callback, flags, log);
        AddHook(NativeMethods.EVENT_OBJECT_CREATE, NativeMethods.EVENT_OBJECT_LOCATIONCHANGE, callback, flags, log);
    }

    public void Dispose()
    {
        foreach (var hook in _hooks)
        {
            NativeMethods.UnhookWinEvent(hook);
        }

        _hooks.Clear();
        s_targetWindow = 0;
        while (s_events.TryDequeue(out _))
        {
        }
    }

    public bool TryDequeue(out NativeWindowEvent windowEvent) => s_events.TryDequeue(out windowEvent);

    private void AddHook(uint minimum, uint maximum, nint callback, uint flags, IDesktopLogger logger)
    {
        var hook = NativeMethods.SetWinEventHook(minimum, maximum, 0, callback, 0, 0, flags);
        if (hook == 0)
        {
            logger.Warning($"SetWinEventHook 0x{minimum:X}-0x{maximum:X} failed ({NativeMethods.LastError}).");
            return;
        }

        _hooks.Add(hook);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void EventCallback(
        nint hook,
        uint eventType,
        nint window,
        int objectId,
        int childId,
        uint eventThread,
        uint eventTime)
    {
        try
        {
            if (s_targetWindow == 0 || window == 0)
            {
                return;
            }

            if (eventType >= NativeMethods.EVENT_OBJECT_CREATE &&
                (objectId != NativeMethods.OBJID_WINDOW || childId != NativeMethods.CHILDID_SELF))
            {
                return;
            }

            s_events.Enqueue(new(eventType, window, eventThread, eventTime));
            NativeMethods.PostMessage(s_targetWindow, DesktopMessages.WindowEvent, 0, 0);
        }
        catch
        {
            // Native callback boundary: the message loop owns actual processing.
        }
    }
}

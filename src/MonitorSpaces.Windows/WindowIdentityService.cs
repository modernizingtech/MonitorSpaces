using MonitorSpaces.Core;

namespace MonitorSpaces.Windows;

public readonly record struct NativeWindowIdentity(uint ProcessId, uint ThreadId, nint Token);

/// <summary>
/// Protects every state-changing call from stale/reused HWND values. The unique
/// property disappears when an HWND is destroyed, so a later window that reuses
/// the numeric handle cannot pass validation even when it belongs to the same
/// process and UI thread.
/// </summary>
public sealed class WindowIdentityService
{
    private const string IdentityPropertyName = "IndependentDesktops.Managed.v1";
    private readonly Dictionary<WindowId, NativeWindowIdentity> _known = [];
    private readonly object _gate = new();
    private long _nextToken = 100;

    public bool TryRegister(WindowId id, out NativeWindowIdentity identity)
    {
        lock (_gate)
        {
            return TryRegisterLocked(id, out identity);
        }
    }

    private bool TryRegisterLocked(WindowId id, out NativeWindowIdentity identity)
    {
        if (_known.TryGetValue(id, out identity) && Matches(id))
        {
            return true;
        }

        _known.Remove(id);
        var threadId = NativeMethods.GetWindowThreadProcessId(id.ToIntPtr(), out var processId);
        if (threadId == 0 || processId == 0 || NativeMethods.IsWindow(id.ToIntPtr()) == 0)
        {
            identity = default;
            return false;
        }

        var token = new nint(Interlocked.Increment(ref _nextToken));
        if (NativeMethods.SetProp(id.ToIntPtr(), IdentityPropertyName, token) == 0 ||
            NativeMethods.GetProp(id.ToIntPtr(), IdentityPropertyName) != token)
        {
            identity = default;
            return false;
        }

        identity = new(processId, threadId, token);
        _known[id] = identity;
        return true;
    }

    public bool Matches(WindowId id)
    {
        lock (_gate)
        {
            return MatchesLocked(id);
        }
    }

    private bool MatchesLocked(WindowId id)
    {
        if (!_known.TryGetValue(id, out var expected) || NativeMethods.IsWindow(id.ToIntPtr()) == 0)
        {
            return false;
        }

        var threadId = NativeMethods.GetWindowThreadProcessId(id.ToIntPtr(), out var processId);
        return processId == expected.ProcessId &&
               threadId == expected.ThreadId &&
               NativeMethods.GetProp(id.ToIntPtr(), IdentityPropertyName) == expected.Token;
    }

    public NativeWindowIdentity? Find(WindowId id)
    {
        lock (_gate)
        {
            return _known.TryGetValue(id, out var identity) ? identity : null;
        }
    }

    public void Forget(WindowId id)
    {
        lock (_gate)
        {
            ForgetLocked(id);
        }
    }

    private void ForgetLocked(WindowId id)
    {
        if (!_known.Remove(id, out var identity))
        {
            return;
        }

        if (NativeMethods.IsWindow(id.ToIntPtr()) != 0 &&
            NativeMethods.GetProp(id.ToIntPtr(), IdentityPropertyName) == identity.Token)
        {
            NativeMethods.RemoveProp(id.ToIntPtr(), IdentityPropertyName);
        }
    }

    public void ClearAll()
    {
        lock (_gate)
        {
            foreach (var id in _known.Keys.ToArray())
            {
                ForgetLocked(id);
            }
        }
    }
}

using MonitorSpaces.Core;

namespace MonitorSpaces.Windows;

public readonly record struct NativeWindowEvent(
    uint EventType,
    nint Window,
    uint EventThread,
    uint EventTime);

[Flags]
public enum NativeMutationEffects
{
    None = 0,
    Visibility = 1,
    Placement = 2,
    Focus = 4,
    IndirectFocus = 8,
}

/// <summary>
/// Correlates WinEvents with the native calls that caused them. WinEvent's time
/// is in the same system-uptime time domain as Environment.TickCount. Scopes are
/// retained only in memory and pruned opportunistically; no timer or worker is
/// needed.
/// </summary>
public sealed class NativeMutationTracker
{
    private const uint DeliveryToleranceMilliseconds = 100;
    private const uint RetentionMilliseconds = 5_000;
    private readonly List<MutationScope> _scopes = [];
    private readonly object _gate = new();

    public T Run<T>(WindowId windowId, NativeMutationEffects effects, Func<T> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        var started = CurrentTick;
        try
        {
            return action();
        }
        finally
        {
            var ended = unchecked(CurrentTick + DeliveryToleranceMilliseconds);
            Record(windowId, effects, started, ended);
        }
    }

    public bool IsSelfGenerated(NativeWindowEvent windowEvent)
    {
        lock (_gate)
        {
            _scopes.RemoveAll(scope =>
                IsAfter(windowEvent.EventTime, unchecked(scope.Ended + RetentionMilliseconds)));

            var id = WindowId.FromIntPtr(windowEvent.Window);
            return _scopes.Any(scope =>
                (scope.WindowId == id ||
                 (windowEvent.EventType == DesktopMessages.EventForeground &&
                  (scope.Effects & NativeMutationEffects.IndirectFocus) != 0)) &&
                Matches(scope.Effects, windowEvent.EventType) &&
                IsWithin(windowEvent.EventTime, scope.Started, scope.Ended));
        }
    }

    public void Record(WindowId windowId, NativeMutationEffects effects, uint started, uint ended)
    {
        if (effects == NativeMutationEffects.None)
        {
            return;
        }

        lock (_gate)
        {
            _scopes.Add(new(windowId, effects, started, ended));
            if (_scopes.Count > 256)
            {
                _scopes.RemoveRange(0, _scopes.Count - 256);
            }
        }
    }

    private static bool Matches(NativeMutationEffects effects, uint eventType) => eventType switch
    {
        DesktopMessages.EventWindowShow or DesktopMessages.EventWindowHide =>
            (effects & NativeMutationEffects.Visibility) != 0,
        DesktopMessages.EventWindowLocationChange or DesktopMessages.EventMoveSizeEnd =>
            (effects & NativeMutationEffects.Placement) != 0,
        DesktopMessages.EventForeground =>
            (effects & (NativeMutationEffects.Focus | NativeMutationEffects.IndirectFocus)) != 0,
        _ => false,
    };

    private static bool IsWithin(uint value, uint start, uint end) =>
        unchecked((int)(value - start)) >= 0 && unchecked((int)(end - value)) >= 0;

    private static bool IsAfter(uint value, uint boundary) => unchecked((int)(value - boundary)) > 0;

    private static uint CurrentTick => unchecked((uint)Environment.TickCount);

    private sealed record MutationScope(
        WindowId WindowId,
        NativeMutationEffects Effects,
        uint Started,
        uint Ended);
}

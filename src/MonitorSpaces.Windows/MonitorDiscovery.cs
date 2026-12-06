using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using MonitorSpaces.Core;

namespace MonitorSpaces.Windows;

public sealed record PhysicalMonitor(
    MonitorId Id,
    string DisplayName,
    nint Handle,
    NativeRect Bounds,
    NativeRect WorkArea,
    bool IsPrimary,
    string DeviceName);

public sealed unsafe class MonitorDiscovery
{
    private static List<PhysicalMonitor>? s_enumerationTarget;
    private static int s_enumerationFailures;
    private readonly IDesktopLogger _logger;
    private IReadOnlyList<PhysicalMonitor> _current = [];

    public MonitorDiscovery(IDesktopLogger? logger = null)
    {
        _logger = logger ?? NullDesktopLogger.Instance;
    }

    public IReadOnlyList<PhysicalMonitor> Current => _current;

    public IReadOnlyList<PhysicalMonitor> Refresh()
    {
        var found = new List<PhysicalMonitor>();
        if (Interlocked.CompareExchange(ref s_enumerationTarget, found, null) is not null)
        {
            throw new InvalidOperationException("Monitor enumeration is already active.");
        }

        try
        {
            s_enumerationFailures = 0;
            var callback = (nint)(delegate* unmanaged[Stdcall]<nint, nint, NativeRect*, nint, int>)&MonitorCallback;
            if (NativeMethods.EnumDisplayMonitors(0, 0, callback, 0) == 0)
            {
                throw new InvalidOperationException($"EnumDisplayMonitors failed ({NativeMethods.LastError}).");
            }

            if (s_enumerationFailures != 0)
            {
                throw new InvalidOperationException(
                    $"Monitor enumeration returned {s_enumerationFailures} incomplete record(s); retaining the prior topology.");
            }
        }
        finally
        {
            s_enumerationTarget = null;
        }

        var unique = EnsureUniqueIds(found, _logger);
        _current = unique
            .OrderByDescending(monitor => monitor.IsPrimary)
            .ThenBy(monitor => monitor.Bounds.Left)
            .ThenBy(monitor => monitor.Bounds.Top)
            .Select((monitor, index) => monitor with
            {
                DisplayName = $"Monitor {index + 1} — {monitor.DisplayName}",
            })
            .ToArray();

        _logger.Info($"Detected {_current.Count} active monitor(s): {string.Join(", ", _current.Select(m => m.Id.Value))}");
        return _current;
    }

    public static IReadOnlyList<PhysicalMonitor> EnsureUniqueIds(
        IReadOnlyList<PhysicalMonitor> monitors,
        IDesktopLogger? logger = null)
    {
        var duplicateIds = monitors
            .GroupBy(monitor => monitor.Id)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToHashSet();
        if (duplicateIds.Count == 0)
        {
            return monitors;
        }

        logger?.Warning(
            "Display devices reported duplicate physical identifiers. " +
            "Adding the display output name to keep monitor state isolated.");
        return monitors.Select(monitor => duplicateIds.Contains(monitor.Id)
                ? monitor with { Id = new MonitorId($"{monitor.Id.Value}|OUTPUT:{monitor.DeviceName}") }
                : monitor)
            .ToArray();
    }

    public PhysicalMonitor? GetForWindow(nint window)
    {
        var handle = NativeMethods.MonitorFromWindow(window, NativeMethods.MONITOR_DEFAULTTONEAREST);
        return GetByHandle(handle);
    }

    public PhysicalMonitor? GetUnderCursor()
    {
        if (NativeMethods.GetCursorPos(out var point) == 0)
        {
            return null;
        }

        return GetByHandle(NativeMethods.MonitorFromPoint(point, NativeMethods.MONITOR_DEFAULTTONEAREST));
    }

    public PhysicalMonitor? GetByHandle(nint handle) =>
        _current.FirstOrDefault(monitor => monitor.Handle == handle);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int MonitorCallback(nint monitor, nint deviceContext, NativeRect* monitorRect, nint data)
    {
        try
        {
            var info = new NativeMonitorInfo { Size = (uint)sizeof(NativeMonitorInfo) };
            if (NativeMethods.GetMonitorInfo(monitor, ref info) == 0)
            {
                Interlocked.Increment(ref s_enumerationFailures);
                return 1;
            }

            string deviceName;
            deviceName = ReadFixedString(info.DeviceName, 32);

            var friendlyName = deviceName;
            var stableId = deviceName;
            var device = new NativeDisplayDevice { Size = (uint)sizeof(NativeDisplayDevice) };
            var name = info.DeviceName;
            if (NativeMethods.EnumDisplayDevices(name, 0, ref device, 0) != 0)
            {
                var candidateName = ReadFixedString(device.DeviceString, 128);
                var candidateId = ReadFixedString(device.DeviceId, 128);
                var candidateKey = ReadFixedString(device.DeviceKey, 128);
                friendlyName = string.IsNullOrWhiteSpace(candidateName) ? deviceName : candidateName;
                stableId = !string.IsNullOrWhiteSpace(candidateId)
                    ? $"{candidateId}|{candidateKey}"
                    : deviceName;
            }

            s_enumerationTarget?.Add(new(
                new MonitorId(stableId),
                friendlyName,
                monitor,
                info.Monitor,
                info.WorkArea,
                (info.Flags & NativeMethods.MONITORINFOF_PRIMARY) != 0,
                deviceName));
        }
        catch
        {
            Interlocked.Increment(ref s_enumerationFailures);
            // Continue enumerating other monitors; callback exceptions must not escape.
        }

        return 1;
    }

    private static string ReadFixedString(char* value, int maximumLength)
    {
        var length = 0;
        while (length < maximumLength && value[length] != '\0')
        {
            length++;
        }

        return new string(value, 0, length);
    }
}

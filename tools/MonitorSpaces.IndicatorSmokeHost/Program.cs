using System.Text.Json;
using MonitorSpaces.Core;
using MonitorSpaces.Windows;

namespace MonitorSpaces.IndicatorSmokeHost;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length != 1)
        {
            Console.Error.WriteLine("Usage: MonitorSpaces.IndicatorSmokeHost <result.json>");
            return 2;
        }

        NativeWindowApi.EnablePerMonitorDpiAwareness();
        var handler = new ValidationHandler(Path.GetFullPath(args[0]));
        using var host = new Win32MessageHost(handler);
        handler.Start(host);
        return host.RunMessageLoop();
    }
}

internal sealed class ValidationHandler(string resultPath) : IWin32MessageHandler
{
    private readonly List<IndicatorObservation> _observations = [];
    private IReadOnlyList<PhysicalMonitor> _monitors = [];
    private Win32MessageHost? _host;
    private WorkspaceIndicatorWindow? _indicator;
    private int _index;

    public void Start(Win32MessageHost host)
    {
        _host = host;
        _monitors = new MonitorDiscovery().Refresh();
        if (_monitors.Count == 0)
        {
            Complete("Windows reported no connected monitors.");
            return;
        }

        _indicator = new(host.WindowHandle);
        ShowNext();
    }

    public bool TryHandleMessage(nint window, uint message, nuint wParam, nint lParam, out nint result)
    {
        result = 0;
        if (message != DesktopMessages.Timer || wParam != DesktopMessages.WorkspaceIndicatorTimerId)
        {
            return false;
        }

        try
        {
            var indicator = _indicator!;
            var visibleUntilTimer = indicator.IsVisible;
            indicator.Hide();
            var hiddenAfterTimer = !indicator.IsVisible;
            var prior = _observations[^1];
            _observations[^1] = prior with
            {
                VisibleUntilTimer = visibleUntilTimer,
                HiddenAfterTimer = hiddenAfterTimer,
            };

            _index++;
            if (_index < _monitors.Count)
            {
                ShowNext();
            }
            else
            {
                Complete(null);
            }
        }
        catch (Exception exception)
        {
            Complete(exception.ToString());
        }

        return true;
    }

    private void ShowNext()
    {
        var monitor = _monitors[_index];
        var foregroundBefore = NativeWindowApi.GetForegroundWindow();
        _indicator!.Show(monitor, $"Indicator smoke {_index + 1}", _index + 1);
        var foregroundAfter = NativeWindowApi.GetForegroundWindow();
        var filter = new WindowFilter().Evaluate(_indicator.WindowHandle, ownerIsManaged: false);
        _observations.Add(new(
            monitor.Id.Value,
            monitor.Handle.ToInt64(),
            _indicator.CurrentMonitorHandle.ToInt64(),
            _indicator.CurrentDpi,
            _indicator.IsVisible,
            foregroundBefore == foregroundAfter,
            !filter.IsEligible,
            filter.Reason,
            false,
            false));
    }

    private void Complete(string? failure)
    {
        _indicator?.Dispose();
        var passed = failure is null && _observations.Count == _monitors.Count && _observations.All(observation =>
            observation.TargetMonitor == observation.ActualMonitor &&
            observation.Dpi >= 96 &&
            observation.VisibleImmediately &&
            observation.ForegroundUnchanged &&
            observation.ExcludedByWindowFilter &&
            observation.VisibleUntilTimer &&
            observation.HiddenAfterTimer);
        var report = new IndicatorValidationReport(
            passed,
            failure,
            _monitors.Count,
            _observations,
            DateTimeOffset.UtcNow);
        Directory.CreateDirectory(Path.GetDirectoryName(resultPath)!);
        File.WriteAllText(resultPath, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        _host!.RequestExit(passed ? 0 : 1);
    }
}

internal sealed record IndicatorObservation(
    string MonitorId,
    long TargetMonitor,
    long ActualMonitor,
    uint Dpi,
    bool VisibleImmediately,
    bool ForegroundUnchanged,
    bool ExcludedByWindowFilter,
    string FilterReason,
    bool VisibleUntilTimer,
    bool HiddenAfterTimer);

internal sealed record IndicatorValidationReport(
    bool Passed,
    string? Failure,
    int MonitorCount,
    IReadOnlyList<IndicatorObservation> Observations,
    DateTimeOffset CompletedUtc);

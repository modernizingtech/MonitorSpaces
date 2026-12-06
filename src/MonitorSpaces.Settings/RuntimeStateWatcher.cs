using System.Diagnostics;
using System.IO;
using MonitorSpaces.Core;

namespace MonitorSpaces.Settings;

internal sealed class RuntimeStateWatcher : IDisposable
{
    private readonly string _path;
    private readonly string? _enginePath;
    private readonly FileSystemWatcher _watcher;

    public RuntimeStateWatcher(string path, string? enginePath)
    {
        _path = Path.GetFullPath(path);
        _enginePath = string.IsNullOrWhiteSpace(enginePath) ? null : Path.GetFullPath(enginePath);
        var directory = Path.GetDirectoryName(_path)!;
        Directory.CreateDirectory(directory);
        _watcher = new(directory, Path.GetFileName(_path))
        {
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
            EnableRaisingEvents = true,
        };
        _watcher.Changed += StateFileChanged;
        _watcher.Created += StateFileChanged;
        _watcher.Deleted += StateFileChanged;
        _watcher.Renamed += StateFileChanged;
    }

    public event EventHandler? StateChanged;

    public MonitorSpacesRuntimeState? LoadCurrent()
    {
        var state = MonitorSpacesRuntimeStateStore.TryLoad(_path);
        return state is not null && IsExpectedEngine(state.EngineProcessId) ? state : null;
    }

    public void Dispose()
    {
        _watcher.EnableRaisingEvents = false;
        _watcher.Changed -= StateFileChanged;
        _watcher.Created -= StateFileChanged;
        _watcher.Deleted -= StateFileChanged;
        _watcher.Renamed -= StateFileChanged;
        _watcher.Dispose();
    }

    private bool IsExpectedEngine(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            if (process.HasExited || !process.ProcessName.Equals("MonitorSpaces", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (_enginePath is null)
            {
                return true;
            }

            var actualPath = process.MainModule?.FileName;
            return actualPath is not null && Path.GetFullPath(actualPath)
                .Equals(_enginePath, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    private void StateFileChanged(object sender, FileSystemEventArgs e) =>
        StateChanged?.Invoke(this, EventArgs.Empty);
}

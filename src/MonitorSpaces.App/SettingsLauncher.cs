using System.Diagnostics;
using MonitorSpaces.Windows;

namespace MonitorSpaces.App;

internal sealed class SettingsLauncher(IDesktopLogger logger, string? controlPipeName = null)
{
    private const string SettingsExecutableName = "MonitorSpaces.Settings.exe";

    public bool TryOpen(bool onboarding = false, string? initialPage = null)
    {
        var executable = FindExecutable();
        if (executable is null)
        {
            logger.Warning("MonitorSpaces Settings is not installed beside the resident engine.");
            return false;
        }

        try
        {
            var startInfo = new ProcessStartInfo(executable)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            startInfo.ArgumentList.Add("--engine-path");
            startInfo.ArgumentList.Add(Environment.ProcessPath ?? string.Empty);
            startInfo.ArgumentList.Add("--settings-path");
            startInfo.ArgumentList.Add(AppPaths.SettingsFile);
            startInfo.ArgumentList.Add("--state-path");
            startInfo.ArgumentList.Add(AppPaths.RuntimeStateFile);
            if (!string.IsNullOrWhiteSpace(controlPipeName))
            {
                startInfo.ArgumentList.Add("--control-pipe");
                startInfo.ArgumentList.Add(controlPipeName);
            }
            if (onboarding)
            {
                startInfo.ArgumentList.Add("--onboarding");
            }

            if (!string.IsNullOrWhiteSpace(initialPage))
            {
                startInfo.ArgumentList.Add("--page");
                startInfo.ArgumentList.Add(initialPage);
            }

            _ = Process.Start(startInfo);
            return true;
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            logger.Error("Could not open MonitorSpaces Settings.", exception);
            return false;
        }
    }

    private static string? FindExecutable()
    {
        var configured = Environment.GetEnvironmentVariable("MONITORSPACES_SETTINGS_EXE");
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
        {
            return Path.GetFullPath(configured);
        }

        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "Settings", SettingsExecutableName),
            Path.Combine(AppContext.BaseDirectory, SettingsExecutableName),
        };
        return candidates.FirstOrDefault(File.Exists);
    }
}

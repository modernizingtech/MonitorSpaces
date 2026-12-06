using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Windows.ApplicationModel;

namespace MonitorSpaces.Settings;

internal readonly record struct StartupRegistrationState(
    bool Enabled,
    bool UserDisabled,
    bool IsPackaged);

internal static partial class StartupRegistration
{
    private const string KeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "MonitorSpaces";
    private const string StartupTaskId = "MonitorSpacesStartup";
    private const int AppModelErrorNoPackage = 15700;

    public static unsafe bool IsPackaged
    {
        get
        {
            uint length = 0;
            return GetCurrentPackageFullName(ref length, null) != AppModelErrorNoPackage;
        }
    }

    public static async Task<StartupRegistrationState> GetStateAsync()
    {
        if (!IsPackaged)
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(KeyPath);
                var enabled = key?.GetValue(ValueName) is string value && !string.IsNullOrWhiteSpace(value);
                return new(enabled, false, false);
            }
            catch
            {
                return new(false, false, false);
            }
        }

        var task = await StartupTask.GetAsync(StartupTaskId);
        return new(
            task.State == StartupTaskState.Enabled,
            task.State == StartupTaskState.DisabledByUser,
            true);
    }

    public static async Task SetEnabledAsync(bool enabled, string? enginePath)
    {
        if (IsPackaged)
        {
            var task = await StartupTask.GetAsync(StartupTaskId);
            if (enabled)
            {
                var state = await task.RequestEnableAsync();
                if (state == StartupTaskState.DisabledByUser)
                {
                    throw new InvalidOperationException(
                        "Windows has disabled MonitorSpaces in Startup apps. Re-enable it in Windows Settings, then try again.");
                }

                if (state != StartupTaskState.Enabled)
                {
                    throw new InvalidOperationException($"Windows could not enable startup ({state}).");
                }
            }
            else
            {
                task.Disable();
            }

            return;
        }

        if (enabled && (string.IsNullOrWhiteSpace(enginePath) || !File.Exists(enginePath)))
        {
            throw new InvalidOperationException("The resident MonitorSpaces executable could not be located.");
        }

        using var key = Registry.CurrentUser.CreateSubKey(KeyPath, writable: true) ??
                        throw new InvalidOperationException("The Windows startup registry key could not be opened.");
        if (enabled)
        {
            key.SetValue(ValueName, $"\"{Path.GetFullPath(enginePath!)}\" --background", RegistryValueKind.String);
        }
        else
        {
            key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }

    [LibraryImport("kernel32.dll", EntryPoint = "GetCurrentPackageFullName")]
    private static unsafe partial int GetCurrentPackageFullName(ref uint packageFullNameLength, char* packageFullName);
}

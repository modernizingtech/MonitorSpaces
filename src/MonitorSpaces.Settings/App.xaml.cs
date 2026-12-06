using System.Runtime.InteropServices;
using System.Diagnostics;
using System.IO;
using System.Windows;
using MonitorSpaces.Core;

namespace MonitorSpaces.Settings;

public partial class App : Application
{
    private Mutex? _instanceMutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var options = SettingsLaunchOptions.Parse(e.Args);
        _instanceMutex = new(false, "Local\\MonitorSpaces.Settings.SingleInstance.v1");
        try
        {
            if (!_instanceMutex.WaitOne(TimeSpan.Zero))
            {
                var existing = FindWindow(null, "MonitorSpaces");
                if (existing != 0)
                {
                    SettingsPageMessaging.TryNavigate(existing, options.InitialPage ?? "Overview");
                    _ = ShowWindow(existing, 9);
                    _ = SetForegroundWindow(existing);
                }

                Shutdown();
                return;
            }
        }
        catch (AbandonedMutexException)
        {
            // The previous settings process ended unexpectedly; this instance owns the mutex.
        }

        var window = new MainWindow(options);
        MainWindow = window;
        if (options.SmokeTest)
        {
            window.InitializationCompleted += (_, _) => window.Close();
        }

        window.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            _instanceMutex?.ReleaseMutex();
        }
        catch (ApplicationException)
        {
        }

        _instanceMutex?.Dispose();
        base.OnExit(e);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint FindWindow(string? className, string? windowName);

    [DllImport("user32.dll")]
    private static extern int ShowWindow(nint window, int command);

    [DllImport("user32.dll")]
    private static extern int SetForegroundWindow(nint window);
}

internal static class SettingsPageMessaging
{
    public static readonly uint Message = RegisterWindowMessage("MonitorSpaces.OpenPage.v1");

    public static void TryNavigate(nint window, string page)
    {
        var pageCode = page switch
        {
            "General" => 2,
            "Workspaces" => 3,
            "Shortcuts" => 4,
            "License" => 5,
            "About" => 6,
            _ => 1,
        };
        _ = PostMessage(window, Message, (nuint)(uint)pageCode, 0);
    }

    public static string GetPage(nuint pageCode) => pageCode switch
    {
        2 => "General",
        3 => "Workspaces",
        4 => "Shortcuts",
        5 => "License",
        6 => "About",
        _ => "Overview",
    };

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string message);

    [DllImport("user32.dll")]
    private static extern int PostMessage(nint window, uint message, nuint wParam, nint lParam);
}

internal sealed record SettingsLaunchOptions(
    string? EnginePath,
    string SettingsPath,
    string RuntimeStatePath,
    string ControlPipeName,
    bool ShowOnboarding,
    bool SmokeTest,
    string? InitialPage)
{
    public static SettingsLaunchOptions Parse(string[] args)
    {
        string? enginePath = null;
        string? settingsPath = null;
        string? runtimeStatePath = null;
        string? controlPipeName = null;
        var onboarding = false;
        var smokeTest = false;
        string? initialPage = null;
        for (var index = 0; index < args.Length; index++)
        {
            if (args[index].Equals("--onboarding", StringComparison.OrdinalIgnoreCase))
            {
                onboarding = true;
            }
            else if (args[index].Equals("--smoke-test", StringComparison.OrdinalIgnoreCase))
            {
                smokeTest = true;
            }
            else if (args[index].Equals("--engine-path", StringComparison.OrdinalIgnoreCase) && index + 1 < args.Length)
            {
                enginePath = args[++index];
            }
            else if (args[index].Equals("--settings-path", StringComparison.OrdinalIgnoreCase) && index + 1 < args.Length)
            {
                settingsPath = args[++index];
            }
            else if (args[index].Equals("--state-path", StringComparison.OrdinalIgnoreCase) && index + 1 < args.Length)
            {
                runtimeStatePath = args[++index];
            }
            else if (args[index].Equals("--control-pipe", StringComparison.OrdinalIgnoreCase) && index + 1 < args.Length)
            {
                controlPipeName = args[++index];
            }
            else if (args[index].Equals("--page", StringComparison.OrdinalIgnoreCase) && index + 1 < args.Length)
            {
                var candidate = args[++index];
                if (candidate is "Overview" or "General" or "Workspaces" or "Shortcuts" or "License" or "About")
                {
                    initialPage = candidate;
                }
            }
        }

        settingsPath ??= Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "IndependentDesktops",
            "settings.json");
        runtimeStatePath ??= Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "IndependentDesktops",
            "runtime-state.json");
        controlPipeName ??= MonitorSpacesControlProtocol.GetPipeName(
            Process.GetCurrentProcess().SessionId);
        return new(
            enginePath,
            Path.GetFullPath(settingsPath),
            Path.GetFullPath(runtimeStatePath),
            controlPipeName,
            onboarding,
            smokeTest,
            initialPage);
    }
}

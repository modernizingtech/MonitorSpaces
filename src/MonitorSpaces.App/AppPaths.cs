namespace MonitorSpaces.App;

internal static class AppPaths
{
    private const string OverrideVariable = "INDEPENDENT_DESKTOPS_DATA_DIR";

    public static string DataDirectory
    {
        get
        {
            var configured = Environment.GetEnvironmentVariable(OverrideVariable);
            return !string.IsNullOrWhiteSpace(configured)
                ? Path.GetFullPath(configured)
                : Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "IndependentDesktops");
        }
    }

    public static string RecoveryFile => Path.Combine(DataDirectory, "recovery.json");
    public static string LogFile => Path.Combine(DataDirectory, "IndependentDesktops.log");
    public static string SettingsFile => Path.Combine(DataDirectory, "settings.json");
    public static string RuntimeStateFile => Path.Combine(DataDirectory, "runtime-state.json");
}


using MonitorSpaces.Windows;
using MonitorSpaces.Core;

namespace MonitorSpaces.App;

internal static class Program
{
    private const string MutexName = "Local\\IndependentDesktops.SingleInstance.v1";
    private static DesktopApplication? s_application;

    [STAThread]
    private static int Main(string[] args)
    {
        NativeWindowApi.EnablePerMonitorDpiAwareness();
        var debug = args.Any(argument => argument.Equals("--debug", StringComparison.OrdinalIgnoreCase));

        if (args.Any(argument => argument.Equals("--exit", StringComparison.OrdinalIgnoreCase)))
        {
            return NativeWindowApi.TrySignalExistingInstance(DesktopMessages.ExitRequested, 1_500) ? 0 : 4;
        }

        var restoreRequested = args.Any(argument => argument.Equals("--restore", StringComparison.OrdinalIgnoreCase));
        var smokeTest = args.Any(argument => argument.Equals("--smoke-test", StringComparison.OrdinalIgnoreCase));
        if (restoreRequested && NativeWindowApi.TrySignalExistingInstance(
                DesktopMessages.RestoreRequested,
                1_500))
        {
            return 0;
        }

        using var instanceMutex = new Mutex(initiallyOwned: false, MutexName);
        var ownsMutex = false;
        try
        {
            try
            {
                ownsMutex = instanceMutex.WaitOne(TimeSpan.Zero);
            }
            catch (AbandonedMutexException)
            {
                ownsMutex = true;
            }

            if (!ownsMutex)
            {
                return NativeWindowApi.TrySignalExistingInstance(DesktopMessages.OpenSettingsRequested, 1_500) ? 0 : 2;
            }

            using var logger = new FileLogger(AppPaths.LogFile, debug);
            var entitlement = StoreEntitlement.TryGetCurrentAsync(logger).GetAwaiter().GetResult();
            if (entitlement is { HasFullFeatureAccess: false })
            {
                // Licensing must never bypass recovery. An expired trial may
                // prevent a new managed session, but it cannot leave windows
                // hidden by an earlier abnormal exit.
                var expiredJournal = new RecoveryJournal(AppPaths.RecoveryFile);
                var failedRecovery = RecoveryRestorer.Restore(
                    expiredJournal.TryLoad(),
                    new WindowVisibilityService(),
                    logger);
                expiredJournal.BeginSession(failedRecovery);
                expiredJournal.FinishCleanlyIfEmpty();
                logger.Warning("The Microsoft Store trial has ended; opening the License page without starting the workspace engine.");
                _ = new SettingsLauncher(logger).TryOpen(initialPage: "License");
                logger.Flush();
                return 5;
            }

            var journal = new RecoveryJournal(AppPaths.RecoveryFile);
            var settingsResult = MonitorSpacesSettingsStore.Load(AppPaths.SettingsFile);
            if (settingsResult.Warning is { } settingsWarning)
            {
                logger.Warning(settingsWarning);
            }

            if (restoreRequested)
            {
                var failed = RecoveryRestorer.Restore(journal.TryLoad(), new WindowVisibilityService(), logger);
                journal.BeginSession(failed);
                journal.FinishCleanlyIfEmpty();
                return failed.Count == 0 ? 0 : 3;
            }

            AppDomain.CurrentDomain.UnhandledException += (_, _) => s_application?.EmergencyRestore();
            AppDomain.CurrentDomain.ProcessExit += (_, _) => s_application?.EmergencyRestore();

            using var application = new DesktopApplication(
                logger,
                journal,
                settingsResult.Settings,
                launchProductUi: !smokeTest);
            s_application = application;
            logger.Flush();
            if (smokeTest)
            {
                application.Dispose();
                s_application = null;
                return 0;
            }

            var exitCode = application.Run();
            s_application = null;
            return exitCode;
        }
        catch (Exception exception)
        {
            try
            {
                Directory.CreateDirectory(AppPaths.DataDirectory);
                File.AppendAllText(AppPaths.LogFile,
                    $"{DateTimeOffset.Now:O} [FTL] Startup failed: {exception}{Environment.NewLine}");
            }
            catch
            {
                // The message below remains available when the log path is not writable.
            }

            DesktopDiagnostics.Show(0,
                $"MonitorSpaces could not start safely.\n\n{exception.Message}\n\n" +
                "The app stopped before managing new windows. Existing recovery evidence was not intentionally discarded.");
            return 1;
        }
        finally
        {
            s_application = null;
            if (ownsMutex)
            {
                instanceMutex.ReleaseMutex();
            }
        }
    }
}

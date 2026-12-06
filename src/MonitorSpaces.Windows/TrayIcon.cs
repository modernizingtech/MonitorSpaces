using System.Runtime.InteropServices;
using MonitorSpaces.Core;

namespace MonitorSpaces.Windows;

public sealed unsafe class TrayIcon : IDisposable
{
    private const uint IconId = 1;
    private const uint OverviewCommand = 8;
    private const uint SettingsCommand = 9;
    private const uint RestoreCommand = 10;
    private const uint DiagnosticsCommand = 11;
    private const uint ExitCommand = 12;
    private readonly nint _window;
    private readonly Func<IReadOnlyList<MonitorSnapshot>> _getMonitors;
    private readonly Action<MonitorId, int> _switchWorkspace;
    private readonly Action _restore;
    private readonly Action _diagnostics;
    private readonly Action _openOverview;
    private readonly Action _openSettings;
    private readonly Action _exit;
    private readonly Func<MonitorId, int, string> _getWorkspaceName;
    private readonly Func<MonitorId, string> _getMonitorLabel;
    private readonly IDesktopLogger _logger;
    private NativeNotifyIconData _data;
    private bool _added;

    public TrayIcon(
        nint window,
        Func<IReadOnlyList<MonitorSnapshot>> getMonitors,
        Action<MonitorId, int> switchWorkspace,
        Action restore,
        Action diagnostics,
        Action openOverview,
        Action openSettings,
        Action exit,
        Func<MonitorId, int, string>? getWorkspaceName = null,
        Func<MonitorId, string>? getMonitorLabel = null,
        IDesktopLogger? logger = null)
    {
        _window = window;
        _getMonitors = getMonitors;
        _switchWorkspace = switchWorkspace;
        _restore = restore;
        _diagnostics = diagnostics;
        _openOverview = openOverview;
        _openSettings = openSettings;
        _exit = exit;
        _getWorkspaceName = getWorkspaceName ?? ((_, workspace) => $"Workspace {workspace}");
        _getMonitorLabel = getMonitorLabel ?? (monitorId =>
            _getMonitors().FirstOrDefault(candidate => candidate.Id == monitorId)?.DisplayName ?? monitorId.Value);
        _logger = logger ?? NullDesktopLogger.Instance;
        TaskbarCreatedMessage = NativeMethods.RegisterWindowMessage("TaskbarCreated");

        _data = new NativeNotifyIconData
        {
            Size = (uint)sizeof(NativeNotifyIconData),
            Window = window,
            Id = IconId,
            Flags = NativeMethods.NIF_MESSAGE | NativeMethods.NIF_ICON | NativeMethods.NIF_TIP | NativeMethods.NIF_SHOWTIP,
            CallbackMessage = DesktopMessages.TrayCallback,
            Icon = LoadProductIcon(),
        };
        fixed (char* tip = _data.Tip)
        {
            SetFixedString(tip, 128, "MonitorSpaces");
        }
        Add();
    }

    public uint TaskbarCreatedMessage { get; }

    public void Add()
    {
        _added = NativeMethods.ShellNotifyIcon(NativeMethods.NIM_ADD, ref _data) != 0;
        if (!_added)
        {
            _logger.Warning($"Could not add notification icon ({NativeMethods.LastError}).");
            return;
        }

        _data.VersionOrTimeout = NativeMethods.NOTIFYICON_VERSION_4;
        NativeMethods.ShellNotifyIcon(NativeMethods.NIM_SETVERSION, ref _data);
    }

    public void RestoreAfterTaskbarRestart()
    {
        // Explorer discarded the old icon even though our local flag still says
        // it was added. Reset before issuing NIM_ADD for the new taskbar process.
        _added = false;
        Add();
    }

    public bool HandleCallback(nint lParam)
    {
        var notification = unchecked((uint)lParam.ToInt64()) & 0xFFFF;
        if (notification == NativeMethods.NIN_SELECT)
        {
            _openOverview();
            return true;
        }

        if (notification is NativeMethods.WM_RBUTTONUP or NativeMethods.WM_CONTEXTMENU)
        {
            ShowMenu();
            return true;
        }

        return false;
    }

    public void Dispose()
    {
        if (_added)
        {
            NativeMethods.ShellNotifyIcon(NativeMethods.NIM_DELETE, ref _data);
            _added = false;
        }
    }

    private void ShowMenu()
    {
        var root = NativeMethods.CreatePopupMenu();
        if (root == 0)
        {
            return;
        }

        try
        {
            var commands = new Dictionary<uint, (MonitorId MonitorId, int Workspace)>();
            uint nextCommand = 1000;
            NativeMethods.AppendMenu(root, NativeMethods.MF_STRING | NativeMethods.MF_GRAYED, 0, "MonitorSpaces");
            NativeMethods.AppendMenu(root, NativeMethods.MF_SEPARATOR, 0, null);

            foreach (var monitor in _getMonitors())
            {
                var submenu = NativeMethods.CreatePopupMenu();
                if (submenu == 0)
                {
                    continue;
                }

                for (var workspace = 1; workspace <= monitor.WorkspaceCount; workspace++)
                {
                    var command = nextCommand++;
                    commands.Add(command, (monitor.Id, workspace));
                    var flags = NativeMethods.MF_STRING;
                    if (workspace == monitor.ActiveWorkspace)
                    {
                        flags |= NativeMethods.MF_CHECKED;
                    }

                    NativeMethods.AppendMenu(submenu, flags, command, _getWorkspaceName(monitor.Id, workspace));
                }

                NativeMethods.AppendMenu(root, NativeMethods.MF_POPUP, unchecked((nuint)submenu), _getMonitorLabel(monitor.Id));
            }

            NativeMethods.AppendMenu(root, NativeMethods.MF_SEPARATOR, 0, null);
            NativeMethods.AppendMenu(root, NativeMethods.MF_STRING, OverviewCommand, "Open Overview");
            NativeMethods.AppendMenu(root, NativeMethods.MF_STRING, SettingsCommand, "Settings");
            NativeMethods.AppendMenu(root, NativeMethods.MF_STRING, RestoreCommand, "Restore Windows Hidden By This App");
            NativeMethods.AppendMenu(root, NativeMethods.MF_STRING, DiagnosticsCommand, "Diagnostics");
            NativeMethods.AppendMenu(root, NativeMethods.MF_SEPARATOR, 0, null);
            NativeMethods.AppendMenu(root, NativeMethods.MF_STRING, ExitCommand, "Exit");

            if (NativeMethods.GetCursorPos(out var cursor) == 0)
            {
                return;
            }

            _ = NativeMethods.SetForegroundWindow(_window);
            var selected = NativeMethods.TrackPopupMenuEx(
                root,
                NativeMethods.TPM_RIGHTBUTTON | NativeMethods.TPM_RETURNCMD,
                cursor.X,
                cursor.Y,
                _window,
                0);
            NativeMethods.PostMessage(_window, NativeMethods.WM_NULL, 0, 0);

            if (selected == OverviewCommand)
            {
                _openOverview();
            }
            else if (selected == SettingsCommand)
            {
                _openSettings();
            }
            else if (commands.TryGetValue(selected, out var workspaceCommand))
            {
                _switchWorkspace(workspaceCommand.MonitorId, workspaceCommand.Workspace);
            }
            else if (selected == RestoreCommand)
            {
                _restore();
            }
            else if (selected == DiagnosticsCommand)
            {
                _diagnostics();
            }
            else if (selected == ExitCommand)
            {
                _exit();
            }
        }
        finally
        {
            _ = NativeMethods.DestroyMenu(root);
        }
    }

    private static void SetFixedString(char* destination, int capacity, string value)
    {
        var length = Math.Min(value.Length, capacity - 1);
        for (var index = 0; index < length; index++)
        {
            destination[index] = value[index];
        }

        destination[length] = '\0';
    }

    private static nint LoadProductIcon()
    {
        var icon = NativeMethods.LoadIcon(NativeMethods.GetModuleHandle(null), NativeMethods.IDI_APPLICATION);
        return icon != 0 ? icon : NativeMethods.LoadIcon(0, NativeMethods.IDI_APPLICATION);
    }
}

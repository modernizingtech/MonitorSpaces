using MonitorSpaces.Core;

namespace MonitorSpaces.Windows;

public enum HotkeyAction
{
    PreviousWorkspace,
    NextWorkspace,
    Workspace1,
    Workspace2,
    Workspace3,
    Workspace4,
    MoveWindowPrevious,
    MoveWindowNext,
}

public sealed record HotkeyDefinition(int Id, HotkeyAction Action, uint Modifiers, uint VirtualKey, string DisplayText);

public sealed class GlobalHotkeys : IDisposable
{
    private static readonly IReadOnlyList<(int Id, HotkeyAction Action, string DefaultGesture)> Templates =
    [
        (100, HotkeyAction.PreviousWorkspace, "Ctrl+Alt+Left"),
        (101, HotkeyAction.NextWorkspace, "Ctrl+Alt+Right"),
        (102, HotkeyAction.Workspace1, "Ctrl+Alt+1"),
        (103, HotkeyAction.Workspace2, "Ctrl+Alt+2"),
        (104, HotkeyAction.Workspace3, "Ctrl+Alt+3"),
        (105, HotkeyAction.Workspace4, "Ctrl+Alt+4"),
        (106, HotkeyAction.MoveWindowPrevious, "Ctrl+Alt+Shift+Left"),
        (107, HotkeyAction.MoveWindowNext, "Ctrl+Alt+Shift+Right"),
    ];

    private readonly nint _window;
    private readonly HashSet<int> _registered = [];
    private readonly IReadOnlyList<HotkeyDefinition> _definitions;

    public GlobalHotkeys(nint window, IDesktopLogger? logger = null) : this(window, null, logger)
    {
    }

    public GlobalHotkeys(nint window, MonitorSpacesSettings? settings, IDesktopLogger? logger = null)
    {
        _window = window;
        var log = logger ?? NullDesktopLogger.Instance;
        _definitions = BuildDefinitions(settings, log);
        foreach (var definition in _definitions)
        {
            if (NativeMethods.RegisterHotKey(window, definition.Id, definition.Modifiers, definition.VirtualKey) != 0)
            {
                _registered.Add(definition.Id);
            }
            else
            {
                log.Warning($"Hotkey conflict: {definition.DisplayText} was not registered (error {NativeMethods.LastError}).");
            }
        }
    }

    public IReadOnlyList<string> Conflicts => _definitions
        .Where(definition => !_registered.Contains(definition.Id))
        .Select(definition => definition.DisplayText)
        .ToArray();

    public bool TryResolve(nuint id, out HotkeyAction action)
    {
        var numericId = unchecked((int)id);
        var definition = _registered.Contains(numericId)
            ? _definitions.FirstOrDefault(candidate => candidate.Id == numericId)
            : null;
        action = definition?.Action ?? default;
        return definition is not null;
    }

    public void Dispose()
    {
        foreach (var id in _registered)
        {
            NativeMethods.UnregisterHotKey(_window, id);
        }

        _registered.Clear();
    }

    private static IReadOnlyList<HotkeyDefinition> BuildDefinitions(
        MonitorSpacesSettings? settings,
        IDesktopLogger logger)
    {
        var definitions = new List<HotkeyDefinition>(Templates.Count);
        foreach (var template in Templates)
        {
            var configured = settings?.GetShortcut(template.Action.ToString()) ?? template.DefaultGesture;
            if (!HotkeyGestureParser.TryParse(configured, out var parsed))
            {
                logger.Warning($"Invalid hotkey '{configured}' for {template.Action}; using {template.DefaultGesture}.");
                _ = HotkeyGestureParser.TryParse(template.DefaultGesture, out parsed);
            }

            definitions.Add(new(
                template.Id,
                template.Action,
                parsed.Modifiers,
                parsed.VirtualKey,
                parsed.DisplayText));
        }

        return definitions;
    }
}

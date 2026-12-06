namespace MonitorSpaces.Windows;

public readonly record struct ParsedHotkey(uint Modifiers, uint VirtualKey, string DisplayText);

public static class HotkeyGestureParser
{
    private static readonly IReadOnlyDictionary<string, uint> NamedKeys =
        new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase)
        {
            ["Left"] = 0x25,
            ["Up"] = 0x26,
            ["Right"] = 0x27,
            ["Down"] = 0x28,
            ["Home"] = 0x24,
            ["End"] = 0x23,
            ["PageUp"] = 0x21,
            ["PageDown"] = 0x22,
            ["Space"] = 0x20,
            ["Tab"] = 0x09,
        };

    public static bool TryParse(string? gesture, out ParsedHotkey parsed)
    {
        parsed = default;
        if (string.IsNullOrWhiteSpace(gesture))
        {
            return false;
        }

        uint modifiers = NativeMethods.MOD_NOREPEAT;
        uint virtualKey = 0;
        var keyText = string.Empty;
        var modifierNames = new List<string>(4);
        foreach (var rawPart in gesture.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            switch (rawPart.ToUpperInvariant())
            {
                case "CTRL":
                case "CONTROL":
                    if ((modifiers & NativeMethods.MOD_CONTROL) != 0) { return false; }
                    modifiers |= NativeMethods.MOD_CONTROL;
                    modifierNames.Add("Ctrl");
                    continue;
                case "ALT":
                    if ((modifiers & NativeMethods.MOD_ALT) != 0) { return false; }
                    modifiers |= NativeMethods.MOD_ALT;
                    modifierNames.Add("Alt");
                    continue;
                case "SHIFT":
                    if ((modifiers & NativeMethods.MOD_SHIFT) != 0) { return false; }
                    modifiers |= NativeMethods.MOD_SHIFT;
                    modifierNames.Add("Shift");
                    continue;
                case "WIN":
                case "WINDOWS":
                    if ((modifiers & 0x0008) != 0) { return false; }
                    modifiers |= 0x0008;
                    modifierNames.Add("Win");
                    continue;
            }

            if (virtualKey != 0 || !TryParseKey(rawPart, out virtualKey, out keyText))
            {
                return false;
            }
        }

        if (virtualKey == 0 || modifierNames.Count == 0)
        {
            return false;
        }

        modifierNames.Add(keyText);
        parsed = new(modifiers, virtualKey, string.Join('+', modifierNames));
        return true;
    }

    private static bool TryParseKey(string value, out uint virtualKey, out string displayText)
    {
        virtualKey = 0;
        displayText = string.Empty;
        if (NamedKeys.TryGetValue(value.Replace(" ", string.Empty, StringComparison.Ordinal), out var namedVirtualKey))
        {
            virtualKey = namedVirtualKey;
            displayText = NamedKeys.First(pair => pair.Value == namedVirtualKey).Key;
            return true;
        }

        if (value.Length == 1 && char.IsLetterOrDigit(value[0]))
        {
            var character = char.ToUpperInvariant(value[0]);
            virtualKey = character;
            displayText = character.ToString();
            return true;
        }

        if (value.Length is 2 or 3 && value[0] is 'F' or 'f' &&
            int.TryParse(value.AsSpan(1), out var functionKey) && functionKey is >= 1 and <= 24)
        {
            virtualKey = unchecked((uint)(0x70 + functionKey - 1));
            displayText = $"F{functionKey}";
            return true;
        }

        return false;
    }
}

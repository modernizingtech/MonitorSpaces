using MonitorSpaces.Windows;
using Xunit;

namespace MonitorSpaces.Core.Tests;

public sealed class HotkeyGestureParserTests
{
    [Theory]
    [InlineData("control + alt + right", "Ctrl+Alt+Right", 0x27u)]
    [InlineData("Win+Shift+F12", "Win+Shift+F12", 0x7Bu)]
    [InlineData("Ctrl+Page Down", "Ctrl+PageDown", 0x22u)]
    [InlineData("Alt+7", "Alt+7", 0x37u)]
    public void ParsesAndNormalizesSupportedGestures(string text, string display, uint virtualKey)
    {
        Assert.True(HotkeyGestureParser.TryParse(text, out var parsed));
        Assert.Equal(display, parsed.DisplayText);
        Assert.Equal(virtualKey, parsed.VirtualKey);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Right")]
    [InlineData("Ctrl+Alt")]
    [InlineData("Ctrl+Ctrl+Right")]
    [InlineData("Ctrl+Alt+Right+Left")]
    [InlineData("Ctrl+F25")]
    public void RejectsAmbiguousOrUnsupportedGestures(string text)
    {
        Assert.False(HotkeyGestureParser.TryParse(text, out _));
    }
}

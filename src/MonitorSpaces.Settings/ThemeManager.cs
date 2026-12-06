using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace MonitorSpaces.Settings;

internal static class ThemeManager
{
    public static bool Apply(Window window, string preference)
    {
        var dark = preference.Equals("Dark", StringComparison.OrdinalIgnoreCase) ||
                   (preference.Equals("System", StringComparison.OrdinalIgnoreCase) && IsSystemDark());
        var resources = Application.Current.Resources;
        SetBrush(resources, "WindowBackgroundBrush", dark ? "#202020" : "#F3F3F3");
        SetBrush(resources, "NavigationBackgroundBrush", dark ? "#181818" : "#EBEBEB");
        SetBrush(resources, "CardBackgroundBrush", dark ? "#2B2B2B" : "#FFFFFF");
        SetBrush(resources, "CardBorderBrush", dark ? "#22FFFFFF" : "#12000000");
        SetBrush(resources, "PrimaryTextBrush", dark ? "#F5F5F5" : "#1A1A1A");
        SetBrush(resources, "SecondaryTextBrush", dark ? "#B5B5B5" : "#666666");
        SetBrush(resources, "ControlBackgroundBrush", dark ? "#333333" : "#F9F9F9");
        SetBrush(resources, "ControlBorderBrush", dark ? "#38FFFFFF" : "#36000000");
        SetBrush(resources, "SelectedBackgroundBrush", dark ? "#305B5CE2" : "#155B5CE2");
        SetBrush(resources, "PopupBackgroundBrush", dark ? "#2B2B2B" : "#FFFFFF");
        SetBrush(resources, "HoverBackgroundBrush", dark ? "#3A354D" : "#F0EEFA");
        SetBrush(resources, "PressedBackgroundBrush", dark ? "#49405F" : "#E4E0F7");
        SetBrush(resources, "DisabledBackgroundBrush", dark ? "#272727" : "#ECECEC");
        SetBrush(resources, "DisabledTextBrush", dark ? "#727272" : "#8A8A8A");
        SetBrush(resources, "FocusBorderBrush", dark ? "#A68DFF" : "#7657EE");
        SetBrush(resources, "ScrollTrackBrush", "#00000000");
        SetBrush(resources, "ScrollThumbBrush", dark ? "#777777" : "#8A8A8A");
        SetBrush(resources, "SuccessBrush", dark ? "#6CCB6C" : "#107C10");
        SetBrush(resources, "WarningBrush", dark ? "#F2C661" : "#9D5D00");

        var handle = new WindowInteropHelper(window).Handle;
        if (handle != 0)
        {
            var darkValue = dark ? 1 : 0;
            _ = DwmSetWindowAttribute(handle, 20, ref darkValue, sizeof(int));
            var backdrop = 2;
            _ = DwmSetWindowAttribute(handle, 38, ref backdrop, sizeof(int));
            var corners = 2;
            _ = DwmSetWindowAttribute(handle, 33, ref corners, sizeof(int));
        }

        return dark;
    }

    private static bool IsSystemDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
        }
        catch
        {
            return false;
        }
    }

    private static void SetBrush(ResourceDictionary resources, string key, string color) =>
        resources[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}

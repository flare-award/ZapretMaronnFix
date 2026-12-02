using Microsoft.Win32;
using System.Windows;
using System.Windows.Media;
using ZapretControl.Native.Models;

namespace ZapretControl.Native.Services;

public static class ThemeService
{
    private static readonly Dictionary<string, string> Accents = new(StringComparer.OrdinalIgnoreCase)
    {
        ["blue"] = "#72A7FF", ["violet"] = "#B99CFF", ["green"] = "#69D49A",
        ["orange"] = "#F2A65A", ["red"] = "#FF7B86", ["yellow"] = "#E5C95B",
    };

    public static void Apply(AppSettings settings, Window window)
    {
        var light = settings.Theme == "light" || settings.Theme == "system" && IsSystemLight();
        Set("WindowBrush", light ? "#F4F6F9" : "#0F1115");
        Set("SidebarBrush", light ? "#FFFFFF" : "#14171C");
        Set("SurfaceBrush", light ? "#FFFFFF" : "#191D23");
        Set("SurfaceRaisedBrush", light ? "#E9EDF3" : "#222730");
        Set("InputBrush", light ? "#F7F9FC" : "#15191F");
        Set("EditorBrush", light ? "#F2F5F9" : "#101318");
        Set("OutlineBrush", light ? "#D8DEE8" : "#303640");
        Set("TextBrush", light ? "#171A20" : "#F4F6F8");
        Set("MutedBrush", light ? "#626B78" : "#A8B0BC");
        Set("AccentBrush", Accents.GetValueOrDefault(settings.Accent, Accents["blue"]));
        Set("AccentTextBrush", "#0B1018");
        Set("DangerBrush", light ? "#C43D49" : "#FF7B86");
        Set("WarningSurfaceBrush", light ? "#FFF6DF" : "#292317");
        Set("WarningTextBrush", light ? "#765616" : "#E7CC8C");
        window.FontSize = settings.Density switch { "compact" => 12.5, "comfortable" => 15, _ => 14 };
    }

    public static string AccentColor(string accent) => Accents.GetValueOrDefault(accent, Accents["blue"]);

    private static bool IsSystemLight()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return Convert.ToInt32(key?.GetValue("AppsUseLightTheme", 0)) == 1;
        }
        catch { return false; }
    }

    private static void Set(string key, string color)
    {
        System.Windows.Application.Current.Resources[key] = new System.Windows.Media.SolidColorBrush(
            (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(color));
    }
}

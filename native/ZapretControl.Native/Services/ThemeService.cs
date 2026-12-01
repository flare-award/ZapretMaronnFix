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
        Set("WindowBrush", light ? "#F5F6F8" : "#101114");
        Set("SurfaceBrush", light ? "#FFFFFF" : "#181A1F");
        Set("SurfaceRaisedBrush", light ? "#E8EBF0" : "#20232A");
        Set("TextBrush", light ? "#17191D" : "#F2F3F5");
        Set("MutedBrush", light ? "#606671" : "#A8ADB7");
        Set("AccentBrush", Accents.GetValueOrDefault(settings.Accent, Accents["blue"]));
        Set("DangerBrush", light ? "#C53B48" : "#FF7B86");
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

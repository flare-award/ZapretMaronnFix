using Microsoft.Win32;
using System.Windows;
using System.Windows.Media;
using ZapretControl.Native.Models;

namespace ZapretControl.Native.Services;

public static class ThemeService
{
    private static readonly Dictionary<string, string> Accents = new(StringComparer.OrdinalIgnoreCase)
    {
        ["blue"] = "#A8C7FA", ["violet"] = "#C9B6FF", ["green"] = "#80D7AA",
        ["orange"] = "#FFBD80", ["red"] = "#FFB4AB", ["yellow"] = "#E8C349",
    };

    public static void Apply(AppSettings settings, Window window)
    {
        var light = settings.Theme == "light" || settings.Theme == "system" && IsSystemLight();
        Set("WindowBrush", light ? "#F5F6FA" : "#0E1015");
        Set("SidebarBrush", light ? "#EEF0F6" : "#13161D");
        Set("SurfaceBrush", light ? "#FFFFFF" : "#171B24");
        Set("SurfaceRaisedBrush", light ? "#E6E9F1" : "#1E232F");
        Set("InputBrush", light ? "#FFFFFF" : "#0B0D11");
        Set("EditorBrush", light ? "#FFFFFF" : "#0B0D11");
        Set("OutlineBrush", light ? "#E1E4EB" : "#292E38");
        Set("OutlineStrongBrush", light ? "#CBD1DC" : "#3A414E");
        Set("TextBrush", light ? "#1B1D23" : "#ECEDF2");
        Set("MutedBrush", light ? "#596174" : "#9AA2B4");
        Set("AccentBrush", Accent(settings.Accent, light));
        Set("AccentContainerBrush", AccentContainer(settings.Accent, light));
        Set("AccentContainerTextBrush", light ? "#12345F" : "#D5E3FF");
        Set("AccentTextBrush", light ? "#FFFFFF" : AccentText(settings.Accent));
        Set("SuccessBrush", "#7FD19B");
        Set("SuccessContainerBrush", light ? "#C8F1DB" : "#173525");
        Set("DangerBrush", light ? "#B3261E" : "#F28B82");
        Set("WarningSurfaceBrush", light ? "#FFF6DF" : "#292317");
        Set("WarningTextBrush", light ? "#765616" : "#E7CC8C");
        window.FontSize = settings.Density switch { "compact" => 12.5, "comfortable" => 15, _ => 14 };
    }

    public static string AccentColor(string accent) => Accents.GetValueOrDefault(accent, Accents["blue"]);

    private static string Accent(string accent, bool light) => light ? accent.ToLowerInvariant() switch
    {
        "violet" => "#6842AD", "green" => "#146C45", "orange" => "#9A4F00",
        "red" => "#B3261E", "yellow" => "#745B00", _ => "#315F9D",
    } : AccentColor(accent);

    private static string AccentContainer(string accent, bool light) => (light, accent.ToLowerInvariant()) switch
    {
        (true, "violet") => "#EBDDFF", (true, "green") => "#C8F1DB", (true, "orange") => "#FFDCC1",
        (true, "red") => "#FFDAD6", (true, "yellow") => "#FFE16B", (true, _) => "#D9E6FF",
        (false, "violet") => "#392B5C", (false, "green") => "#173D2D", (false, "orange") => "#513218",
        (false, "red") => "#5C1C1C", (false, "yellow") => "#453A12", _ => "#1D3458",
    };

    private static string AccentText(string accent) => accent.ToLowerInvariant() switch
    {
        "violet" => "#2D145F", "green" => "#053823", "orange" => "#4C2500",
        "red" => "#690005", "yellow" => "#3D3000", _ => "#07295F",
    };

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

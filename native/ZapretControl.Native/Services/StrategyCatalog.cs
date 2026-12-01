using System.Text.RegularExpressions;
using ZapretControl.Native.Models;

namespace ZapretControl.Native.Services;

public static partial class StrategyCatalog
{
    public static IReadOnlyList<StrategyItem> Read(string zapretDirectory, string engine)
    {
        var directory = engine == "winws" ? Path.Combine(zapretDirectory, "legacy") : zapretDirectory;
        if (!Directory.Exists(directory)) return [];

        var standard = Directory.EnumerateFiles(directory, "general*.bat", SearchOption.TopDirectoryOnly);
        var executable = engine == "winws" ? "winws.exe" : "winws2.exe";
        var custom = Directory.EnumerateFiles(zapretDirectory, "custom - *.bat", SearchOption.TopDirectoryOnly)
            .Where(path => File.ReadAllText(path).Contains(executable, StringComparison.OrdinalIgnoreCase));
        return standard.Concat(custom)
            .Select(path => new StrategyItem(Path.GetFileName(path), DisplayName(Path.GetFileName(path)), path))
            .OrderBy(item => item.FileName.StartsWith("custom -", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
            .ThenBy(item => NaturalSortKey(item.DisplayName), StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static string DisplayName(string fileName)
    {
        if (fileName.Equals("general.bat", StringComparison.OrdinalIgnoreCase)) return "Основная";
        var match = StrategyName().Match(fileName);
        return match.Success ? match.Groups[1].Value.Trim() : Path.GetFileNameWithoutExtension(fileName);
    }

    private static string NaturalSortKey(string value) => Number().Replace(value, match => match.Value.PadLeft(8, '0'));

    [GeneratedRegex(@"^general\s*\((.+)\)\.bat$", RegexOptions.IgnoreCase)]
    private static partial Regex StrategyName();

    [GeneratedRegex(@"\d+")]
    private static partial Regex Number();
}

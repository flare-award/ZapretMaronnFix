using System.Text.RegularExpressions;
using ZapretControl.Native.Models;

namespace ZapretControl.Native.Services;

public static partial class StrategyCatalog
{
    public static IReadOnlyList<StrategyItem> Read(string zapretDirectory, string engine)
    {
        var directory = engine == "winws" ? Path.Combine(zapretDirectory, "legacy") : zapretDirectory;
        if (!Directory.Exists(directory)) return [];

        return Directory.EnumerateFiles(directory, "general*.bat", SearchOption.TopDirectoryOnly)
            .Select(path => new StrategyItem(Path.GetFileName(path), DisplayName(Path.GetFileName(path)), path))
            .OrderBy(item => NaturalSortKey(item.DisplayName), StringComparer.OrdinalIgnoreCase)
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

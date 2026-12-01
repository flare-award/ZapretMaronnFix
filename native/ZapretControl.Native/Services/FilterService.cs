using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using ZapretControl.Native.Models;

namespace ZapretControl.Native.Services;

public sealed partial class FilterService(string zapretDirectory)
{
    private string Lists => Path.Combine(zapretDirectory, "lists");
    private string Bin => Path.Combine(zapretDirectory, "bin");

    public GameFilterState ReadGameFilter()
    {
        var path = Path.Combine(zapretDirectory, "utils", "game_filter.enabled");
        var mode = "disabled";
        var tcp = "1024-65535";
        var udp = "1024-65535";
        if (File.Exists(path))
        {
            foreach (var raw in File.ReadLines(path))
            {
                var line = raw.Trim();
                if (line.Length == 0) continue;
                var split = line.Split('=', 2);
                if (split.Length == 1 && IsGameMode(split[0])) mode = split[0].ToLowerInvariant();
                if (split.Length != 2) continue;
                var key = split[0].Trim().ToLowerInvariant();
                var value = split[1].Trim();
                if (key == "mode" && IsGameMode(value)) mode = value.ToLowerInvariant();
                else if (key == "tcp" && ValidatePorts(value) is { } validTcp) tcp = validTcp;
                else if (key == "udp" && ValidatePorts(value) is { } validUdp) udp = validUdp;
            }
        }
        return new(mode, tcp, udp);
    }

    public GameFilterState WriteGameFilter(string mode, string tcp, string udp)
    {
        if (!IsGameMode(mode)) throw new InvalidOperationException("Неизвестный режим Game Filter.");
        var validTcp = ValidatePorts(tcp);
        var validUdp = ValidatePorts(udp);
        if (validTcp is null || validUdp is null)
            throw new InvalidOperationException("Диапазон портов должен содержать числа 1–65535, например 1024-65535.");
        WriteCrlf(Path.Combine(zapretDirectory, "utils", "game_filter.enabled"),
            $"mode={mode}\ntcp={validTcp}\nudp={validUdp}\n");
        return ReadGameFilter();
    }

    public IpsetFilterState ReadIpset()
    {
        var list = Path.Combine(Lists, "ipset-all.txt");
        var backup = list + ".backup";
        var hasBackup = File.Exists(backup);
        var backupCount = CountEntries(backup);
        if (!File.Exists(list)) return new("any", 0, hasBackup, backupCount);
        var lines = MeaningfulLines(list).ToArray();
        if (lines.Length == 0) return new("any", 0, hasBackup, backupCount);
        if (lines.Any(line => line.Contains("203.0.113.113/32", StringComparison.Ordinal)))
            return new("none", 0, hasBackup, backupCount);
        return new("loaded", lines.Length, hasBackup, backupCount);
    }

    public IpsetFilterState SwitchIpset(string targetMode)
    {
        if (targetMode is not ("none" or "loaded" or "any"))
            throw new InvalidOperationException("Неизвестный режим IPSet Filter.");
        Directory.CreateDirectory(Lists);
        var list = Path.Combine(Lists, "ipset-all.txt");
        var backup = list + ".backup";
        var current = ReadIpset();
        if (current.Mode == targetMode) return current;
        if (current.Mode == "loaded" && File.Exists(list)) File.Copy(list, backup, true);
        if (targetMode == "none") WriteCrlf(list, "203.0.113.113/32\n");
        else if (targetMode == "any") AtomicWrite(list, "");
        else
        {
            if (!File.Exists(backup)) throw new FileNotFoundException("Не найдена резервная база ipset-all.txt.backup.");
            File.Copy(backup, list, true);
        }
        return ReadIpset();
    }

    public ActiveFakesState ReadFakes()
    {
        if (!Directory.Exists(Bin)) return new(null, null, []);
        var available = Directory.EnumerateFiles(Bin, "*.bin")
            .Where(path => !Path.GetFileName(path).StartsWith("ACTIVE_", StringComparison.OrdinalIgnoreCase))
            .Select(path => new FakeBinItem(Path.GetFileName(path), new FileInfo(path).Length, Hash(path)))
            .OrderBy(item => item.FileName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return new(MatchActive("ACTIVE_DISCORD_UDP.bin", available), MatchActive("ACTIVE_GAME_UDP.bin", available), available);
    }

    public ActiveFakesState ReplaceFake(string target, string fileName)
    {
        var safeName = Path.GetFileName(fileName);
        var source = Path.Combine(Bin, safeName);
        if (!File.Exists(source)) throw new FileNotFoundException($"Файл {safeName} не найден.");
        var destination = target switch
        {
            "discord" => "ACTIVE_DISCORD_UDP.bin",
            "game" => "ACTIVE_GAME_UDP.bin",
            _ => throw new InvalidOperationException("Неизвестный тип UDP-фейка."),
        };
        File.Copy(source, Path.Combine(Bin, destination), true);
        return ReadFakes();
    }

    public static string? ValidatePorts(string input)
    {
        var cleaned = Whitespace().Replace(input ?? "", "");
        if (cleaned.Length == 0) return null;
        foreach (var part in cleaned.Split(','))
        {
            var values = part.Split('-', 2);
            if (values.Length > 2 || !int.TryParse(values[0], out var start) || start is < 1 or > 65535) return null;
            var end = start;
            if (values.Length == 2 && (!int.TryParse(values[1], out end) || end is < 1 or > 65535 || start > end)) return null;
        }
        return cleaned;
    }

    private string? MatchActive(string activeName, IReadOnlyList<FakeBinItem> available)
    {
        var path = Path.Combine(Bin, activeName);
        if (!File.Exists(path)) return null;
        var hash = Hash(path);
        return available.FirstOrDefault(item => item.Sha256 == hash)?.FileName ?? "Пользовательский файл";
    }

    private static bool IsGameMode(string value) => value.ToLowerInvariant() is "disabled" or "all" or "tcp" or "udp";
    private static IEnumerable<string> MeaningfulLines(string path) => File.Exists(path)
        ? File.ReadLines(path).Select(line => line.Trim()).Where(line => line.Length > 0 && !line.StartsWith('#'))
        : [];
    private static int CountEntries(string path) => MeaningfulLines(path).Count();
    private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();

    private static void WriteCrlf(string path, string content) => AtomicWrite(path,
        content.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\r\n"));
    private static void AtomicWrite(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + $".{Environment.ProcessId}.tmp";
        File.WriteAllText(temp, content, new UTF8Encoding(false));
        File.Move(temp, path, true);
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ZapretControl.Native.Services;

public sealed record ConfigurationImportResult(int Lists, int Profiles, int CustomStrategies);

public sealed class ConfigurationBackupService(
    SettingsStore settings,
    ProfileStore profiles,
    ListEditorService lists,
    FilterService filters,
    EventLogService events)
{
    private static readonly HashSet<string> UserLists = new(StringComparer.Ordinal)
    {
        "list-general-user", "list-exclude-user", "ipset-exclude-user",
    };

    public void Export(string path)
    {
        var game = filters.ReadGameFilter();
        var ipset = filters.ReadIpset();
        var fakes = filters.ReadFakes();
        var listData = new JsonObject();
        foreach (var definition in ListEditorService.Definitions.Where(item => UserLists.Contains(item.Id)))
            listData[definition.Id] = lists.Read(definition);

        var strategies = new JsonArray();
        foreach (var file in Directory.EnumerateFiles(settings.Current.ZapretDir, "*.bat", SearchOption.TopDirectoryOnly)
                     .Where(file => Path.GetFileName(file).StartsWith("custom -", StringComparison.OrdinalIgnoreCase)))
        {
            strategies.Add(new JsonObject { ["fileName"] = Path.GetFileName(file), ["content"] = File.ReadAllText(file) });
        }

        var bundle = new JsonObject
        {
            ["format"] = "zapret-control-config", ["version"] = 1,
            ["exportedAt"] = DateTimeOffset.UtcNow.ToString("O"), ["settings"] = settings.ExportPortable(),
            ["activeProfileId"] = settings.Current.ActiveProfileId, ["profiles"] = profiles.Export(),
            ["gameFilter"] = new JsonObject { ["mode"] = game.Mode, ["tcpRange"] = game.TcpRange, ["udpRange"] = game.UdpRange },
            ["ipsetMode"] = ipset.Mode,
            ["activeFakes"] = new JsonObject { ["discord"] = fakes.DiscordCurrent, ["game"] = fakes.GameCurrent },
            ["userLists"] = listData, ["customStrategies"] = strategies,
        };
        AtomicWrite(path, bundle.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        events.Append("config", "Конфигурация экспортирована", new { path });
    }

    public ConfigurationImportResult Import(string path)
    {
        var bundle = JsonNode.Parse(File.ReadAllText(path)) as JsonObject
            ?? throw new InvalidOperationException("Файл конфигурации повреждён.");
        if (bundle["format"]?.GetValue<string>() != "zapret-control-config")
            throw new InvalidOperationException("Файл не является резервной копией Zapret Control.");

        var restoredLists = 0;
        if (bundle["userLists"] is JsonObject userLists)
        {
            foreach (var definition in ListEditorService.Definitions.Where(item => UserLists.Contains(item.Id)))
                if (userLists[definition.Id]?.GetValue<string>() is { } content)
                {
                    lists.Save(definition, content);
                    restoredLists++;
                }
        }

        var restoredStrategies = 0;
        if (bundle["customStrategies"] is JsonArray strategies)
        {
            foreach (var strategy in strategies.OfType<JsonObject>())
            {
                var suppliedName = strategy["fileName"]?.GetValue<string>() ?? "";
                var name = Path.GetFileName(suppliedName).Trim();
                var content = strategy["content"]?.GetValue<string>() ?? "";
                if (!name.StartsWith("custom -", StringComparison.OrdinalIgnoreCase) || !name.EndsWith(".bat", StringComparison.OrdinalIgnoreCase)) continue;
                if (!content.Contains("winws.exe", StringComparison.OrdinalIgnoreCase) && !content.Contains("winws2.exe", StringComparison.OrdinalIgnoreCase)) continue;
                AtomicWrite(Path.Combine(settings.Current.ZapretDir, name), NormalizeCrlf(content));
                restoredStrategies++;
            }
        }

        var restoredProfiles = bundle["profiles"] is JsonArray profileArray ? profiles.Import(profileArray) : profiles.Profiles.Count;
        if (bundle["settings"] is JsonObject importedSettings) settings.ApplyPortable(importedSettings);
        if (bundle["activeProfileId"]?.GetValue<string>() is { Length: > 0 } active)
            settings.Save(value => value.ActiveProfileId = active);

        if (bundle["gameFilter"] is JsonObject game)
            filters.WriteGameFilter(Choice(game, "mode", "disabled", "disabled", "all", "tcp", "udp"),
                Text(game, "tcpRange", "1024-65535"), Text(game, "udpRange", "1024-65535"));
        var ipsetMode = bundle["ipsetMode"]?.GetValue<string>();
        if (ipsetMode is "none" or "loaded" or "any") filters.SwitchIpset(ipsetMode);
        if (bundle["activeFakes"] is JsonObject activeFakes)
        {
            RestoreFake("discord", activeFakes["discord"]?.GetValue<string>());
            RestoreFake("game", activeFakes["game"]?.GetValue<string>());
        }

        if (profiles.Profiles.Any(item => item.Id == settings.Current.ActiveProfileId)) profiles.Activate(settings.Current.ActiveProfileId);
        else profiles.Activate("default");
        events.Append("config", "Конфигурация импортирована", new { path, restoredLists, restoredProfiles, restoredStrategies });
        return new(restoredLists, restoredProfiles, restoredStrategies);
    }

    private void RestoreFake(string target, string? name)
    {
        if (!string.IsNullOrWhiteSpace(name) && filters.ReadFakes().AvailableBins.Any(item => item.FileName == Path.GetFileName(name)))
            filters.ReplaceFake(target, Path.GetFileName(name));
    }

    private static string Text(JsonObject source, string key, string fallback) => source[key]?.GetValue<string>() is { Length: > 0 } value ? value : fallback;
    private static string Choice(JsonObject source, string key, string fallback, params string[] allowed)
    {
        var value = Text(source, key, fallback);
        return allowed.Contains(value, StringComparer.Ordinal) ? value : fallback;
    }
    private static string NormalizeCrlf(string value) => value.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\r\n");
    private static void AtomicWrite(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + $".{Environment.ProcessId}.tmp";
        File.WriteAllText(temp, content, new UTF8Encoding(false));
        File.Move(temp, path, true);
    }
}

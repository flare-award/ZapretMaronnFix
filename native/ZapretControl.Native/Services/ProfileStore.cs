using System.Text.Json;
using System.Text.Json.Nodes;
using ZapretControl.Native.Models;

namespace ZapretControl.Native.Services;

public sealed class ProfileStore
{
    private readonly string _path;
    private readonly SettingsStore _settings;
    private readonly FilterService _filters;
    private JsonArray _document = [];

    public ProfileStore(string root, SettingsStore settings, FilterService filters)
    {
        _path = Path.Combine(root, "app", "data", "profiles.json");
        _settings = settings;
        _filters = filters;
        Load();
    }

    public IReadOnlyList<UserProfile> Profiles => _document.OfType<JsonObject>().Select(ToProfile).ToArray();

    public JsonArray Export() => new(Profiles.Select(profile => (JsonNode?)ToJson(profile)).ToArray());

    public int Import(JsonArray profiles)
    {
        var cleaned = new JsonArray();
        foreach (var node in profiles.OfType<JsonObject>())
        {
            var id = Text(node, "id", "").Trim();
            var name = Text(node, "name", "").Trim();
            if (id.Length == 0 || name.Length == 0 || id.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) continue;
            var profile = new UserProfile(
                id[..Math.Min(64, id.Length)], name[..Math.Min(28, name.Length)],
                Text(node, "description", "")[..Math.Min(90, Text(node, "description", "").Length)], id == "default",
                Path.GetFileName(Text(node, "strategy", "general (ALT11).bat")),
                Choice(node, "gameFilterMode", "disabled", "disabled", "all", "tcp", "udp"),
                Text(node, "gameFilterTcp", "1024-65535"), Text(node, "gameFilterUdp", "1024-65535"),
                Choice(node, "ipsetMode", "none", "none", "loaded", "any"),
                SafeFile(node, "discordFakeBin"), SafeFile(node, "gameFakeBin"));
            cleaned.Add(ToJson(profile));
        }
        if (!cleaned.OfType<JsonObject>().Any(node => Text(node, "id", "") == "default"))
            cleaned.Insert(0, ToJson(Snapshot("default", "Основной", "", true)));
        _document = cleaned;
        Save();
        return cleaned.Count;
    }

    public UserProfile CreateFromCurrent(string name, string description = "")
    {
        name = name.Trim();
        if (name.Length == 0) throw new InvalidOperationException("Введите название профиля.");
        var generatedId = $"prof-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds():x}-{Guid.NewGuid():N}";
        var profile = Snapshot(
            generatedId[..Math.Min(26, generatedId.Length)],
            name[..Math.Min(28, name.Length)], description[..Math.Min(90, description.Length)], false);
        _document.Add(ToJson(profile));
        Save();
        return profile;
    }

    public UserProfile Activate(string id)
    {
        var profile = Profiles.FirstOrDefault(item => item.Id == id) ?? throw new InvalidOperationException("Профиль не найден.");
        var strategies = StrategyCatalog.Read(_settings.Current.ZapretDir, _settings.Current.PacketEngine);
        var strategy = strategies.FirstOrDefault(item => item.FileName.Equals(profile.Strategy, StringComparison.OrdinalIgnoreCase))
            ?? strategies.FirstOrDefault() ?? throw new InvalidOperationException("Нет совместимых стратегий для выбранного движка.");

        _filters.WriteGameFilter(profile.GameFilterMode, profile.GameFilterTcp, profile.GameFilterUdp);
        try { _filters.SwitchIpset(profile.IpsetMode); }
        catch when (profile.IpsetMode == "loaded") { _filters.SwitchIpset("none"); }
        var fakes = _filters.ReadFakes();
        if (profile.DiscordFakeBin is not null && fakes.AvailableBins.Any(item => item.FileName == profile.DiscordFakeBin))
            _filters.ReplaceFake("discord", profile.DiscordFakeBin);
        if (profile.GameFakeBin is not null && fakes.AvailableBins.Any(item => item.FileName == profile.GameFakeBin))
            _filters.ReplaceFake("game", profile.GameFakeBin);

        _settings.Save(settings =>
        {
            settings.ActiveProfileId = profile.Id;
            settings.SelectedStrategy = strategy.FileName;
        });
        return profile with { Strategy = strategy.FileName };
    }

    public void Delete(string id)
    {
        if (id == "default") throw new InvalidOperationException("Основной профиль нельзя удалить.");
        var node = _document.OfType<JsonObject>().FirstOrDefault(item => Text(item, "id", "") == id)
            ?? throw new InvalidOperationException("Профиль не найден.");
        _document.Remove(node);
        Save();
        if (_settings.Current.ActiveProfileId == id) Activate("default");
    }

    public void ReplaceStrategyReferences(string removedStrategy, string fallback)
    {
        foreach (var node in _document.OfType<JsonObject>().Where(node => Text(node, "strategy", "").Equals(removedStrategy, StringComparison.OrdinalIgnoreCase)))
            node["strategy"] = fallback;
        Save();
    }

    public void SyncActiveSnapshot()
    {
        var id = _settings.Current.ActiveProfileId;
        var node = _document.OfType<JsonObject>().FirstOrDefault(item => Text(item, "id", "") == id);
        if (node is null) return;
        var snapshot = Snapshot(id, Text(node, "name", "Основной"), Text(node, "description", ""), id == "default");
        var replacement = ToJson(snapshot);
        foreach (var property in replacement) node[property.Key] = property.Value?.DeepClone();
        Save();
    }

    private void Load()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        if (File.Exists(_path))
        {
            try
            {
                var parsed = JsonNode.Parse(File.ReadAllText(_path));
                if (parsed is not JsonArray array) throw new JsonException("Profiles root must be an array.");
                _document = array;
            }
            catch
            {
                File.Copy(_path, _path + $".corrupt-{DateTime.UtcNow:yyyyMMdd-HHmmss}.bak", false);
                _document = [];
            }
        }

        var defaultNode = _document.OfType<JsonObject>().FirstOrDefault(item => Text(item, "id", "") == "default");
        if (defaultNode is null)
        {
            _document.Insert(0, ToJson(Snapshot("default", "Основной", "", true)));
            Save();
        }
        else
        {
            defaultNode["isDefault"] = true;
            if (string.IsNullOrWhiteSpace(Text(defaultNode, "name", ""))) defaultNode["name"] = "Основной";
        }

        if (!Profiles.Any(item => item.Id == _settings.Current.ActiveProfileId))
            _settings.Save(settings => settings.ActiveProfileId = "default");
    }

    private UserProfile Snapshot(string id, string name, string description, bool isDefault)
    {
        var game = _filters.ReadGameFilter();
        var ipset = _filters.ReadIpset();
        var fakes = _filters.ReadFakes();
        return new(id, name, description, isDefault, _settings.Current.SelectedStrategy,
            game.Mode, game.TcpRange, game.UdpRange, ipset.Mode, fakes.DiscordCurrent, fakes.GameCurrent);
    }

    private static UserProfile ToProfile(JsonObject node) => new(
        Text(node, "id", ""), Text(node, "name", "Профиль"), Text(node, "description", ""),
        Flag(node, "isDefault"), Text(node, "strategy", "general.bat"),
        Text(node, "gameFilterMode", "disabled"), Text(node, "gameFilterTcp", "1024-65535"),
        Text(node, "gameFilterUdp", "1024-65535"), Text(node, "ipsetMode", "none"),
        NullableText(node, "discordFakeBin"), NullableText(node, "gameFakeBin"));

    private static JsonObject ToJson(UserProfile profile) => new()
    {
        ["id"] = profile.Id, ["name"] = profile.Name, ["description"] = profile.Description,
        ["isDefault"] = profile.IsDefault, ["strategy"] = profile.Strategy,
        ["gameFilterMode"] = profile.GameFilterMode, ["gameFilterTcp"] = profile.GameFilterTcp,
        ["gameFilterUdp"] = profile.GameFilterUdp, ["ipsetMode"] = profile.IpsetMode,
        ["discordFakeBin"] = profile.DiscordFakeBin, ["gameFakeBin"] = profile.GameFakeBin,
    };

    private void Save()
    {
        var temp = _path + $".{Environment.ProcessId}.tmp";
        File.WriteAllText(temp, _document.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, _path, true);
    }

    private static string Text(JsonObject node, string key, string fallback) => node[key]?.GetValue<string>() is { } value ? value : fallback;
    private static string? NullableText(JsonObject node, string key) => node[key] is null ? null : node[key]!.GetValue<string?>();
    private static string? SafeFile(JsonObject node, string key)
    {
        var value = NullableText(node, key);
        return string.IsNullOrWhiteSpace(value) ? null : Path.GetFileName(value);
    }
    private static string Choice(JsonObject node, string key, string fallback, params string[] allowed)
    {
        var value = Text(node, key, fallback);
        return allowed.Contains(value, StringComparer.Ordinal) ? value : fallback;
    }
    private static bool Flag(JsonObject node, string key) => node[key]?.GetValue<bool?>() ?? false;
}

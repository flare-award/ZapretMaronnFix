using System.Text.Json;
using System.Text.Json.Nodes;
using ZapretControl.Native.Models;

namespace ZapretControl.Native.Services;

public sealed class EventLogService(string root, SettingsStore settings)
{
    private readonly string _path = Path.Combine(root, "app", "data", "events.ndjson");

    public void Append(string type, string message, object? details = null)
    {
        if (!settings.Current.EventLogEnabled) return;
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var item = new { at = DateTimeOffset.UtcNow, type, message, details };
        File.AppendAllText(_path, JsonSerializer.Serialize(item) + Environment.NewLine);
        Trim();
    }

    public IReadOnlyList<EventLogEntry> Read()
    {
        if (!File.Exists(_path)) return [];
        var entries = new List<EventLogEntry>();
        foreach (var line in File.ReadLines(_path).Where(line => !string.IsNullOrWhiteSpace(line)).Reverse())
        {
            try
            {
                var node = JsonNode.Parse(line)!.AsObject();
                entries.Add(new(
                    node["at"]?.GetValue<DateTimeOffset>() ?? DateTimeOffset.MinValue,
                    node["type"]?.GetValue<string>() ?? "event",
                    node["message"]?.GetValue<string>() ?? "Событие",
                    node["details"]?.ToJsonString()));
            }
            catch { }
            if (settings.Current.EventLogLimit > 0 && entries.Count >= settings.Current.EventLogLimit) break;
        }
        return entries;
    }

    private void Trim()
    {
        var limit = settings.Current.EventLogLimit;
        if (limit <= 0 || !File.Exists(_path)) return;
        var lines = File.ReadAllLines(_path).Where(line => !string.IsNullOrWhiteSpace(line)).ToArray();
        if (lines.Length <= limit + 40) return;
        File.WriteAllLines(_path, lines.TakeLast(limit));
    }
}

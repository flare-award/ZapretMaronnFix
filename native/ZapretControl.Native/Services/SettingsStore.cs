using System.Text.Json;
using System.Text.Json.Nodes;
using ZapretControl.Native.Models;

namespace ZapretControl.Native.Services;

public sealed class SettingsStore
{
    private readonly string _root;
    private readonly string _path;
    private JsonObject _document = new();

    public SettingsStore(string root)
    {
        _root = root;
        _path = Path.Combine(root, "app", "data", "settings.json");
        Current = Load();
    }

    public AppSettings Current { get; private set; }

    public void ApplyPortable(JsonObject source)
    {
        Save(value =>
        {
            value.SelectedStrategy = Text(source, "selectedStrategy", value.SelectedStrategy);
            value.ActiveProfileId = Text(source, "activeProfileId", value.ActiveProfileId);
            value.AutoStartStrategyOnLaunch = Flag(source, "autoStartStrategyOnLaunch", value.AutoStartStrategyOnLaunch);
            value.LaunchOnWindowsStartup = Flag(source, "launchOnWindowsStartup", value.LaunchOnWindowsStartup);
            value.StartMinimizedToTray = Flag(source, "startMinimizedToTray", value.StartMinimizedToTray);
            value.MinimizeToTrayOnClose = Flag(source, "minimizeToTrayOnClose", value.MinimizeToTrayOnClose);
            value.ShowWinwsConsole = Flag(source, "showWinwsConsole", value.ShowWinwsConsole);
            value.AutoRestartOnFilterChange = Flag(source, "autoRestartOnFilterChange", value.AutoRestartOnFilterChange);
            value.Theme = Choice(source, "theme", value.Theme, "dark", "light", "system");
            value.Density = Choice(source, "density", value.Density, "compact", "standard", "comfortable");
            value.Accent = Choice(source, "accent", value.Accent, "blue", "violet", "green", "orange", "red", "yellow");
            value.PacketEngine = Choice(source, "packetEngine", value.PacketEngine, "winws", "winws2");
        });
    }

    public JsonObject ExportPortable()
    {
        var copy = (JsonObject)_document.DeepClone();
        copy.Remove("zapretDir");
        return copy;
    }

    public void Save(Action<AppSettings> update)
    {
        update(Current);
        Set("zapretDir", Current.ZapretDir);
        Set("selectedStrategy", Current.SelectedStrategy);
        Set("activeProfileId", Current.ActiveProfileId);
        Set("autoStartStrategyOnLaunch", Current.AutoStartStrategyOnLaunch);
        Set("launchOnWindowsStartup", Current.LaunchOnWindowsStartup);
        Set("startMinimizedToTray", Current.StartMinimizedToTray);
        Set("minimizeToTrayOnClose", Current.MinimizeToTrayOnClose);
        Set("showWinwsConsole", Current.ShowWinwsConsole);
        Set("autoRestartOnFilterChange", Current.AutoRestartOnFilterChange);
        Set("theme", Current.Theme);
        Set("density", Current.Density);
        Set("accent", Current.Accent);
        Set("packetEngine", Current.PacketEngine);
        AtomicWrite(_path, _document.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    private AppSettings Load()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        if (File.Exists(_path))
        {
            try
            {
                _document = JsonNode.Parse(File.ReadAllText(_path))?.AsObject() ?? new JsonObject();
            }
            catch (Exception exception)
            {
                var corruptBackup = _path + $".corrupt-{DateTime.UtcNow:yyyyMMdd-HHmmss}.bak";
                File.Copy(_path, corruptBackup, false);
                _document = new JsonObject();
                System.Diagnostics.Trace.WriteLine(exception);
            }
        }

        var defaultZapret = Path.Combine(_root, "zapret");
        var configuredZapret = Text("zapretDir", defaultZapret);
        if (!Path.IsPathRooted(configuredZapret)) configuredZapret = Path.GetFullPath(Path.Combine(_root, configuredZapret));
        if (!Directory.Exists(configuredZapret)) configuredZapret = defaultZapret;

        var engine = Text("packetEngine", "winws2");
        if (engine is not ("winws" or "winws2")) engine = "winws2";

        return new AppSettings
        {
            ZapretDir = configuredZapret,
            SelectedStrategy = Text("selectedStrategy", "general (ALT11).bat"),
            ActiveProfileId = Text("activeProfileId", "default"),
            AutoStartStrategyOnLaunch = Flag("autoStartStrategyOnLaunch"),
            LaunchOnWindowsStartup = Flag("launchOnWindowsStartup"),
            StartMinimizedToTray = Flag("startMinimizedToTray"),
            MinimizeToTrayOnClose = Flag("minimizeToTrayOnClose", true),
            ShowWinwsConsole = Flag("showWinwsConsole"),
            AutoRestartOnFilterChange = Flag("autoRestartOnFilterChange", true),
            Theme = Text("theme", "dark"),
            Density = Text("density", "standard"),
            Accent = Text("accent", "blue"),
            PacketEngine = engine,
            HostsBackupLimit = Number("hostsBackupLimit", 5),
            EventLogEnabled = Flag("eventLogEnabled", true),
            EventLogLimit = Number("eventLogLimit", 200),
            TestHistoryLimit = Number("testHistoryLimit", 20),
        };
    }

    private string Text(string key, string fallback) => Text(_document, key, fallback);
    private bool Flag(string key, bool fallback = false) => Flag(_document, key, fallback);
    private static string Text(JsonObject source, string key, string fallback) => source[key]?.GetValue<string>() is { Length: > 0 } value ? value : fallback;
    private static bool Flag(JsonObject source, string key, bool fallback = false) => source[key]?.GetValue<bool?>() ?? fallback;
    private static string Choice(JsonObject source, string key, string fallback, params string[] allowed)
    {
        var value = Text(source, key, fallback);
        return allowed.Contains(value, StringComparer.Ordinal) ? value : fallback;
    }
    private int Number(string key, int fallback)
    {
        var value = _document[key]?.GetValue<int?>();
        return value is >= 0 ? value.Value : fallback;
    }
    private void Set(string key, string value) => _document[key] = value;
    private void Set(string key, bool value) => _document[key] = value;

    private static void AtomicWrite(string path, string content)
    {
        var temp = path + $".{Environment.ProcessId}.tmp";
        File.WriteAllText(temp, content);
        File.Move(temp, path, true);
    }
}

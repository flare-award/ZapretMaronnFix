using System.Text.Json.Nodes;
using ZapretControl.Native.Services;

var root = Path.Combine(Path.GetTempPath(), "zapret-native-compat-" + Guid.NewGuid().ToString("N"));
try
{
    Directory.CreateDirectory(Path.Combine(root, "app", "data"));
    Directory.CreateDirectory(Path.Combine(root, "zapret", "lists"));
    Directory.CreateDirectory(Path.Combine(root, "zapret", "legacy"));
    Directory.CreateDirectory(Path.Combine(root, "zapret", "utils"));
    Directory.CreateDirectory(Path.Combine(root, "zapret", "bin"));

    var settingsPath = Path.Combine(root, "app", "data", "settings.json");
    var original = """
    {
      "selectedStrategy": "general (ALT11).bat",
      "packetEngine": "winws2",
      "theme": "dark",
      "futureSetting": { "mustSurvive": true }
    }
    """;
    File.WriteAllText(settingsPath, original);
    File.WriteAllText(Path.Combine(root, "app", "data", "profiles.json"), """
    [{"id":"default","name":"Основной","description":"","isDefault":true,"strategy":"general (ALT11).bat","gameFilterMode":"disabled","gameFilterTcp":"1024-65535","gameFilterUdp":"1024-65535","ipsetMode":"none","futureProfileSetting":"keep"}]
    """);
    File.WriteAllText(Path.Combine(root, "zapret", "lists", "list-general-user.txt"), "example.org\r\n");
    File.WriteAllText(Path.Combine(root, "zapret", "general.bat"), "@echo off\r\n");
    File.WriteAllText(Path.Combine(root, "zapret", "general (YouTube WS).bat"), "@echo off\r\n");
    File.WriteAllText(Path.Combine(root, "zapret", "legacy", "general.bat"), "@echo off\r\n");
    File.WriteAllText(Path.Combine(root, "zapret", "utils", "targets.txt"), "### Discord\r\nDiscordMain = \"https://discord.com\"\r\n### DNS\r\nCloudflare = \"PING:1.1.1.1\"\r\n");

    new DataCompatibilityService(root).CreateSafetySnapshot();
    var snapshotSettings = File.ReadAllText(Path.Combine(root, "app", "data", "native-migration-backup", "settings.json"));
    Assert(snapshotSettings == original, "Migration snapshot must preserve settings byte-for-byte.");

    var store = new SettingsStore(root);
    store.Save(settings => settings.SelectedStrategy = "general (YouTube WS).bat");
    var after = JsonNode.Parse(File.ReadAllText(settingsPath))!.AsObject();
    Assert(after["selectedStrategy"]!.GetValue<string>() == "general (YouTube WS).bat", "Known setting was not saved.");
    Assert(after["futureSetting"]!["mustSurvive"]!.GetValue<bool>(), "Unknown legacy/future setting was lost.");

    var current = StrategyCatalog.Read(Path.Combine(root, "zapret"), "winws2");
    var legacy = StrategyCatalog.Read(Path.Combine(root, "zapret"), "winws");
    Assert(current.Count == 2 && current.Any(item => item.FileName.Contains("YouTube WS")), "winws2 catalog is incorrect.");
    Assert(legacy.Count == 1 && legacy[0].FileName == "general.bat", "Legacy catalog isolation is incorrect.");
    File.WriteAllText(Path.Combine(root, "zapret", "bin", "winws2.exe"), "fixture");
    var customStrategies = new CustomStrategyService(Path.Combine(root, "zapret"));
    var customName = customStrategies.Save("Моя проверка", "--wf-tcp=443\n--filter-tcp=443 --dpi-desync=fake", "winws2", null);
    Assert(StrategyCatalog.Read(Path.Combine(root, "zapret"), "winws2").Any(item => item.FileName == customName), "Custom strategy is missing from the catalog.");
    Assert(customStrategies.Read(customName, "winws2").Arguments.Contains("--dpi-desync=fake"), "Custom strategy editor roundtrip failed.");
    var parsedCommand = new StrategyCommandParser(Path.Combine(root, "zapret")).Parse(Path.Combine(root, "zapret", customName));
    Assert(parsedCommand.ExecutablePath.EndsWith("winws2.exe", StringComparison.OrdinalIgnoreCase)
        && parsedCommand.Arguments.Contains("--filter-tcp=443"), "Native direct strategy parser failed.");
    customStrategies.Delete(customName);

    var lists = new ListEditorService(Path.Combine(root, "zapret"));
    var userList = ListEditorService.Definitions.Single(item => item.Id == "list-general-user");
    lists.Save(userList, "one.example\ntwo.example");
    var listBytes = File.ReadAllBytes(Path.Combine(root, "zapret", userList.RelativePath));
    var listText = System.Text.Encoding.UTF8.GetString(listBytes);
    Assert(listText == "one.example\r\ntwo.example\r\n", "Native list editor must preserve CRLF files.");
    Assert(lists.CountEntries(userList) == 2, "Native list entry count is incorrect.");

    var filters = new FilterService(Path.Combine(root, "zapret"));
    filters.WriteGameFilter("tcp", "80,443", "1000-2000");
    Assert(filters.ReadGameFilter() == new ZapretControl.Native.Models.GameFilterState("tcp", "80,443", "1000-2000"), "Game Filter roundtrip failed.");
    File.WriteAllText(Path.Combine(root, "zapret", "lists", "ipset-all.txt.backup"), "1.1.1.0/24\r\n");
    filters.SwitchIpset("loaded");
    Assert(filters.ReadIpset().Mode == "loaded", "IPSet loaded mode failed.");
    filters.SwitchIpset("none");
    Assert(filters.ReadIpset().Mode == "none", "IPSet none mode failed.");
    filters.SwitchIpset("any");
    Assert(filters.ReadIpset().Mode == "any", "IPSet any mode failed.");

    var profiles = new ProfileStore(root, store, filters);
    var created = profiles.CreateFromCurrent("Игры");
    Assert(profiles.Profiles.Count == 2, "Native profile creation failed.");
    profiles.Activate(created.Id);
    Assert(store.Current.ActiveProfileId == created.Id, "Native profile activation failed.");
    profiles.SyncActiveSnapshot();
    var profilesJson = JsonNode.Parse(File.ReadAllText(Path.Combine(root, "app", "data", "profiles.json")))!.AsArray();
    Assert(profilesJson[0]!["futureProfileSetting"]!.GetValue<string>() == "keep", "Unknown profile fields were lost.");
    profiles.Delete(created.Id);
    Assert(store.Current.ActiveProfileId == "default" && profiles.Profiles.Count == 1, "Native profile deletion fallback failed.");

    var events = new EventLogService(root, store);
    events.Append("test", "Native event");
    Assert(events.Read().First().Message == "Native event", "Native event log compatibility failed.");
    var testService = new StrategyTestService(store, new ZapretRunner(), events);
    var targets = testService.ReadTargets();
    Assert(targets.Count == 2 && !targets[0].PingOnly && targets[1].PingOnly && targets[1].Host == "1.1.1.1", "Native target parser failed.");
    var integrity = new UpdateIntegrityService(root, events).Scan();
    Assert(integrity.Any(item => item.RelativePath == "zapret/general.bat" && item.Exists) && integrity.Any(item => item.Essential && !item.Exists), "Native selective integrity scan failed.");
    Assert(ThemeService.AccentColor("red") == "#FFB4AB" && ThemeService.AccentColor("yellow") == "#E8C349", "Native accent palette is incomplete.");

    Console.WriteLine("Native compatibility tests passed: settings, snapshot, engines, custom strategies, lists, filters, profiles, events, targets, integrity and themes.");
}
finally
{
    try { Directory.Delete(root, true); } catch { }
}

static void Assert(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

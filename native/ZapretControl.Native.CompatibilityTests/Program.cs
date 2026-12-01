using System.Text.Json.Nodes;
using ZapretControl.Native.Services;

var root = Path.Combine(Path.GetTempPath(), "zapret-native-compat-" + Guid.NewGuid().ToString("N"));
try
{
    Directory.CreateDirectory(Path.Combine(root, "app", "data"));
    Directory.CreateDirectory(Path.Combine(root, "zapret", "lists"));
    Directory.CreateDirectory(Path.Combine(root, "zapret", "legacy"));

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
    File.WriteAllText(Path.Combine(root, "app", "data", "profiles.json"), "{\"profiles\":[]}");
    File.WriteAllText(Path.Combine(root, "zapret", "lists", "list-general-user.txt"), "example.org\r\n");
    File.WriteAllText(Path.Combine(root, "zapret", "general.bat"), "@echo off\r\n");
    File.WriteAllText(Path.Combine(root, "zapret", "general (YouTube WS).bat"), "@echo off\r\n");
    File.WriteAllText(Path.Combine(root, "zapret", "legacy", "general.bat"), "@echo off\r\n");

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

    var lists = new ListEditorService(Path.Combine(root, "zapret"));
    var userList = ListEditorService.Definitions.Single(item => item.Id == "list-general-user");
    lists.Save(userList, "one.example\ntwo.example");
    var listBytes = File.ReadAllBytes(Path.Combine(root, "zapret", userList.RelativePath));
    var listText = System.Text.Encoding.UTF8.GetString(listBytes);
    Assert(listText == "one.example\r\ntwo.example\r\n", "Native list editor must preserve CRLF files.");
    Assert(lists.CountEntries(userList) == 2, "Native list entry count is incorrect.");

    Console.WriteLine("Native compatibility tests passed: shared settings, safety snapshot, dual-engine catalog, list editor.");
}
finally
{
    try { Directory.Delete(root, true); } catch { }
}

static void Assert(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

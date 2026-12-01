using System.Text.Json;

namespace ZapretControl.Native.Services;

/// <summary>
/// The native client deliberately keeps using app/data and zapret/lists so both
/// generations of Zapret Control understand the same settings and user data.
/// Before the native client can write anything, it creates a one-time snapshot.
/// </summary>
public sealed class DataCompatibilityService(string root)
{
    private readonly string _dataDirectory = Path.Combine(root, "app", "data");
    private readonly string _zapretDirectory = Path.Combine(root, "zapret");

    public void CreateSafetySnapshot()
    {
        var snapshot = Path.Combine(_dataDirectory, "native-migration-backup");
        var marker = Path.Combine(snapshot, "snapshot.json");
        if (File.Exists(marker)) return;

        Directory.CreateDirectory(snapshot);
        foreach (var name in new[] { "settings.json", "profiles.json", "problem-fixes.json", "events.ndjson" })
            CopyIfPresent(Path.Combine(_dataDirectory, name), Path.Combine(snapshot, name));

        var listsSnapshot = Path.Combine(snapshot, "user-lists");
        Directory.CreateDirectory(listsSnapshot);
        foreach (var name in new[] { "list-general-user.txt", "list-exclude-user.txt", "ipset-exclude-user.txt" })
            CopyIfPresent(Path.Combine(_zapretDirectory, "lists", name), Path.Combine(listsSnapshot, name));

        var metadata = new
        {
            createdAt = DateTimeOffset.UtcNow,
            format = 1,
            source = "Zapret Control web host",
            note = "Non-destructive safety snapshot created before the native client first used shared data."
        };
        AtomicWrite(marker, JsonSerializer.Serialize(metadata, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static void CopyIfPresent(string source, string destination)
    {
        if (!File.Exists(source)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        if (!File.Exists(destination)) File.Copy(source, destination, false);
    }

    private static void AtomicWrite(string path, string content)
    {
        var temp = path + ".tmp";
        File.WriteAllText(temp, content);
        File.Move(temp, path, true);
    }
}

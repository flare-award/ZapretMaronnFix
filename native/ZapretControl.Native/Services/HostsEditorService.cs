using System.Text;

namespace ZapretControl.Native.Services;

public sealed class HostsEditorService(string root, int backupLimit)
{
    private readonly string _hostsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.System), "drivers", "etc", "hosts");
    private readonly string _backupDirectory = Path.Combine(root, "app", "data", "hosts-backups");

    public string HostsPath => _hostsPath;

    public string Read() => File.Exists(_hostsPath)
        ? File.ReadAllText(_hostsPath, Encoding.UTF8).TrimStart('\uFEFF')
        : "";

    public void Save(string content)
    {
        Backup("native-edit");
        var normalized = content.Replace("\r\n", "\n").Replace('\r', '\n');
        if (!normalized.EndsWith('\n')) normalized += "\n";
        AtomicWrite(_hostsPath, normalized.Replace("\n", "\r\n"));
        FlushDns();
    }

    public IReadOnlyList<FileInfo> Backups()
    {
        Directory.CreateDirectory(_backupDirectory);
        return Directory.EnumerateFiles(_backupDirectory, "hosts-*.txt")
            .Select(path => new FileInfo(path))
            .OrderByDescending(file => file.LastWriteTimeUtc)
            .ToArray();
    }

    public void Restore(string fileName)
    {
        var safeName = Path.GetFileName(fileName);
        var source = Path.Combine(_backupDirectory, safeName);
        if (!safeName.StartsWith("hosts-", StringComparison.OrdinalIgnoreCase) || !File.Exists(source))
            throw new FileNotFoundException("Резервная копия Hosts не найдена.");
        Backup("before-native-restore");
        AtomicWrite(_hostsPath, File.ReadAllText(source, Encoding.UTF8));
        FlushDns();
    }

    private static void FlushDns()
    {
        using var flush = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = "ipconfig.exe",
            Arguments = "/flushdns",
            UseShellExecute = false,
            CreateNoWindow = true,
        });
        flush?.WaitForExit(3000);
    }

    private void Backup(string reason)
    {
        if (!File.Exists(_hostsPath)) return;
        Directory.CreateDirectory(_backupDirectory);
        var destination = Path.Combine(_backupDirectory, $"hosts-{DateTime.UtcNow:yyyy-MM-ddTHH-mm-ss-fffZ}-{reason}.txt");
        File.Copy(_hostsPath, destination, false);
        if (backupLimit <= 0) return;
        foreach (var old in Backups().Skip(backupLimit)) old.Delete();
    }

    private static void AtomicWrite(string path, string content)
    {
        var temp = path + $".{Environment.ProcessId}.tmp";
        File.WriteAllText(temp, content, new UTF8Encoding(false));
        File.Move(temp, path, true);
    }
}

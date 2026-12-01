using System.Diagnostics;
using Microsoft.Win32;
using ZapretControl.Native.Models;

namespace ZapretControl.Native.Services;

public sealed class DiagnosticService(string zapretDirectory)
{
    public async Task<IReadOnlyList<DiagnosticCheck>> RunAsync()
    {
        var checks = new List<DiagnosticCheck>();
        var hasCyrillic = zapretDirectory.Any(character => character is >= '\u0400' and <= '\u04ff');
        checks.Add(new("path", "Путь установки", hasCyrillic ? "warn" : "ok",
            hasCyrillic ? "В пути есть кириллица; WinDivert надёжнее работает в пути только с латиницей." : zapretDirectory));

        var oneDrive = Environment.GetEnvironmentVariable("OneDrive");
        var inOneDrive = !string.IsNullOrWhiteSpace(oneDrive) && zapretDirectory.StartsWith(oneDrive, StringComparison.OrdinalIgnoreCase);
        checks.Add(new("onedrive", "Расположение вне OneDrive", inOneDrive ? "error" : "ok",
            inOneDrive ? "Синхронизация может блокировать файлы драйвера." : "OneDrive не мешает файлам программы."));

        var bin = Path.Combine(zapretDirectory, "bin");
        var engine = File.Exists(Path.Combine(bin, "winws2.exe")) || File.Exists(Path.Combine(bin, "winws.exe"));
        var driver = File.Exists(Path.Combine(bin, "WinDivert64.sys")) && File.Exists(Path.Combine(bin, "WinDivert.dll"));
        checks.Add(new("binaries", "Движок и WinDivert", engine && driver ? "ok" : "error",
            engine && driver ? "Обязательные файлы найдены." : "В zapret/bin отсутствует движок или WinDivert."));

        var listIssues = CountListIssues();
        checks.Add(new("lists", "Синтаксис списков доменов", listIssues == 0 ? "ok" : "warn",
            listIssues == 0 ? "Ошибок не найдено." : $"Строк с URL, пробелами или wildcard: {listIssues}."));

        var bfe = await RunCaptureAsync("sc.exe", "query BFE");
        checks.Add(new("bfe", "Служба фильтрации Windows", bfe.Contains("RUNNING", StringComparison.OrdinalIgnoreCase) ? "ok" : "error",
            bfe.Contains("RUNNING", StringComparison.OrdinalIgnoreCase) ? "BFE запущена." : "BFE не запущена или недоступна."));

        var tcp = await RunCaptureAsync("netsh.exe", "interface tcp show global");
        var timestamps = tcp.Contains("timestamps", StringComparison.OrdinalIgnoreCase) && tcp.Contains("enabled", StringComparison.OrdinalIgnoreCase);
        checks.Add(new("timestamps", "TCP Timestamps", timestamps ? "ok" : "warn",
            timestamps ? "Включены." : "Не обнаружен включённый режим; часть стратегий может работать хуже."));

        var services = await RunCaptureAsync("sc.exe", "query type= service state= all");
        var conflicts = new[] { "zapret", "GoodbyeDPI", "discordfix_zapret", "winws1", "winws2", "Killer", "SmartByte", "TracSrvWrapper" }
            .Where(name => services.Contains($"SERVICE_NAME: {name}", StringComparison.OrdinalIgnoreCase)).ToArray();
        checks.Add(new("conflicts", "Конфликтующие службы", conflicts.Length == 0 ? "ok" : "warn",
            conflicts.Length == 0 ? "Конфликтующие службы не найдены." : string.Join(", ", conflicts)));

        using var internet = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings");
        var proxyEnabled = Convert.ToInt32(internet?.GetValue("ProxyEnable", 0)) == 1;
        checks.Add(new("proxy", "Системный прокси", proxyEnabled ? "warn" : "ok",
            proxyEnabled ? $"Включён: {internet?.GetValue("ProxyServer", "адрес не указан")}" : "Выключен."));
        return checks;
    }

    public async Task<string> EnableTimestampsAsync()
    {
        await RunCaptureAsync("netsh.exe", "interface tcp set global timestamps=enabled");
        return "TCP Timestamps включены.";
    }

    public async Task<string> FixWinDivertConflictsAsync()
    {
        var actions = new List<string>();
        foreach (var service in new[] { "zapret", "GoodbyeDPI", "discordfix_zapret", "winws1", "winws2", "WinDivert", "WinDivert14" })
        {
            await RunCaptureAsync("sc.exe", $"stop \"{service}\"");
            var output = await RunCaptureAsync("sc.exe", $"delete \"{service}\"");
            if (output.Contains("SUCCESS", StringComparison.OrdinalIgnoreCase)) actions.Add(service);
        }
        foreach (var process in new[] { "winws", "winws2", "goodbyedpi" })
            foreach (var item in Process.GetProcessesByName(process)) { try { item.Kill(true); } catch { } finally { item.Dispose(); } }
        return actions.Count == 0 ? "Конфликтующие службы не обнаружены." : $"Удалены службы: {string.Join(", ", actions)}.";
    }

    public async Task<string> ClearDiscordCacheAsync()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var cleared = new List<string>();
        foreach (var (process, folder) in new[] { ("Discord", "discord"), ("DiscordPTB", "discordptb"), ("DiscordCanary", "discordcanary"), ("DiscordDevelopment", "discorddevelopment") })
        {
            foreach (var item in Process.GetProcessesByName(process)) { try { item.Kill(true); } catch { } finally { item.Dispose(); } }
            var root = Path.Combine(appData, folder);
            foreach (var cache in new[] { "Cache", "Code Cache", "GPUCache" })
            {
                var path = Path.Combine(root, cache);
                if (!Directory.Exists(path)) continue;
                Directory.Delete(path, true);
                cleared.Add($"{folder}/{cache}");
            }
        }
        await Task.CompletedTask;
        return cleared.Count == 0 ? "Кэш Discord уже пуст или Discord не установлен." : $"Очищено папок: {cleared.Count}.";
    }

    public void OpenZapretFolder() => Process.Start(new ProcessStartInfo("explorer.exe", $"\"{zapretDirectory}\"") { UseShellExecute = true });

    private int CountListIssues()
    {
        var count = 0;
        foreach (var name in new[] { "list-general.txt", "list-general-user.txt", "list-exclude.txt", "list-exclude-user.txt" })
        {
            var path = Path.Combine(zapretDirectory, "lists", name);
            if (!File.Exists(path)) continue;
            count += File.ReadLines(path).Select(line => line.Trim()).Count(line =>
                line.Length > 0 && !line.StartsWith('#') && (line.Contains(' ') || line.Contains('*') || line.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || line.StartsWith("https://", StringComparison.OrdinalIgnoreCase)));
        }
        return count;
    }

    private static async Task<string> RunCaptureAsync(string file, string arguments)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = file, Arguments = arguments, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
            });
            if (process is null) return "";
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            return (await stdout) + (await stderr);
        }
        catch (Exception exception) { return exception.Message; }
    }
}

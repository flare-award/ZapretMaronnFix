using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json.Nodes;
using ZapretControl.Native.Models;

namespace ZapretControl.Native.Services;

public sealed class UpdateIntegrityService(string root, EventLogService events)
{
    private const string AppRepository = "flare-award/ZapretMaronnFix";
    private const string AppBranch = "arena/9383b414-zapretmaronnfix";
    private const string ZapretRepository = "Flowseal/zapret-discord-youtube";
    private static readonly HttpClient Client = CreateClient();

    private static readonly (string Path, string Label, bool Essential)[] Manifest =
    [
        ("zapret/bin/winws2.exe", "Движок winws2", true),
        ("zapret/bin/winws.exe", "Классический движок winws", true),
        ("zapret/bin/WinDivert.dll", "Библиотека WinDivert", true),
        ("zapret/bin/WinDivert64.sys", "Драйвер WinDivert", true),
        ("zapret/legacy/general.bat", "Каталог классических стратегий", true),
        ("zapret/lua/blobs.lua", "Lua blobs", true),
        ("zapret/lua/zapret-lib.lua", "Lua-библиотека", true),
        ("zapret/lua/zapret-antidpi.lua", "Lua antidpi", true),
        ("zapret/lua/quic-upgrade.lua", "Lua QUIC upgrade", true),
        ("zapret/lua/wssize-compensate.lua", "Lua-компенсация окна YouTube", true),
        ("zapret/service.bat", "Служебный сценарий Zapret", true),
        ("zapret/general.bat", "Основная стратегия", false),
        ("zapret/general (ALT11).bat", "Стратегия ALT11", false),
        ("zapret/general (ALT13).bat", "Стратегия ALT13", false),
        ("zapret/general (YouTube WS).bat", "Стратегия YouTube WS", false),
        ("zapret/general (YouTube WS2).bat", "Стратегия YouTube WS2", false),
        ("zapret/utils/targets.txt", "Цели тестирования", false),
    ];

    public IReadOnlyList<IntegrityItem> Scan() => Manifest
        .Select(item => new IntegrityItem(item.Path, item.Label, item.Essential, File.Exists(Path.Combine(root, item.Path))))
        .ToArray();

    public async Task<IReadOnlyList<string>> RestoreAsync(IReadOnlyCollection<string> selectedPaths, CancellationToken token = default)
    {
        var allowed = Manifest.Select(item => item.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var restored = new List<string>();
        foreach (var relativePath in selectedPaths.Where(allowed.Contains))
        {
            var encodedPath = string.Join('/', relativePath.Split('/').Select(Uri.EscapeDataString));
            var url = $"https://api.github.com/repos/{AppRepository}/contents/{encodedPath}?ref={Uri.EscapeDataString(AppBranch)}";
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github.raw"));
            using var response = await Client.SendAsync(request, token);
            response.EnsureSuccessStatusCode();
            var bytes = await response.Content.ReadAsByteArrayAsync(token);
            var destination = Path.Combine(root, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            var temp = destination + $".{Environment.ProcessId}.restore";
            await File.WriteAllBytesAsync(temp, bytes, token);
            File.Move(temp, destination, true);
            restored.Add(relativePath);
        }
        events.Append("integrity", "Восстановлены файлы установки", new { restored });
        return restored;
    }

    public Task<ReleaseInfo> CheckAppUpdateAsync(CancellationToken token = default) => CheckReleaseAsync(AppRepository, true, token);
    public Task<ReleaseInfo> CheckZapretUpdateAsync(CancellationToken token = default) => CheckReleaseAsync(ZapretRepository, false, token);

    public void OpenRelease(ReleaseInfo release) => OpenUrl(release.HtmlUrl);
    public void DownloadInstaller(ReleaseInfo release) => OpenUrl(release.InstallerUrl ?? release.HtmlUrl);

    private static async Task<ReleaseInfo> CheckReleaseAsync(string repository, bool compareAppVersion, CancellationToken token)
    {
        var json = JsonNode.Parse(await Client.GetStringAsync($"https://api.github.com/repos/{repository}/releases/latest", token))!.AsObject();
        var tag = json["tag_name"]?.GetValue<string>() ?? "unknown";
        var version = tag.TrimStart('v', 'V');
        var name = json["name"]?.GetValue<string>() ?? tag;
        var html = json["html_url"]?.GetValue<string>() ?? $"https://github.com/{repository}/releases";
        DateTimeOffset? published = DateTimeOffset.TryParse(json["published_at"]?.GetValue<string>(), out var parsed) ? parsed : null;
        var notes = json["body"]?.GetValue<string>() ?? "";
        var installer = json["assets"]?.AsArray().OfType<JsonObject>()
            .FirstOrDefault(asset => (asset["name"]?.GetValue<string>() ?? "").EndsWith(".exe", StringComparison.OrdinalIgnoreCase))?["browser_download_url"]?.GetValue<string>();
        var current = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0);
        var updateAvailable = compareAppVersion && Version.TryParse(version, out var latest) && latest > current;
        return new(version, name, published, html, installer, updateAvailable, notes);
    }

    private static void OpenUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            throw new InvalidOperationException("Некорректная ссылка обновления.");
        Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("ZapretControl-Native/1.3");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }
}

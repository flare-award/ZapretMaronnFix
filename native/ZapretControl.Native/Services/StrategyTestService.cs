using System.Diagnostics;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using ZapretControl.Native.Models;

namespace ZapretControl.Native.Services;

public sealed partial class StrategyTestService(
    SettingsStore settings,
    ZapretRunner runner,
    EventLogService events)
{
    private string Zapret => settings.Current.ZapretDir;
    private string ResultsDirectory => Path.Combine(Zapret, "utils", "test results");

    public IReadOnlyList<TestTarget> ReadTargets()
    {
        var path = Path.Combine(Zapret, "utils", "targets.txt");
        if (!File.Exists(path)) return [];
        var result = new List<TestTarget>();
        var category = "other";
        foreach (var raw in File.ReadLines(path))
        {
            var line = raw.Trim();
            if (line.StartsWith("###"))
            {
                category = CategorySlug(line.TrimStart('#').Trim());
                continue;
            }
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var split = line.Split('=', 2);
            if (split.Length != 2) continue;
            var id = split[0].Trim();
            var value = split[1].Trim().Trim('"');
            var pingOnly = value.StartsWith("PING:", StringComparison.OrdinalIgnoreCase);
            var host = pingOnly ? value[5..].Trim() : TryHost(value);
            if (host.Length > 0) result.Add(new(id, value, host, pingOnly, category));
        }
        return result;
    }

    public async Task<(IReadOnlyList<StrategyTestResult> Results, string SavedFile)> RunAsync(
        IReadOnlyList<StrategyItem> strategies,
        IProgress<StrategyTestProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (strategies.Count == 0) throw new InvalidOperationException("Выберите хотя бы одну стратегию.");
        var targets = ReadTargets();
        if (targets.Count == 0) throw new InvalidOperationException("В targets.txt нет целей для проверки.");

        var restoreRunning = runner.IsRunning;
        var restoreStrategy = StrategyCatalog.Read(Zapret, settings.Current.PacketEngine)
            .FirstOrDefault(item => item.FileName.Equals(settings.Current.SelectedStrategy, StringComparison.OrdinalIgnoreCase));
        var results = new List<StrategyTestResult>();
        events.Append("tests", "Начато нативное тестирование стратегий", new { strategies = strategies.Count, targets = targets.Count });

        try
        {
            if (restoreRunning) await runner.StopForStrategySwitchAsync(cancellationToken);
            for (var index = 0; index < strategies.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var strategy = strategies[index];
                progress?.Report(new("Запуск стратегии", strategy.FileName, index, strategies.Count, index * 100 / strategies.Count));
                await runner.StartAsync(strategy.FullPath, false, cancellationToken);
                try
                {
                    var completedTargets = 0;
                    var targetResults = new TargetTestResult[targets.Count];
                    await Parallel.ForEachAsync(
                        Enumerable.Range(0, targets.Count),
                        new ParallelOptions { MaxDegreeOfParallelism = 6, CancellationToken = cancellationToken },
                        async (targetIndex, token) =>
                        {
                            targetResults[targetIndex] = await TestTargetAsync(targets[targetIndex], token);
                            var done = Interlocked.Increment(ref completedTargets);
                            var overall = (int)Math.Round(((index + done / (double)targets.Count) / strategies.Count) * 100);
                            progress?.Report(new("Проверка целей", strategy.FileName, done, targets.Count, overall));
                        });
                    results.Add(Summarize(strategy.FileName, targetResults));
                }
                finally
                {
                    await runner.StopForStrategySwitchAsync(CancellationToken.None);
                }
            }

            var saved = SaveResults(results);
            events.Append("tests", "Нативное тестирование завершено", new { strategies = results.Count, file = saved });
            progress?.Report(new("Готово", null, strategies.Count, strategies.Count, 100));
            return (results, saved);
        }
        catch (OperationCanceledException)
        {
            events.Append("tests", "Нативное тестирование остановлено пользователем");
            throw;
        }
        finally
        {
            if (restoreRunning && restoreStrategy is not null && !runner.IsRunning)
            {
                try { await runner.StartAsync(restoreStrategy.FullPath, settings.Current.ShowWinwsConsole, CancellationToken.None); }
                catch (Exception exception) { events.Append("tests", "Не удалось восстановить исходную стратегию", new { exception.Message }); }
            }
        }
    }

    public IReadOnlyList<FileInfo> History()
    {
        Directory.CreateDirectory(ResultsDirectory);
        return Directory.EnumerateFiles(ResultsDirectory, "test_results_*.txt")
            .Select(path => new FileInfo(path)).OrderByDescending(file => file.LastWriteTimeUtc).ToArray();
    }

    public string ReadHistory(string fileName)
    {
        var safe = Path.GetFileName(fileName);
        var path = Path.Combine(ResultsDirectory, safe);
        if (!safe.StartsWith("test_results_", StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
            throw new FileNotFoundException("Результат тестирования не найден.");
        return File.ReadAllText(path);
    }

    private async Task<TargetTestResult> TestTargetAsync(TestTarget target, CancellationToken token)
    {
        var ping = await MeasureConnectAsync(target.Host, token);
        if (target.PingOnly) return new(target.Id, target.Category, true, "NA", "NA", "NA", ping);
        var http = await CurlAsync(target.Value, ["--http1.1"], token);
        var tls12 = await CurlAsync(target.Value, ["--tlsv1.2", "--tls-max", "1.2"], token);
        var tls13 = await CurlAsync(target.Value, ["--tlsv1.3", "--tls-max", "1.3"], token);
        return new(target.Id, target.Category, false, http, tls12, tls13, ping);
    }

    private static async Task<string> CurlAsync(string url, IReadOnlyList<string> protocolArgs, CancellationToken token)
    {
        var start = new ProcessStartInfo
        {
            FileName = "curl.exe", UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
        };
        foreach (var item in new[] { "-q", "--noproxy", "*", "-I", "-L", "-sS", "-o", "NUL", "-w", "%{http_code}", "--connect-timeout", "3", "--max-time", "5" })
            start.ArgumentList.Add(item);
        foreach (var item in protocolArgs) start.ArgumentList.Add(item);
        start.ArgumentList.Add(url);
        foreach (var key in new[] { "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY", "http_proxy", "https_proxy", "all_proxy" }) start.Environment.Remove(key);
        start.Environment["NO_PROXY"] = "*";

        using var process = Process.Start(start);
        if (process is null) return "ERROR";
        using var registration = token.Register(() => { try { process.Kill(true); } catch { } });
        var outputTask = process.StandardOutput.ReadToEndAsync();
        var errorTask = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync(token);
        var output = (await outputTask).Trim();
        var error = await errorTask;
        if (process.ExitCode == 0 && int.TryParse(output, out var status) && status is >= 100 and < 600) return "OK";
        if (error.Contains("not support", StringComparison.OrdinalIgnoreCase) || error.Contains("unknown option", StringComparison.OrdinalIgnoreCase)) return "UNSUP";
        return "ERROR";
    }

    private static async Task<int?> MeasureConnectAsync(string host, CancellationToken token)
    {
        try
        {
            using var client = new TcpClient();
            var watch = Stopwatch.StartNew();
            await client.ConnectAsync(host, 443, token).AsTask().WaitAsync(TimeSpan.FromSeconds(3), token);
            watch.Stop();
            return Math.Max(1, (int)watch.ElapsedMilliseconds);
        }
        catch { return null; }
    }

    private string SaveResults(IReadOnlyList<StrategyTestResult> results)
    {
        Directory.CreateDirectory(ResultsDirectory);
        var fileName = $"test_results_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.txt";
        var builder = new StringBuilder();
        foreach (var strategy in results)
        {
            builder.AppendLine($"Config: {strategy.FileName} (Type: native)");
            foreach (var target in strategy.Targets)
            {
                var ping = target.PingMs is null ? "N/A" : $"{target.PingMs} ms";
                if (target.PingOnly) builder.AppendLine($"{target.Id} : | Ping: {ping}");
                else builder.AppendLine($"{target.Id} : HTTP:{target.Http} TLS1.2:{target.Tls12} TLS1.3:{target.Tls13} | Ping: {ping}");
            }
            builder.AppendLine();
        }
        builder.AppendLine("=== ANALYTICS ===");
        foreach (var strategy in results.OrderByDescending(item => item.Score).ThenBy(item => item.AveragePingMs ?? int.MaxValue))
            builder.AppendLine($"{strategy.FileName} | Score: {strategy.Score}% | Ping: {strategy.AveragePingMs?.ToString() ?? "N/A"} ms");
        var path = Path.Combine(ResultsDirectory, fileName);
        File.WriteAllText(path, builder.ToString().Replace("\r\n", "\n").Replace("\n", "\r\n"), new UTF8Encoding(true));
        TrimHistory();
        return fileName;
    }

    private void TrimHistory()
    {
        var limit = settings.Current.TestHistoryLimit;
        if (limit <= 0) return;
        foreach (var old in History().Skip(limit)) old.Delete();
    }

    private static StrategyTestResult Summarize(string fileName, IReadOnlyList<TargetTestResult> targets)
    {
        var statuses = targets.Where(item => !item.PingOnly).SelectMany(item =>
            item.Tls13 == "UNSUP"
                ? new[] { item.Http, item.Tls12 }
                : new[] { item.Http, item.Tls12, item.Tls13 }).ToArray();
        var pings = targets.Where(item => item.PingMs is > 0).Select(item => item.PingMs!.Value).ToArray();
        return new(fileName, statuses.Count(item => item == "OK"), statuses.Length,
            pings.Length == 0 ? null : (int)Math.Round(pings.Average()), targets);
    }

    private static string TryHost(string value) => Uri.TryCreate(value, UriKind.Absolute, out var uri) ? uri.Host : "";
    private static string CategorySlug(string value) => SlugInvalid().Replace(value.ToLowerInvariant(), "-").Trim('-') is { Length: > 0 } slug ? slug : "other";

    [GeneratedRegex(@"[^a-zа-яё0-9]+", RegexOptions.IgnoreCase)]
    private static partial Regex SlugInvalid();
}

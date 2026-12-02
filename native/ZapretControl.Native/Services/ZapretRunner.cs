using System.Diagnostics;

namespace ZapretControl.Native.Services;

public sealed class ZapretRunner
{
    public event EventHandler? StateChanged;

    public bool IsRunning => Process.GetProcessesByName("winws").Length > 0 || Process.GetProcessesByName("winws2").Length > 0;

    public async Task StartAsync(string batchPath, bool showConsole, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(batchPath)) throw new FileNotFoundException("Файл стратегии не найден.", batchPath);
        await StopEnginesAsync(false, cancellationToken);

        var strategyDirectory = Path.GetDirectoryName(batchPath)!;
        var zapretDirectory = Path.GetFileName(strategyDirectory).Equals("legacy", StringComparison.OrdinalIgnoreCase)
            ? Directory.GetParent(strategyDirectory)!.FullName : strategyDirectory;
        var command = new StrategyCommandParser(zapretDirectory).Parse(batchPath);
        var start = new ProcessStartInfo
        {
            FileName = command.ExecutablePath,
            WorkingDirectory = command.WorkingDirectory,
            UseShellExecute = false,
            CreateNoWindow = !showConsole,
            WindowStyle = showConsole ? ProcessWindowStyle.Normal : ProcessWindowStyle.Hidden,
        };
        foreach (var argument in command.Arguments) start.ArgumentList.Add(argument);
        var process = Process.Start(start) ?? throw new InvalidOperationException("Не удалось запустить стратегию.");
        process.EnableRaisingEvents = true;
        process.Exited += (_, _) => StateChanged?.Invoke(this, EventArgs.Empty);

        await Task.Delay(350, cancellationToken);
        if (process.HasExited)
        {
            var exitCode = process.ExitCode;
            process.Dispose();
            throw new InvalidOperationException($"Движок winws завершился с кодом {exitCode}. Проверьте стратегию и файлы Zapret.");
        }
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        await StopEnginesAsync(true, cancellationToken);
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task StopForStrategySwitchAsync(CancellationToken cancellationToken = default)
    {
        await StopEnginesAsync(false, cancellationToken);
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task ShutdownAsync(CancellationToken cancellationToken = default)
    {
        await StopEnginesAsync(true, cancellationToken);
        foreach (var service in new[] { "zapret", "GoodbyeDPI" })
            await RunQuietlyAsync("sc.exe", $"stop \"{service}\"", cancellationToken);
    }

    private static async Task StopEnginesAsync(bool stopServices, CancellationToken cancellationToken)
    {
        foreach (var name in new[] { "winws2", "winws" })
        {
            foreach (var process in Process.GetProcessesByName(name))
            {
                using (process)
                {
                    try
                    {
                        process.Kill(true);
                        await process.WaitForExitAsync(cancellationToken);
                    }
                    catch (InvalidOperationException) { }
                }
            }
        }

        if (stopServices)
        {
            foreach (var service in new[] { "zapret", "GoodbyeDPI" })
                await RunQuietlyAsync("sc.exe", $"stop \"{service}\"", cancellationToken);
        }
    }

    private static async Task RunQuietlyAsync(string file, string arguments, CancellationToken cancellationToken)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = file,
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            });
            if (process is not null) await process.WaitForExitAsync(cancellationToken);
        }
        catch { }
    }
}

using System.Diagnostics;

namespace ZapretControl.Native.Services;

public sealed class StartupService
{
    private const string TaskName = "ZapretControlAutoStart";

    public async Task ApplyAsync(bool enabled)
    {
        if (enabled)
        {
            var executable = Environment.ProcessPath ?? throw new InvalidOperationException("Не удалось определить путь программы.");
            var command = $"\"{executable}\" --startup";
            var result = await RunAsync("schtasks.exe", ["/Create", "/TN", TaskName, "/TR", command, "/SC", "ONLOGON", "/RL", "HIGHEST", "/F"]);
            if (result.ExitCode != 0) throw new InvalidOperationException($"Не удалось включить автозапуск: {result.Error}");
        }
        else
        {
            await RunAsync("schtasks.exe", ["/Delete", "/TN", TaskName, "/F"]);
        }
    }

    public async Task<bool> IsEnabledAsync()
    {
        var result = await RunAsync("schtasks.exe", ["/Query", "/TN", TaskName]);
        return result.ExitCode == 0;
    }

    private static async Task<(int ExitCode, string Error)> RunAsync(string file, IReadOnlyList<string> arguments)
    {
        var info = new ProcessStartInfo { FileName = file, UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        using var process = Process.Start(info) ?? throw new InvalidOperationException("Не удалось запустить системную команду.");
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, (await error) + (await output));
    }
}

using System.Text.RegularExpressions;

namespace ZapretControl.Native.Services;

public sealed record StrategyCommand(string ExecutablePath, string WorkingDirectory, IReadOnlyList<string> Arguments);

public sealed partial class StrategyCommandParser(string zapretDirectory)
{
    public StrategyCommand Parse(string batchPath)
    {
        var raw = File.ReadAllText(batchPath);
        var match = Executable().Match(raw);
        if (!match.Success) throw new InvalidOperationException("В стратегии не найден вызов winws.exe или winws2.exe.");

        var executableName = match.Groups[1].Value.ToLowerInvariant();
        var executablePath = Path.Combine(zapretDirectory, "bin", executableName);
        if (!File.Exists(executablePath)) throw new FileNotFoundException($"Не найден bin/{executableName}.", executablePath);

        var afterExecutable = raw[(match.Index + match.Length)..]
            .Replace("^\r\n", " ").Replace("^\n", " ");
        var commandLines = afterExecutable.Split(['\r', '\n']);
        var argumentText = string.Join(" ", commandLines.TakeWhile(line =>
            string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith("--", StringComparison.Ordinal)));

        var game = new FilterService(zapretDirectory).ReadGameFilter();
        // service.bat uses the harmless port 12 when a protocol is disabled.
        var effectiveTcp = game.Mode is "all" or "tcp" ? game.TcpRange : "12";
        var effectiveUdp = game.Mode is "all" or "udp" ? game.UdpRange : "12";
        argumentText = Expand(argumentText, "%BIN%", Path.Combine(zapretDirectory, "bin") + Path.DirectorySeparatorChar);
        argumentText = Expand(argumentText, "%LISTS%", Path.Combine(zapretDirectory, "lists") + Path.DirectorySeparatorChar);
        argumentText = Expand(argumentText, "%LUA%", Path.Combine(zapretDirectory, "lua") + Path.DirectorySeparatorChar);
        argumentText = Expand(argumentText, "%~dp0", zapretDirectory + Path.DirectorySeparatorChar);
        argumentText = Expand(argumentText, "%GameFilterTCP%", effectiveTcp);
        argumentText = Expand(argumentText, "%GameFilterUDP%", effectiveUdp);
        argumentText = Expand(argumentText, "%GameFilter%", effectiveTcp);

        var arguments = Tokens().Matches(argumentText).Select(item => item.Value.Trim().Trim('"'))
            .Where(item => item.Length > 0 && item != "^").ToArray();
        if (arguments.Length == 0) throw new InvalidOperationException("Стратегия не содержит аргументов запуска.");
        return new(executablePath, Path.GetDirectoryName(executablePath)!, arguments);
    }

    private static string Expand(string value, string variable, string replacement) =>
        value.Replace(variable, replacement, StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"(?:%BIN%|[^""\r\n]*[\\/])?(winws2?\.exe)""", RegexOptions.IgnoreCase)]
    private static partial Regex Executable();

    [GeneratedRegex(@"(?:[^\s""]+|""[^""]*"")+")]
    private static partial Regex Tokens();
}

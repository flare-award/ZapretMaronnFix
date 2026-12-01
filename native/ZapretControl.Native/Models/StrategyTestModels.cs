namespace ZapretControl.Native.Models;

public sealed record TestTarget(string Id, string Value, string Host, bool PingOnly, string Category);
public sealed record TargetTestResult(string Id, string Category, bool PingOnly, string Http, string Tls12, string Tls13, int? PingMs);
public sealed record StrategyTestResult(string FileName, int Passed, int Total, int? AveragePingMs, IReadOnlyList<TargetTestResult> Targets)
{
    public int Score => Total == 0 ? 0 : (int)Math.Round(Passed * 100d / Total);
    public string Summary => $"{FileName} — {Score}% · {Passed}/{Total}" + (AveragePingMs is null ? "" : $" · {AveragePingMs} мс");
}
public sealed record StrategyTestProgress(string Phase, string? Strategy, int Completed, int Total, int Percentage);

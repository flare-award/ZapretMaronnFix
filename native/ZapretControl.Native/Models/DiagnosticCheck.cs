namespace ZapretControl.Native.Models;

public sealed record DiagnosticCheck(string Id, string Title, string Status, string Detail)
{
    public string Summary => $"{(Status == "ok" ? "OK" : Status == "error" ? "Ошибка" : "Внимание")} — {Title}\n{Detail}";
}

public sealed record EventLogEntry(DateTimeOffset At, string Type, string Message, string? Details)
{
    public string Summary => $"{At.LocalDateTime:g}  {Message}";
}

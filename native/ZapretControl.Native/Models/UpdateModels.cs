namespace ZapretControl.Native.Models;

public sealed record IntegrityItem(string RelativePath, string Label, bool Essential, bool Exists)
{
    public string Summary => $"{(Exists ? "Найден" : "Отсутствует")} — {Label}\n{RelativePath}";
}

public sealed record ReleaseInfo(string Version, string Name, DateTimeOffset? PublishedAt, string HtmlUrl, string? InstallerUrl, bool UpdateAvailable, string Notes)
{
    public string Summary => UpdateAvailable ? $"Доступна версия {Version}" : $"Новых версий не найдено · последний релиз {Version}";
}

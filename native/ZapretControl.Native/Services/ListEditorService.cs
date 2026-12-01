using System.Text;
using ZapretControl.Native.Models;

namespace ZapretControl.Native.Services;

public sealed class ListEditorService(string zapretDirectory)
{
    public static IReadOnlyList<ListDefinition> Definitions { get; } =
    [
        new("list-general-user", "Мои сайты для обхода", "lists/list-general-user.txt", "Пользовательские"),
        new("list-exclude-user", "Мои исключения сайтов", "lists/list-exclude-user.txt", "Пользовательские"),
        new("ipset-exclude-user", "Мои исключения IP", "lists/ipset-exclude-user.txt", "Пользовательские"),
        new("list-general", "Основной список", "lists/list-general.txt", "Основные"),
        new("list-google", "YouTube и Google", "lists/list-google.txt", "Основные"),
        new("list-exclude", "Базовые исключения", "lists/list-exclude.txt", "Исключения"),
        new("ipset-exclude", "Базовые исключения IP", "lists/ipset-exclude.txt", "Исключения"),
        new("targets", "Цели проверки", "utils/targets.txt", "Основные"),
    ];

    public string Read(ListDefinition definition)
    {
        var path = Resolve(definition);
        if (!File.Exists(path)) return "";
        return File.ReadAllText(path, Encoding.UTF8).TrimStart('\uFEFF');
    }

    public void Save(ListDefinition definition, string content)
    {
        var path = Resolve(definition);
        var normalized = content.Replace("\r\n", "\n").Replace('\r', '\n');
        if (!normalized.EndsWith('\n')) normalized += "\n";
        AtomicWrite(path, normalized.Replace("\n", "\r\n"));
    }

    public int CountEntries(ListDefinition definition) => Read(definition)
        .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Count(line => !line.StartsWith('#'));

    private string Resolve(ListDefinition definition)
    {
        var root = Path.GetFullPath(zapretDirectory) + Path.DirectorySeparatorChar;
        var path = Path.GetFullPath(Path.Combine(zapretDirectory, definition.RelativePath));
        if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Некорректный путь списка.");
        return path;
    }

    private static void AtomicWrite(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + $".{Environment.ProcessId}.tmp";
        File.WriteAllText(temp, content, new UTF8Encoding(false));
        File.Move(temp, path, true);
    }
}

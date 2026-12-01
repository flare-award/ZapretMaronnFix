namespace ZapretControl.Native.Services;

internal static class InstallationLocator
{
    public static string FindRoot()
    {
        var overrideRoot = Environment.GetEnvironmentVariable("ZAPRET_CONTROL_ROOT");
        if (IsRoot(overrideRoot)) return Path.GetFullPath(overrideRoot!);

        var candidates = new[] { AppContext.BaseDirectory, Environment.CurrentDirectory };
        foreach (var candidate in candidates)
        {
            var directory = new DirectoryInfo(candidate);
            for (var depth = 0; directory is not null && depth < 8; depth++, directory = directory.Parent)
            {
                if (IsRoot(directory.FullName)) return directory.FullName;
            }
        }

        throw new DirectoryNotFoundException("Не найдена папка установки Zapret Control (нужны каталоги app и zapret).");
    }

    private static bool IsRoot(string? path) =>
        !string.IsNullOrWhiteSpace(path) &&
        Directory.Exists(Path.Combine(path, "app")) &&
        Directory.Exists(Path.Combine(path, "zapret"));
}

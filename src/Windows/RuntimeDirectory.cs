namespace Apap.Windows;

// Self-contained releases keep the bundled .NET runtime and child session host
// under runtime/; development output keeps both flat next to the workbench.
internal static class RuntimeDirectory
{
    internal const string Name = "runtime";

    // The previous release's updater moves files but leaves the old locale folders behind.
    internal static void CleanLegacyLocales()
    {
        var root = AppContext.BaseDirectory;
        foreach (var locale in new[] { "cs", "de", "es", "fr", "it", "ja", "ko", "pl", "pt-BR", "ru", "tr", "zh-Hans", "zh-Hant" })
        {
            var path = Path.Combine(root, locale);
            if (!Directory.Exists(path) || !Directory.Exists(Path.Combine(root, Name, locale))) continue;
            try
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0)
                    Directory.Delete(path, recursive: false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Non-empty, locked or protected directories stay in place.
            }
        }
    }

    internal static string Locate(string directory, string file)
    {
        var flat = Path.Combine(directory, file);
        return File.Exists(flat) ? flat : Path.Combine(directory, Name, file);
    }

    internal static bool Contains(string file) =>
        File.Exists(Path.Combine(AppContext.BaseDirectory, file)) || File.Exists(Path.Combine(AppContext.BaseDirectory, Name, file));
}

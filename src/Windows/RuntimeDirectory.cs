namespace Apap.Windows;

// Self-contained releases keep the bundled .NET runtime and child session host
// under runtime/; development output keeps both flat next to the workbench.
internal static class RuntimeDirectory
{
    internal const string Name = "runtime";

    internal static string Locate(string directory, string file)
    {
        var flat = Path.Combine(directory, file);
        return File.Exists(flat) ? flat : Path.Combine(directory, Name, file);
    }

    internal static bool Contains(string file) =>
        File.Exists(Path.Combine(AppContext.BaseDirectory, file)) || File.Exists(Path.Combine(AppContext.BaseDirectory, Name, file));
}

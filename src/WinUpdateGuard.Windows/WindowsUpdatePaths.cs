namespace WinUpdateGuard.Windows;

internal static class WindowsUpdatePaths
{
    private static readonly string WindowsDirectory =
        Environment.GetFolderPath(Environment.SpecialFolder.Windows);

    public static string SoftwareDistribution =>
        Path.Combine(WindowsDirectory, "SoftwareDistribution");

    public static string Download => Path.Combine(SoftwareDistribution, "Download");

    public static string LegacyDownloadBackup =>
        Path.Combine(SoftwareDistribution, "Downloadback");

    public static string ToolDownloadBackup =>
        Path.Combine(SoftwareDistribution, "Download.win-update-guard.backup");

    public static string PreviousToolDownloadBackup =>
        Path.Combine(SoftwareDistribution, "Download.win-update-tool.backup");

    public static string DataStore => Path.Combine(SoftwareDistribution, "DataStore");

    public static string Sls => Path.Combine(SoftwareDistribution, "sls");

    public static string ProgramDataUus => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "Microsoft",
        "Windows",
        "UUS");

    public static IReadOnlyList<string> FixedMoUsoPaths { get; } =
    [
        Path.Combine(WindowsDirectory, "UUS", "amd64", "MoUsoCoreWorker.exe"),
        Path.Combine(
            WindowsDirectory,
            "UUS",
            "Packages",
            "Preview",
            "amd64",
            "MoUsoCoreWorker.exe"),
    ];

    public static IReadOnlyList<string> DiscoverMoUsoFiles()
    {
        var files = new HashSet<string>(FixedMoUsoPaths, StringComparer.OrdinalIgnoreCase);

        if (Directory.Exists(ProgramDataUus))
        {
            try
            {
                foreach (var file in Directory.EnumerateFiles(
                    ProgramDataUus,
                    "MoUsoCoreWorker.exe",
                    SearchOption.AllDirectories))
                {
                    files.Add(file);
                }
            }
            catch (UnauthorizedAccessException)
            {
                // Fixed paths are still useful when a protected subtree cannot be enumerated.
            }
            catch (IOException)
            {
                // Windows Update can replace its versioned folders during enumeration.
            }
        }

        return [.. files];
    }
}

using WinUpdateGuard.Windows;

namespace WinUpdateGuard.ReadOnlyChecks;

internal static class Program
{
    public static async Task<int> Main()
    {
        using var controller = new WindowsUpdateController();
        var inspection = await controller.InspectAsync();

        Console.WriteLine($"Mode: {inspection.Mode}");
        Console.WriteLine($"Elevated: {inspection.IsElevated}");
        Console.WriteLine($"Active snapshot: {inspection.HasActiveSnapshot}");
        Console.WriteLine($"Legacy state: {inspection.IsLegacyState}");
        Console.WriteLine($"Download exists: {inspection.DownloadExists}");
        Console.WriteLine($"Download blocked: {inspection.DownloadIsBlocked}");
        Console.WriteLine($"Download backup: {inspection.DownloadBackupExists}");
        Console.WriteLine($"Blocked MoUso files: {inspection.BlockedMoUsoFiles}");

        if (inspection.WindowsUpdateService is { } service)
        {
            Console.WriteLine($"wuauserv: {service.RunState} / {service.StartMode}");
        }

        foreach (var detail in inspection.Details)
        {
            Console.WriteLine($"Detail: {detail}");
        }

        return inspection.WindowsUpdateService is null ? 1 : 0;
    }
}
